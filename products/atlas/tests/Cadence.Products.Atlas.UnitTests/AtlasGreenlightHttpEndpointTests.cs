using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Atlas.Startup;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Atlas.UnitTests;

/// <summary>
/// HTTP endpoint unit tests for Atlas site startup greenlight certification and activation gating.
/// </summary>
public sealed class AtlasGreenlightHttpEndpointTests : IAsyncLifetime
{
    private const string StudyCode = "STUDY-GL-01";
    private const string SiteCode = "SITE-GL-01";
    private const string ChangeReason = "21 CFR Part 11 site startup greenlight certification";
    private const string CertifyPath = "/api/v1/atlas/startup/greenlight/certify";

    private SingleProductTestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await AtlasTestHostHelper.StartAtlasHostAsync(
            $"atlas-greenlight-http-{Guid.NewGuid():N}",
            writeLock: new AtlasTestHostHelper.AlwaysWritableClinicalLock());

        IGxPAuthorityStore store = _host.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        foreach (string cap in new[] { "atlas.startup.read", "atlas.startup.write", "atlas.webhooks.etmf" })
        {
            store.Grant(tenantId, "ctm-part11-1", cap);
        }

        store.Grant(tenantId, "pi-part11-1", "folio.ecrf.enter", SiteCode);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    [GxPRequirement("PRD-SSU-003")]
    [GxPRequirement("PRD-SYS-001")]
    [GxPRequirement("PRD-SYS-003")]
    public async Task CertifyGreenlightEndpoint_EnforcesPart11SignatureReplayProtection_ServerSideFacets_AndUnifiedActivationGate()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();

        var identity = new GatewayIdentity(
            UserId: "ctm-part11-1",
            Roles: ["CTM"],
            SiteIds: [SiteCode],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: ChangeReason,
            StudyIds: [StudyCode]);

        var requestPayload = new SiteGreenlightRequest(
            tenantId,
            studyId,
            siteId,
            "US",
            RegulatoryApproved: true,
            ContractExecuted: true,
            EssentialDocumentsFiled: true,
            StaffDelegated: true,
            TrainingComplete: true,
            SupplyReady: true,
            ReasonForChange: ChangeReason,
            StudyCode: StudyCode,
            SiteCode: SiteCode);

