using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Database.Tenancy;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Endpoints;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Atlas.UnitTests;

/// <summary>
/// HTTP endpoint tests proving that <c>POST /api/v1/atlas/delegation/grant</c> and
/// <c>POST /api/v1/atlas/delegation/revoke</c> enforce step-up 21 CFR Part 11 <c>X-Sig-Token</c>
/// verification, single-use replay protection, and server-verified signer display name binding.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AtlasDelegationHttpEndpointTests : IAsyncLifetime
{
    private const string StudyCode = "STUDY-DOA-01";
    private const string SiteCode = "SITE-DOA-01";
    private const string GrantPath = "/api/v1/atlas/delegation/grant";
    private const string RevokePath = "/api/v1/atlas/delegation/revoke";

    private SingleProductTestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await AtlasTestHostHelper.StartAtlasHostAsync(
            $"atlas-doa-http-{Guid.NewGuid():N}",
            writeLock: new AtlasTestHostHelper.AlwaysWritableClinicalLock(),
            useInMemorySignatureReceipts: true);

        IGxPAuthorityStore store = _host.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        store.Grant(tenantId, "pi-doa-1", "atlas.delegation.manage");
        store.Grant(tenantId, "pi-doa-1", "atlas.delegation.read");
        store.Grant(tenantId, "pi-doa-1", "folio.ecrf.enter", SiteCode);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task DelegationGrantAndRevoke_EnforceStepUpSignature_RejectReplay_AndIgnoreSpoofedSignerDisplayName()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();

        var identity = new GatewayIdentity(
            UserId: "pi-doa-1",
            Roles: ["principal_investigator"],
            SiteIds: [SiteCode, siteId.Value.ToString("D")],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "21 CFR Part 11 Delegation of Authority update",
            StudyIds: [StudyCode, studyId.Value.ToString("D")]);

        var grantPayload = new DoaAssignmentRequest(
            tenantId,
            studyId,
            siteId,
            "crc-delegate-1",
            "folio.ecrf.enter",
            SiteCode,
            "SPOOFED SIGNER NAME",
            "DELEGATE_SITE_DUTY",
            "Delegate eCRF entry to certified CRC");

        // 1. Missing X-Sig-Token on grant -> 401 REAUTHENTICATION_REQUIRED with zero DB writes.
        using (HttpClient unsignedClient = _host.CreateSignedClient(identity))
        {
            HttpResponseMessage resp = await unsignedClient.PostAsJsonAsync(GrantPath, grantPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        string grantAction = AtlasDelegationEndpoints.BuildDoaSignatureAction(
            "grant", studyId, siteId, "crc-delegate-1", "folio.ecrf.enter", SiteCode);

        // 2. Wrong semantic action on grant -> 401 REAUTHENTICATION_REQUIRED.
        string wrongActionToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: grantAction,
            semanticAction: "atlas.greenlight.certify",
            roles: ["principal_investigator"]);
        using (HttpClient wrongActionClient = _host.CreateSignedClient(identity with { SigToken = wrongActionToken }))
        {
            HttpResponseMessage resp = await wrongActionClient.PostAsJsonAsync(GrantPath, grantPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 3. Valid X-Sig-Token on grant -> 200 OK, receipt bound to verified signer (not spoofed) and token jti.
        string grantToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: grantAction,
            semanticAction: "atlas.delegation.grant",
            roles: ["principal_investigator"]);

        DoaPropagationReceipt? grantReceipt;
        using (HttpClient signedGrantClient = _host.CreateSignedClient(identity with { SigToken = grantToken }))
        {
            HttpResponseMessage resp = await signedGrantClient.PostAsJsonAsync(GrantPath, grantPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            string grantBody = await resp.Content.ReadAsStringAsync(ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, because: grantBody);
            grantReceipt = JsonSerializer.Deserialize<DoaPropagationReceipt>(grantBody, SingleProductTestHost.PlatformJsonOptions);
            grantReceipt.Should().NotBeNull();
            grantReceipt!.Status.Should().Be("Active");
            grantReceipt.EffectiveImmediately.Should().BeTrue();
            grantReceipt.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();

            // 4. Replay of identical grant token -> 401 REAUTHENTICATION_REQUIRED.
            HttpResponseMessage replayResp = await signedGrantClient.PostAsJsonAsync(GrantPath, grantPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await replayResp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // Verify persisted receipt in IGxPSignatureReceiptStore ignored SPOOFED SIGNER NAME and bound jti.
        using (IServiceScope scope = _host.Services.CreateScope())
        {
            IGxPSignatureReceiptStore receiptStore = scope.ServiceProvider.GetRequiredService<IGxPSignatureReceiptStore>();
            GxPSignatureReceipt? persisted = await receiptStore.GetAsync(Guid.Parse(grantReceipt!.SignatureReceiptId), ct);
            persisted.Should().NotBeNull();
            persisted!.SignerDisplayName.Should().NotBe("SPOOFED SIGNER NAME");
            persisted.SignerDisplayName.Should().Be(identity.UserId);
            persisted.SignatureTokenId.Should().NotBeNullOrWhiteSpace();
            persisted.KeyId.Should().NotBeNullOrWhiteSpace();
        }

        var revokePayload = new DoaRevocationRequest(
            tenantId,
            studyId,
            siteId,
            "crc-delegate-1",
            "folio.ecrf.enter",
            SiteCode,
            "SPOOFED REVOKER NAME",
            "REVOKE_SITE_DUTY",
            "Revoke eCRF entry upon staff transfer");

        // 5. Missing X-Sig-Token on revoke -> 401 REAUTHENTICATION_REQUIRED.
        using (HttpClient unsignedRevokeClient = _host.CreateSignedClient(identity))
        {
            HttpResponseMessage resp = await unsignedRevokeClient.PostAsJsonAsync(RevokePath, revokePayload, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 6. Valid X-Sig-Token on revoke -> 200 OK, and replay -> 401 REAUTHENTICATION_REQUIRED.
        string revokeAction = AtlasDelegationEndpoints.BuildDoaSignatureAction(
            "revoke", studyId, siteId, "crc-delegate-1", "folio.ecrf.enter", SiteCode);
        string revokeToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: revokeAction,
            semanticAction: "atlas.delegation.revoke",
            roles: ["principal_investigator"]);

        using (HttpClient signedRevokeClient = _host.CreateSignedClient(identity with { SigToken = revokeToken }))
        {
            HttpResponseMessage resp = await signedRevokeClient.PostAsJsonAsync(RevokePath, revokePayload, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            DoaPropagationReceipt? revokeReceipt = await resp.Content.ReadFromJsonAsync<DoaPropagationReceipt>(SingleProductTestHost.PlatformJsonOptions, ct);
            revokeReceipt.Should().NotBeNull();
            revokeReceipt!.Status.Should().Be("Revoked");
            revokeReceipt.EffectiveImmediately.Should().BeTrue();

            HttpResponseMessage replayResp = await signedRevokeClient.PostAsJsonAsync(RevokePath, revokePayload, SingleProductTestHost.PlatformJsonOptions, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await replayResp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }
    }
}
