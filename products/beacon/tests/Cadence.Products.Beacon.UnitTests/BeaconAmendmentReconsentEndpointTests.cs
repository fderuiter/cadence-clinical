using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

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
/// End-to-end HTTP tests verifying separation of duties (<c>SubjectAuthority.AuthorizeParticipantChange</c>)
/// and site-scope enforcement (<c>CheckSubjectScopeAsync</c>) on <c>POST /api/v1/beacon/amendments/reconsent</c>.
/// </summary>
public sealed class BeaconAmendmentReconsentEndpointTests : IAsyncLifetime
{
    private const string StudyCode = "STUDY-AMEND-01";
    private const string Path = "/api/v1/beacon/amendments/reconsent";

    private readonly SqliteConnection _sqliteConnection = new("DataSource=:memory:");
    private readonly BeaconTestHostHelper.RecordingMerkleAuditService _auditCapture = new();
    private SingleProductTestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        await _sqliteConnection.OpenAsync();
        _host = await BeaconTestHostHelper.StartSqliteBeaconHostAsync(
            _sqliteConnection,
            auditActorId: "crc-site-a",
            _auditCapture,
            includeReplayCacheAndInMemoryReceipts: true);

        IGxPAuthorityStore store = _host.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        store.Grant(tenantId, "crc-seeder", "beacon.subjects.write");
        store.Grant(tenantId, "sponsor-user", "beacon.consent.write");
        store.Grant(tenantId, "crc-site-a", "beacon.consent.write");
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }

        await _sqliteConnection.DisposeAsync();
    }

    [Fact]
    [GxPRequirement("BEAC-NFR-701")]
    public async Task AmendmentReconsentEndpoint_EnforcesSubjectAuthorityForSponsor_AndSiteScopeForCoordinators()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        var seederIdentity = new GatewayIdentity(
            UserId: "crc-seeder",
            Roles: ["crc"],
            SiteIds: ["*"],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "Seed amendment reconsent subjects",
            StudyIds: [StudyCode]);

        using (HttpClient seedClient = _host.CreateSignedClient(seederIdentity))
        {
            HttpResponseMessage seedA = await seedClient.PostAsJsonAsync(
                "/api/v1/beacon/subjects",
                new { subject_code = "SUBJ-AMEND-A", study_key = StudyCode, site_key = "SITE-A", change_reason = "Seed A" },
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            seedA.StatusCode.Should().Be(HttpStatusCode.Created, await seedA.Content.ReadAsStringAsync(ct));

            HttpResponseMessage seedB = await seedClient.PostAsJsonAsync(
                "/api/v1/beacon/subjects",
                new { subject_code = "SUBJ-AMEND-B", study_key = StudyCode, site_key = "SITE-B", change_reason = "Seed B" },
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            seedB.StatusCode.Should().Be(HttpStatusCode.Created, await seedB.Content.ReadAsStringAsync(ct));
        }

        byte[] gatewaySecret = GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret);
        DateTimeOffset now = SystemClock.Instance.UtcNow;

        // 1. Sponsor role -> 403 Forbidden via SubjectAuthority.AuthorizeParticipantChange.
        string sponsorSig = SigTokenIssuer.Issue(
            new SigTokenGrant("sponsor-user", "Sponsor Admin", ["sponsor"], Path, "econsent.reconsent.sign"),
            now, gatewaySecret);
        using HttpClient sponsorClient = _host.CreateSignedClient(new GatewayIdentity(
            UserId: "sponsor-user",
            Roles: ["sponsor"],
            SiteIds: ["*"],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "Sponsor amendment attempt",
            StudyIds: [StudyCode],
            SigToken: sponsorSig));

        HttpResponseMessage sponsorResp = await sponsorClient.PostAsJsonAsync(
            Path,
            new SubjectReconsentRequest("SUBJ-AMEND-A", StudyCode, "v2.0", 2, IcfSigned: true),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        sponsorResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Site A coordinator targeting Site B subject -> 403 BEACON.SCOPE_DENIED.
        string crcSigCross = SigTokenIssuer.Issue(
            new SigTokenGrant("crc-site-a", "CRC Site A", ["crc"], Path, "econsent.reconsent.sign"),
            now, gatewaySecret);
        using HttpClient crcCrossClient = _host.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-site-a",
            Roles: ["crc"],
            SiteIds: ["SITE-A"],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "Cross-site amendment attempt",
            StudyIds: [StudyCode],
            SigToken: crcSigCross));

        HttpResponseMessage crossSiteResp = await crcCrossClient.PostAsJsonAsync(
            Path,
            new SubjectReconsentRequest("SUBJ-AMEND-B", StudyCode, "v2.0", 2, IcfSigned: true),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        crossSiteResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await crossSiteResp.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.SCOPE_DENIED");

        // 3. Site A coordinator targeting Site A subject -> 200 OK.
        string crcSigSame = SigTokenIssuer.Issue(
            new SigTokenGrant("crc-site-a", "CRC Site A", ["crc"], Path, "econsent.reconsent.sign"),
            now, gatewaySecret);
        using HttpClient crcSameClient = _host.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-site-a",
            Roles: ["crc"],
            SiteIds: ["SITE-A"],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "Authorized site amendment reconsent",
            StudyIds: [StudyCode],
            SigToken: crcSigSame));

        HttpResponseMessage sameSiteResp = await crcSameClient.PostAsJsonAsync(
            Path,
            new SubjectReconsentRequest("SUBJ-AMEND-A", StudyCode, "v2.0", 2, IcfSigned: true),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        sameSiteResp.StatusCode.Should().Be(HttpStatusCode.OK, await sameSiteResp.Content.ReadAsStringAsync(ct));
    }
}
