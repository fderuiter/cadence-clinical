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
using Cadence.Products.Atlas.Endpoints;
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
    private const string EvaluatePath = "/api/v1/atlas/startup/greenlight";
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

        var evaluatePayload = new SiteGreenlightRequest(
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
                CertifyPath,
                evaluatePayload with { ExpectedReadinessRevision = "v1-missing" },
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            missingSigResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            string missingBody = await missingSigResp.Content.ReadAsStringAsync(ct);
            missingBody.Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        using (IServiceScope verifyEmptyScope = _host.Services.CreateScope())
        {
            AtlasDbContext db = verifyEmptyScope.ServiceProvider.GetRequiredService<AtlasDbContext>();
            (await db.SiteGreenlightRecords.CountAsync(ct)).Should().Be(0, "401 must fail closed before writing greenlight records");
        }

        // 1b. Evaluate readiness to obtain the initial revision token and ETag.
        string initialRevision;
        using (HttpClient evalClient = _host.CreateSignedClient(identity))
        {
            HttpResponseMessage evalResp = await evalClient.PostAsJsonAsync(
                EvaluatePath, evaluatePayload, SingleProductTestHost.PlatformJsonOptions, ct);
            evalResp.StatusCode.Should().Be(HttpStatusCode.OK);
            SiteGreenlightStatus? evaluated = await evalResp.Content.ReadFromJsonAsync<SiteGreenlightStatus>(
                SingleProductTestHost.PlatformJsonOptions, ct);
            evaluated.Should().NotBeNull();
            evaluated!.ReadinessRevision.Should().NotBeNullOrWhiteSpace();
            initialRevision = evaluated.ReadinessRevision!;
            evalResp.Headers.ETag?.Tag.Should().Be($"\"{initialRevision}\"");
        }

        // 2. Valid revision-bound X-Sig-Token when EssentialDocumentsFiled & StaffDelegated lack persisted evidence -> 422 with unfulfilled_facets.
        string firstSigToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasEndpoints.BuildGreenlightCertifySignatureAction(studyId, siteId, initialRevision),
            semanticAction: "atlas.greenlight.certify",
            roles: ["CTM"]);

        using (HttpClient signedClient1 = _host.CreateSignedClient(identity with { SigToken = firstSigToken }))
        {
            HttpResponseMessage unverifiedResp = await signedClient1.PostAsJsonAsync(
                CertifyPath,
                evaluatePayload with { ExpectedReadinessRevision = initialRevision },
                SingleProductTestHost.PlatformJsonOptions,
                ct);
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

            (string Code, string Title, string File)[] requiredDocs =
            [
                ("05.02.01", "Form FDA 1572", "fda-1572-gl.pdf"),
                ("05.02.02", "Financial Disclosure", "fin-disclosure-gl.pdf"),
                ("05.02.03", "Principal Investigator CV", "pi-cv-gl.pdf"),
                ("05.02.04", "Medical License", "medical-license-gl.pdf"),
            ];

            for (int i = 0; i < requiredDocs.Length; i++)
            {
                (string code, string title, string file) = requiredDocs[i];
                EssentialDocumentDescriptor draft = await documents.FileDocumentAsync(
                    piCaller,
                    new EssentialDocumentFilingRequest(
                        tenantId,
                        studyId,
                        siteId,
                        code,
                        title,
                        file,
                        "application/pdf",
                        Encoding.UTF8.GetBytes($"%PDF-1.7 {title}"),
                        $"File {title} for greenlight"),
                    ct);
                await documents.SignOffDocumentAsync(
                    piCaller with { ActorId = "qc-part11-approver" },
                    tenantId,
                    draft.DocumentId,
                    "APPROVE_ESSENTIAL_DOCUMENT",
                    $"Sign off {title} for greenlight",
                    "Dr. QC Approver, MD",
                    $"sig-gl-doc-{i + 1}",
                    expectedVersionIndex: 1,
                    ct);
            }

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

        // 3b. Read updated readiness status after persisted evidence changed the live revision.
        string readyRevision;
        using (HttpClient statusClient = _host.CreateSignedClient(identity))
        {
            HttpResponseMessage statusResp = await statusClient.GetAsync(
                $"/api/v1/atlas/startup/studies/{studyId.Value:D}/sites/{siteId.Value:D}/greenlight", ct);
            statusResp.StatusCode.Should().Be(HttpStatusCode.OK);
            SiteGreenlightStatus? refreshed = await statusResp.Content.ReadFromJsonAsync<SiteGreenlightStatus>(
                SingleProductTestHost.PlatformJsonOptions, ct);
            refreshed.Should().NotBeNull();
            refreshed!.ReadinessRevision.Should().NotBeNullOrWhiteSpace();
            refreshed.ReadinessRevision.Should().NotBe(initialRevision, "persisted evidence must advance the readiness revision");
            readyRevision = refreshed.ReadinessRevision!;
            statusResp.Headers.ETag?.Tag.Should().Be($"\"{readyRevision}\"");
        }

        // 3c. Attempting to certify with the stale pre-evidence revision fails with 409 CONCURRENCY_CONFLICT.
        string staleSigToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasEndpoints.BuildGreenlightCertifySignatureAction(studyId, siteId, initialRevision),
            semanticAction: "atlas.greenlight.certify",
            roles: ["CTM"]);

        using (HttpClient staleClient = _host.CreateSignedClient(identity with { SigToken = staleSigToken }))
        {
            HttpResponseMessage staleResp = await staleClient.PostAsJsonAsync(
                CertifyPath,
                evaluatePayload with { ExpectedReadinessRevision = initialRevision },
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            staleResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            string staleBody = await staleResp.Content.ReadAsStringAsync(ct);
            staleBody.Should().Contain("CONCURRENCY_CONFLICT");

            // Retrying the old revision-bound signature against the newer revision must fail closed (401).
            HttpResponseMessage oldSigRetryResp = await staleClient.PostAsJsonAsync(
                CertifyPath,
                evaluatePayload with { ExpectedReadinessRevision = readyRevision },
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            oldSigRetryResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await oldSigRetryResp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 3d. Wildcard If-Match: * or missing expected_readiness_revision fails closed (401).
        string freshUnusedSigToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasEndpoints.BuildGreenlightCertifySignatureAction(studyId, siteId, readyRevision),
            semanticAction: "atlas.greenlight.certify",
            roles: ["CTM"]);
        using (HttpClient wildcardClient = _host.CreateSignedClient(identity with { SigToken = freshUnusedSigToken }))
        {
            using var wildcardReq = new HttpRequestMessage(HttpMethod.Post, CertifyPath)
            {
                Content = JsonContent.Create(evaluatePayload, options: SingleProductTestHost.PlatformJsonOptions),
            };
            wildcardReq.Headers.TryAddWithoutValidation("If-Match", "*");
            HttpResponseMessage wildcardResp = await wildcardClient.SendAsync(wildcardReq, ct);
            wildcardResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 4. Fresh revision-bound X-Sig-Token with current revision & If-Match -> 200 OK with HMAC greenlight token & signature receipt.
        string certifySigToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasEndpoints.BuildGreenlightCertifySignatureAction(studyId, siteId, readyRevision),
            semanticAction: "atlas.greenlight.certify",
            roles: ["CTM"]);

        SiteGreenlightRequest certifyPayload = evaluatePayload with { ExpectedReadinessRevision = readyRevision };
        using (HttpClient signedClient2 = _host.CreateSignedClient(identity with { SigToken = certifySigToken }))
        {
            using var certifyReq = new HttpRequestMessage(HttpMethod.Post, CertifyPath)
            {
                Content = JsonContent.Create(certifyPayload, options: SingleProductTestHost.PlatformJsonOptions),
            };
            certifyReq.Headers.TryAddWithoutValidation("If-Match", $"\"{readyRevision}\"");

            HttpResponseMessage certifyResp = await signedClient2.SendAsync(certifyReq, ct);
            certifyResp.StatusCode.Should().Be(HttpStatusCode.OK);
            SiteGreenlightStatus? certified = await certifyResp.Content.ReadFromJsonAsync<SiteGreenlightStatus>(
                SingleProductTestHost.PlatformJsonOptions, ct);

            certified.Should().NotBeNull();
            certified!.IsGreenlit.Should().BeTrue();
            certified.Status.Should().Be("Greenlit");
            certified.ReadinessRevision.Should().NotBeNullOrWhiteSpace();
            certified.ReadinessRevision.Should().NotBe(readyRevision);
            certifyResp.Headers.ETag?.Tag.Should().Be($"\"{certified.ReadinessRevision}\"");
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
                CertifyPath, certifyPayload, SingleProductTestHost.PlatformJsonOptions, ct);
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