        // 1. Missing X-Sig-Token -> 401 REAUTHENTICATION_REQUIRED with zero DB writes.
        using (HttpClient unsignedClient = _host.CreateSignedClient(identity))
        {
            HttpResponseMessage missingSigResp = await unsignedClient.PostAsJsonAsync(
                CertifyPath, requestPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            missingSigResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            string missingBody = await missingSigResp.Content.ReadAsStringAsync(ct);
            missingBody.Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        using (IServiceScope verifyEmptyScope = _host.Services.CreateScope())
        {
            AtlasDbContext db = verifyEmptyScope.ServiceProvider.GetRequiredService<AtlasDbContext>();
            (await db.SiteGreenlightRecords.CountAsync(ct)).Should().Be(0, "401 must fail closed before writing greenlight records");
        }

        // 2. Valid X-Sig-Token when EssentialDocumentsFiled & StaffDelegated lack persisted evidence -> 422 with unfulfilled_facets.
        string firstSigToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: CertifyPath,
            semanticAction: "atlas.greenlight.certify",
            roles: ["CTM"]);

        using (HttpClient signedClient1 = _host.CreateSignedClient(identity with { SigToken = firstSigToken }))
        {
            HttpResponseMessage unverifiedResp = await signedClient1.PostAsJsonAsync(
                CertifyPath, requestPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            unverifiedResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            string unverifiedBody = await unverifiedResp.Content.ReadAsStringAsync(ct);
            unverifiedBody.Should().Contain("EssentialDocumentsFiled");
            unverifiedBody.Should().Contain("StaffDelegated");
        }

        // 3. Seed persisted evidence (essential document + active DoA assignment).
        using (IServiceScope seedScope = _host.Services.CreateScope())
        {
            IAtlasDocumentService documents = seedScope.ServiceProvider.GetRequiredService<IAtlasDocumentService>();
            IAtlasDelegationService delegation = seedScope.ServiceProvider.GetRequiredService<IAtlasDelegationService>();

            var piCaller = new GxPCallerContext(
                "pi-part11-1",
                tenantId,
                new HashSet<string>(["principal_investigator"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>([SiteCode], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>([StudyCode], StringComparer.OrdinalIgnoreCase),
                false,
                null);

            await documents.FileDocumentAsync(
                piCaller,
                new EssentialDocumentFilingRequest(
                    tenantId,
                    studyId,
                    siteId,
                    "05.02.01",
                    "Form FDA 1572",
                    "fda-1572-gl.pdf",
                    "application/pdf",
                    Encoding.UTF8.GetBytes("%PDF-1.7 FDA 1572"),
                    "File FDA 1572 for greenlight"),
                ct);

            await delegation.GrantDelegationAsync(
                piCaller,
                new DoaAssignmentRequest(
                    tenantId,
                    studyId,
                    siteId,
                    "crc-part11-1",
                    "folio.ecrf.enter",
                    SiteCode,
                    "Dr. Elena Vance, MD",
                    "DELEGATE_SITE_DUTY",
                    "Delegate eCRF entry for site greenlight"),
                ct);
        }

        // 4. Fresh X-Sig-Token with all 6 facets verified -> 200 OK with HMAC greenlight token & signature receipt.
        string certifySigToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: CertifyPath,
            semanticAction: "atlas.greenlight.certify",
            roles: ["CTM"]);

        using (HttpClient signedClient2 = _host.CreateSignedClient(identity with { SigToken = certifySigToken }))
        {
            HttpResponseMessage certifyResp = await signedClient2.PostAsJsonAsync(
                CertifyPath, requestPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            certifyResp.StatusCode.Should().Be(HttpStatusCode.OK);
            SiteGreenlightStatus? certified = await certifyResp.Content.ReadFromJsonAsync<SiteGreenlightStatus>(
                SingleProductTestHost.PlatformJsonOptions, ct);

            certified.Should().NotBeNull();
            certified!.IsGreenlit.Should().BeTrue();
            certified.Status.Should().Be("Greenlit");
            certified.CertifiedBy.Should().Be(identity.UserId);
            certified.CertifiedAtUtc.Should().NotBeNull();
            certified.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
            certified.GreenlightToken.Should().NotBeNullOrWhiteSpace();
            AtlasGreenlightTokenService.VerifyToken(
                certified.GreenlightToken,
                SiteCode,
                StudyCode,
                TestSecurityContext.GatewaySecret,
                certified.CertifiedAtUtc!.Value).Should().BeTrue();

            // 5. Replaying the exact same X-Sig-Token -> 401 REAUTHENTICATION_REQUIRED.
            HttpResponseMessage replayResp = await signedClient2.PostAsJsonAsync(
                CertifyPath, requestPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            string replayBody = await replayResp.Content.ReadAsStringAsync(ct);
            replayBody.Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 6. Site activation returns 422 before eTMF completeness, and 200 OK once eTMF completeness is synced.
        using HttpClient client = _host.CreateSignedClient(identity);
        HttpResponseMessage blockedActivateResp = await client.PostAsJsonAsync(
            $"/api/v1/atlas/sites/{SiteCode}/activate",
            new SiteActivationRequest(StudyCode),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        blockedActivateResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        HttpResponseMessage webhookResp = await client.PostAsJsonAsync(
            "/api/v1/atlas/webhooks/etmf",
            new EtmfCompletenessWebhookPayload(StudyCode, SiteCode, "SITE_ACTIVATION", true, []),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        webhookResp.StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage activateResp = await client.PostAsJsonAsync(
            $"/api/v1/atlas/sites/{SiteCode}/activate",
            new SiteActivationRequest(StudyCode),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        activateResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
