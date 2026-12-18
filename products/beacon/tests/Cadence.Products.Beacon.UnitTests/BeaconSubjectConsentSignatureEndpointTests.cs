using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon.Contracts;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

/// <summary>
/// HTTP endpoint tests proving that <c>POST /api/v1/beacon/subjects/{subjectId}/consent</c> and
/// <c>POST /api/v1/beacon/subjects/{subjectId}/consents</c> enforce step-up 21 CFR Part 11 <c>X-Sig-Token</c>
/// verification, single-use replay protection, and server-verified signer claim derivation.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BeaconSubjectConsentSignatureEndpointTests : IAsyncLifetime
{
    private const string StudyCode = "STUDY-BEACON-SIG-01";
    private const string SiteCode = "SITE-BEACON-SIG-01";
    private const string SubjectCode = "SUBJ-SIG-001";

    private readonly SqliteConnection _sqliteConnection = new("DataSource=:memory:");
    private readonly BeaconTestHostHelper.RecordingMerkleAuditService _auditCapture = new();
    private SingleProductTestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        await _sqliteConnection.OpenAsync();
        _host = await BeaconTestHostHelper.StartSqliteBeaconHostAsync(
            _sqliteConnection,
            auditActorId: "crc-beacon-1",
            _auditCapture,
            includeReplayCacheAndInMemoryReceipts: true);

        IGxPAuthorityStore store = _host.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        store.Grant(tenantId, "crc-beacon-1", "beacon.subjects.write");
        store.Grant(tenantId, "crc-beacon-1", "beacon.consent.write");
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }

        await _sqliteConnection.DisposeAsync();
    }

    [Theory]
    [InlineData("/api/v1/beacon/subjects/SUBJ-SIG-001/consent")]
    [InlineData("/api/v1/beacon/subjects/SUBJ-SIG-001/consents")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task SubjectConsentRoutes_EnforceStepUpSignature_RejectReplay_AndRecordVerifiedSigner(string consentPath)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        var identity = new GatewayIdentity(
            UserId: "crc-beacon-1",
            Roles: ["crc"],
            SiteIds: [SiteCode],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "21 CFR Part 11 informed consent capture",
            StudyIds: [StudyCode]);

        // Seed the subject first via POST /api/v1/beacon/subjects.
        using (HttpClient seedClient = _host.CreateSignedClient(identity))
        {
            var createPayload = new
            {
                subject_code = SubjectCode,
                study_key = StudyCode,
                site_key = SiteCode,
                change_reason = "Screen participant for consent signature test",
            };
            HttpResponseMessage createResp = await seedClient.PostAsJsonAsync(
                "/api/v1/beacon/subjects", createPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            createResp.StatusCode.Should().Be(HttpStatusCode.Created, await createResp.Content.ReadAsStringAsync(ct));
        }

        var consentPayload = new SubjectConsentRequest(
            new ProtocolVersionPayload(StudyCode, "v1.0", 1),
            IcfSigned: true,
            IcfSignedDate: new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));

        // 1. Missing X-Sig-Token -> 401 REAUTHENTICATION_REQUIRED.
        using (HttpClient unsignedClient = _host.CreateSignedClient(identity))
        {
            HttpResponseMessage resp = await unsignedClient.PostAsJsonAsync(consentPath, consentPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        byte[] gatewaySecret = GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret);
        DateTimeOffset issuedAt = SystemClock.Instance.UtcNow;

        // 2. Wrong semantic action -> 401 REAUTHENTICATION_REQUIRED.
        string wrongSemanticToken = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: identity.UserId,
                Username: "Jordan CRC, RN",
                Roles: ["crc"],
                Action: consentPath,
                SemanticAction: "atlas.delegation.grant"),
            issuedAt,
            gatewaySecret);
        using (HttpClient wrongSemanticClient = _host.CreateSignedClient(identity with { SigToken = wrongSemanticToken }))
        {
            HttpResponseMessage resp = await wrongSemanticClient.PostAsJsonAsync(consentPath, consentPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 3. Wrong action path (different subject) -> 401 REAUTHENTICATION_REQUIRED.
        string wrongPathToken = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: identity.UserId,
                Username: "Jordan CRC, RN",
                Roles: ["crc"],
                Action: "/api/v1/beacon/subjects/OTHER-SUBJECT/consent",
                SemanticAction: "beacon.consent.record"),
            issuedAt,
            gatewaySecret);
        using (HttpClient wrongPathClient = _host.CreateSignedClient(identity with { SigToken = wrongPathToken }))
        {
            HttpResponseMessage resp = await wrongPathClient.PostAsJsonAsync(consentPath, consentPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 4. Valid X-Sig-Token -> 200 OK and audit trail records verified signer display name + token jti.
        string validToken = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: identity.UserId,
                Username: "Jordan CRC, RN",
                Roles: ["crc"],
                Action: consentPath,
                SemanticAction: "beacon.consent.record"),
            issuedAt,
            gatewaySecret);
        using (HttpClient signedClient = _host.CreateSignedClient(identity with { SigToken = validToken }))
        {
            HttpResponseMessage resp = await signedClient.PostAsJsonAsync(consentPath, consentPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync(ct));

            // 5. Replaying the exact same single-use X-Sig-Token -> 401 REAUTHENTICATION_REQUIRED.
            HttpResponseMessage replayResp = await signedClient.PostAsJsonAsync(consentPath, consentPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await replayResp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // Verify the Merkle audit entry bound verified_signer and signature_token_id from the X-Sig-Token.
        List<GxPAuditEntryInput> entries = _auditCapture.Entries
            .Where(e => string.Equals(e.Action, "SUBJECT_CONSENT_RECORDED", StringComparison.Ordinal))
            .ToList();
        entries.Should().NotBeEmpty();
        GxPAuditEntryInput consentAudit = entries[^1];
        consentAudit.PayloadJson.Should().Contain("Jordan CRC, RN");
        consentAudit.PayloadJson.Should().Contain("\"signature_token_id\":");
        consentAudit.PayloadJson.Should().NotContain("\"signature_token_id\":null");
    }
}
