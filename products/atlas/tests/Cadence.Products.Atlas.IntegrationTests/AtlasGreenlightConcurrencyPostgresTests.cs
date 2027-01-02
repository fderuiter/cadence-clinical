using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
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

namespace Cadence.Products.Atlas.IntegrationTests;

/// <summary>
/// Real HTTP API + PostgreSQL regression tests proving that Atlas greenlight certification
/// enforces optimistic concurrency against the reviewed readiness revision across concurrent
/// re-evaluations, DoA revocations, and eTMF completeness webhook updates.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AtlasGreenlightConcurrencyPostgresTests(AtlasPostgresFixture fixture)
    : IClassFixture<AtlasPostgresFixture>
{
    private const string EvaluatePath = "/api/v1/atlas/startup/greenlight";
    private const string CertifyPath = "/api/v1/atlas/startup/greenlight/certify";
    private const string GrantDoaPath = "/api/v1/atlas/delegation/grant";
    private const string RevokeDoaPath = "/api/v1/atlas/delegation/revoke";
    private const string EtmfWebhookPath = "/api/v1/atlas/webhooks/etmf";
    private const string StudyCode = "STUDY-GL-PG-01";
    private const string SiteCode = "SITE-GL-PG-01";
    private const string ChangeReason = "21 CFR Part 11 site startup greenlight concurrency verification";

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("PRD-SSU-003")]
    [GxPRequirement("PRD-SYS-001")]
    [GxPRequirement("PRD-SYS-003")]
    public async Task CertifyGreenlight_OverRealApiAndPostgres_RejectsStaleRevisionsFromReEvaluationDoaAndEtmf_AndCertifiesCurrentRevision()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string rlsConnectionString = fixture.RlsConnectionString!;

        await using SingleProductTestHost host = await AtlasPostgresFixture.StartHostAsync(rlsConnectionString, ct);

        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        string tenantCode = TestSecurityContext.TenantCode;
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        string studyKeyStr = studyId.Value.ToString("D");
        string siteKeyStr = siteId.Value.ToString("D");

        IGxPAuthorityStore authority = host.Services.GetRequiredService<IGxPAuthorityStore>();
        foreach (string cap in new[]
        {
            "atlas.startup.read",
            "atlas.startup.write",
            "atlas.documents.write",
            "atlas.documents.sign_off",
            "atlas.delegation.manage",
            "atlas.webhooks.etmf",
        })
        {
            authority.Grant(tenantId, "ctm-pg-1", cap);
        }

        authority.Grant(tenantId, "pi-pg-1", "atlas.documents.write");
        authority.Grant(tenantId, "pi-pg-1", "atlas.delegation.manage");
        authority.Grant(tenantId, "pi-pg-1", "folio.ecrf.enter", SiteCode);

        var ctmIdentity = new GatewayIdentity(
            UserId: "ctm-pg-1",
            Roles: ["CTM"],
            SiteIds: [SiteCode, siteKeyStr],
            TenantId: tenantCode,
            ChangeReason: ChangeReason,
            StudyIds: [StudyCode, studyKeyStr]);

        var piIdentity = new GatewayIdentity(
            UserId: "pi-pg-1",
            Roles: ["principal_investigator"],
            SiteIds: [SiteCode, siteKeyStr],
            TenantId: tenantCode,
            ChangeReason: "PI delegation management",
            StudyIds: [StudyCode, studyKeyStr]);

        var unauthorizedIdentity = new GatewayIdentity(
            UserId: "viewer-pg-1",
            Roles: ["Viewer"],
            SiteIds: [SiteCode, siteKeyStr],
            TenantId: tenantCode,
            ChangeReason: ChangeReason,
            StudyIds: [StudyCode, studyKeyStr]);

        // Seed all four required site essential documents (05.02.01-05.02.04) + Part 11 sign-off + active DoA via real HTTP API against PostgreSQL.
        using (HttpClient piClient = host.CreateSignedClient(piIdentity))
        {
            (string Code, string Title, string File)[] requiredDocs =
            [
                ("05.02.01", "Form FDA 1572", "fda-1572-pg.pdf"),
                ("05.02.02", "Financial Disclosure", "fin-disclosure-pg.pdf"),
                ("05.02.03", "Principal Investigator CV", "pi-cv-pg.pdf"),
                ("05.02.04", "Medical License", "medical-license-pg.pdf"),
            ];

            foreach ((string code, string title, string file) in requiredDocs)
            {
                HttpResponseMessage docResp = await piClient.PostAsJsonAsync(
                    "/api/v1/atlas/documents",
                    new
                    {
                        study_key = studyId.Value,
                        site_key = siteId.Value,
                        tmf_zone_code = code,
                        title,
                        file_name = file,
                        content_type = "application/pdf",
                        content_base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes($"%PDF-1.7 {title}")),
                        reason_for_change = $"File {title} for PostgreSQL greenlight test",
                    },
                    SingleProductTestHost.PlatformJsonOptions,
                    ct);
                docResp.StatusCode.Should().Be(HttpStatusCode.Created);
                EssentialDocumentDescriptor? createdDoc = await docResp.Content.ReadFromJsonAsync<EssentialDocumentDescriptor>(
                    SingleProductTestHost.PlatformJsonOptions, ct);
                createdDoc.Should().NotBeNull();

                string signOffPath = $"/api/v1/atlas/documents/{createdDoc!.DocumentId:D}/sign-off";
                string docSigToken = TestSecurityContext.CreateSigToken(
                    userId: ctmIdentity.UserId,
                    action: signOffPath,
                    semanticAction: "atlas.documents.sign_off",
                    roles: ["CTM"]);
                using HttpClient signedCtmDoc = host.CreateSignedClient(ctmIdentity with { SigToken = docSigToken });
                HttpResponseMessage signOffResp = await signedCtmDoc.PostAsJsonAsync(
                    signOffPath,
                    new SignOffEssentialDocumentRequest("APPROVE_ESSENTIAL_DOCUMENT", ExpectedVersionIndex: 1),
                    SingleProductTestHost.PlatformJsonOptions,
                    ct);
                signOffResp.StatusCode.Should().Be(HttpStatusCode.OK);
            }

            string grantSigToken = TestSecurityContext.CreateSigToken(
                userId: piIdentity.UserId,
                action: AtlasDelegationEndpoints.BuildDoaSignatureAction("grant", studyId, siteId, "crc-pg-1", "folio.ecrf.enter", SiteCode),
                semanticAction: "atlas.delegation.grant",
                roles: ["principal_investigator"]);
            using HttpClient signedPiGrant = host.CreateSignedClient(piIdentity with { SigToken = grantSigToken });
            HttpResponseMessage doaResp = await signedPiGrant.PostAsJsonAsync(
                GrantDoaPath,
                new DoaAssignmentRequest(
                    tenantId,
                    studyId,
                    siteId,
                    "crc-pg-1",
                    "folio.ecrf.enter",
                    SiteCode,
                    "Dr. Elena Vance, MD",
                    "DELEGATE_SITE_DUTY",
                    "Delegate eCRF entry for site greenlight"),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            doaResp.StatusCode.Should().Be(HttpStatusCode.OK);
            DoaPropagationReceipt? doa = await doaResp.Content.ReadFromJsonAsync<DoaPropagationReceipt>(
                SingleProductTestHost.PlatformJsonOptions, ct);
            doa.Should().NotBeNull();
            doa!.Status.Should().Be("Active");
        }

        // Evaluate initial greenlight readiness (all 6 facets satisfied) -> capture revision R1.
        var readyRequest = new SiteGreenlightRequest(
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
            ReasonForChange: "Evaluate full site readiness",
            StudyCode: StudyCode,
            SiteCode: SiteCode);

        string revisionR1;
        using (HttpClient ctmClient = host.CreateSignedClient(ctmIdentity))
        {
            HttpResponseMessage evalResp = await ctmClient.PostAsJsonAsync(
                EvaluatePath, readyRequest, SingleProductTestHost.PlatformJsonOptions, ct);
            evalResp.StatusCode.Should().Be(HttpStatusCode.OK);
            SiteGreenlightStatus? evaluated = await evalResp.Content.ReadFromJsonAsync<SiteGreenlightStatus>(
                SingleProductTestHost.PlatformJsonOptions, ct);
            evaluated.Should().NotBeNull();
            evaluated!.IsGreenlit.Should().BeFalse();
            evaluated.CompletedFacetCount.Should().Be(6);
            evaluated.ReadinessRevision.Should().NotBeNullOrWhiteSpace();
            revisionR1 = evaluated.ReadinessRevision!;
            evalResp.Headers.ETag?.Tag.Should().Be($"\"{revisionR1}\"");

            // Authorization check is preserved: unauthorized caller cannot certify even with a signed token.
            string unauthSig = TestSecurityContext.CreateSigToken(
                userId: unauthorizedIdentity.UserId,
                action: AtlasEndpoints.BuildGreenlightCertifySignatureAction(studyId, siteId, revisionR1),
                semanticAction: "atlas.greenlight.certify",
                roles: ["Viewer"]);
            using HttpClient unauthClient = host.CreateSignedClient(unauthorizedIdentity with { SigToken = unauthSig });
            HttpResponseMessage unauthResp = await unauthClient.PostAsJsonAsync(
                CertifyPath,
                readyRequest with { ExpectedReadinessRevision = revisionR1 },
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            unauthResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            // --- Scenario A: Concurrent re-evaluation invalidates R1 -> R2 ---
            HttpResponseMessage reevalResp = await ctmClient.PostAsJsonAsync(
                EvaluatePath,
                readyRequest with { SupplyReady = false, ReasonForChange = "Supply shipment delayed" },
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            reevalResp.StatusCode.Should().Be(HttpStatusCode.OK);
            SiteGreenlightStatus? reevaluated = await reevalResp.Content.ReadFromJsonAsync<SiteGreenlightStatus>(
                SingleProductTestHost.PlatformJsonOptions, ct);
            reevaluated!.ReadinessRevision.Should().NotBe(revisionR1);

            // Signer who reviewed R1 attempts to certify using body expected_readiness_revision = R1 -> 409 CONCURRENCY_CONFLICT.
            string staleSigR1 = TestSecurityContext.CreateSigToken(
                userId: ctmIdentity.UserId,
                action: AtlasEndpoints.BuildGreenlightCertifySignatureAction(studyId, siteId, revisionR1),
                semanticAction: "atlas.greenlight.certify",
                roles: ["CTM"]);
            using (HttpClient staleClient = host.CreateSignedClient(ctmIdentity with { SigToken = staleSigR1 }))
            {
                HttpResponseMessage conflictResp = await staleClient.PostAsJsonAsync(
                    CertifyPath,
                    readyRequest with { ExpectedReadinessRevision = revisionR1 },
                    SingleProductTestHost.PlatformJsonOptions,
                    ct);
                conflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
                (await conflictResp.Content.ReadAsStringAsync(ct)).Should().Contain("CONCURRENCY_CONFLICT");

                // Same stale revision via If-Match header -> 412 Precondition Failed.
                using var ifMatchReq = new HttpRequestMessage(HttpMethod.Post, CertifyPath)
                {
                    Content = JsonContent.Create(
                        readyRequest with { ExpectedReadinessRevision = revisionR1 },
                        options: SingleProductTestHost.PlatformJsonOptions),
                };
                ifMatchReq.Headers.TryAddWithoutValidation("If-Match", $"\"{revisionR1}\"");
                HttpResponseMessage precondResp = await staleClient.SendAsync(ifMatchReq, ct);
                precondResp.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
                (await precondResp.Content.ReadAsStringAsync(ct)).Should().Contain("CONCURRENCY_CONFLICT");

                // Retrying the old R1 signature against the newer R2 revision must fail closed (401).
                HttpResponseMessage retryOldSigResp = await staleClient.PostAsJsonAsync(
                    CertifyPath,
                    readyRequest with { ExpectedReadinessRevision = reevaluated.ReadinessRevision },
                    SingleProductTestHost.PlatformJsonOptions,
                    ct);
                retryOldSigResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
                (await retryOldSigResp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
            }

            // Restore SupplyReady = true -> capture revision R3.
            HttpResponseMessage restoreResp = await ctmClient.PostAsJsonAsync(
                EvaluatePath,
                readyRequest with { ReasonForChange = "Supply shipment confirmed" },
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            restoreResp.StatusCode.Should().Be(HttpStatusCode.OK);
            string revisionR3 = (await restoreResp.Content.ReadFromJsonAsync<SiteGreenlightStatus>(
                SingleProductTestHost.PlatformJsonOptions, ct))!.ReadinessRevision!;

            // --- Scenario B: External eTMF completeness webhook marks SITE_ACTIVATION incomplete, invalidating R3 ---
            HttpResponseMessage etmfIncompleteResp = await ctmClient.PostAsJsonAsync(
                EtmfWebhookPath,
                new EtmfCompletenessWebhookPayload(StudyCode, SiteCode, "SITE_ACTIVATION", false, ["05.02.01"]),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            etmfIncompleteResp.StatusCode.Should().Be(HttpStatusCode.OK);

            string staleSigR3 = TestSecurityContext.CreateSigToken(
                userId: ctmIdentity.UserId,
                action: AtlasEndpoints.BuildGreenlightCertifySignatureAction(studyId, siteId, revisionR3),
                semanticAction: "atlas.greenlight.certify",
                roles: ["CTM"]);
            using (HttpClient staleEtmfClient = host.CreateSignedClient(ctmIdentity with { SigToken = staleSigR3 }))
            {
                HttpResponseMessage etmfConflictResp = await staleEtmfClient.PostAsJsonAsync(
                    CertifyPath,
                    readyRequest with { ExpectedReadinessRevision = revisionR3 },
                    SingleProductTestHost.PlatformJsonOptions,
                    ct);
                etmfConflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            }

            // Restore eTMF completeness -> read current revision R4 via GET /greenlight.
            HttpResponseMessage etmfCompleteResp = await ctmClient.PostAsJsonAsync(
                EtmfWebhookPath,
                new EtmfCompletenessWebhookPayload(StudyCode, SiteCode, "SITE_ACTIVATION", true, []),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            etmfCompleteResp.StatusCode.Should().Be(HttpStatusCode.OK);

            HttpResponseMessage statusR4Resp = await ctmClient.GetAsync(
                $"/api/v1/atlas/startup/studies/{studyKeyStr}/sites/{siteKeyStr}/greenlight", ct);
            statusR4Resp.StatusCode.Should().Be(HttpStatusCode.OK);
            string revisionR4 = (await statusR4Resp.Content.ReadFromJsonAsync<SiteGreenlightStatus>(
                SingleProductTestHost.PlatformJsonOptions, ct))!.ReadinessRevision!;
            revisionR4.Should().NotBe(revisionR3);

            // --- Scenario C: External DoA revocation invalidates R4 ---
            string revokeSig = TestSecurityContext.CreateSigToken(
                userId: piIdentity.UserId,
                action: AtlasDelegationEndpoints.BuildDoaSignatureAction("revoke", studyId, siteId, "crc-pg-1", "folio.ecrf.enter", SiteCode),
                semanticAction: "atlas.delegation.revoke",
                roles: ["principal_investigator"]);
            using (HttpClient signedPiRevoke = host.CreateSignedClient(piIdentity with { SigToken = revokeSig }))
            {
                HttpResponseMessage revokeResp = await signedPiRevoke.PostAsJsonAsync(
                    RevokeDoaPath,
                    new DoaRevocationRequest(
                        tenantId,
                        studyId,
                        siteId,
                        "crc-pg-1",
                        "folio.ecrf.enter",
                        SiteCode,
                        "Dr. Elena Vance, MD",
                        "REVOKE_SITE_DUTY",
                        "CRC reassigned before greenlight"),
                    SingleProductTestHost.PlatformJsonOptions,
                    ct);
                revokeResp.StatusCode.Should().Be(HttpStatusCode.OK);
            }

            string staleSigR4 = TestSecurityContext.CreateSigToken(
                userId: ctmIdentity.UserId,
                action: AtlasEndpoints.BuildGreenlightCertifySignatureAction(studyId, siteId, revisionR4),
                semanticAction: "atlas.greenlight.certify",
                roles: ["CTM"]);
            using HttpClient staleDoaClient = host.CreateSignedClient(ctmIdentity with { SigToken = staleSigR4 });
            using var doaIfMatchReq = new HttpRequestMessage(HttpMethod.Post, CertifyPath)
            {
                Content = JsonContent.Create(
                    readyRequest with { ExpectedReadinessRevision = revisionR4 },
                    options: SingleProductTestHost.PlatformJsonOptions),
            };
            doaIfMatchReq.Headers.TryAddWithoutValidation("If-Match", $"\"{revisionR4}\"");
            HttpResponseMessage doaConflictResp = await staleDoaClient.SendAsync(doaIfMatchReq, ct);
            doaConflictResp.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        }

        // Verify PostgreSQL state after all stale attempts: zero certification and zero CERTIFY_GREENLIGHT audit entries.
        using (IServiceScope verifyStaleScope = host.Services.CreateScope())
        using (verifyStaleScope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenantId.Value))
        {
            AtlasDbContext db = verifyStaleScope.ServiceProvider.GetRequiredService<AtlasDbContext>();
            AtlasSiteGreenlightRecord record = await db.SiteGreenlightRecords
                .SingleAsync(r => r.StudyKey == studyId && r.SiteKey == siteId, ct);
            record.IsGreenlit.Should().BeFalse("stale certification attempts must never certify the site");
            record.GreenlightToken.Should().BeNull();
            record.CertifiedBy.Should().BeNull();

            int certifyAuditCount = await db.AuditLogEntries
                .CountAsync(
                    a => EF.Property<ClinicalTenantId>(a, StandaloneTenantModelExtensions.TenantPropertyName) == tenantId
                        && a.Action == "CERTIFY_GREENLIGHT",
                    ct);
            certifyAuditCount.Should().Be(0, "rejected stale attempts must never emit CERTIFY_GREENLIGHT audit entries");
        }

        // --- Control: Restore DoA, re-review current readiness revision R5, sign R5, and certify successfully ---
        string grantSig2 = TestSecurityContext.CreateSigToken(
            userId: piIdentity.UserId,
            action: AtlasDelegationEndpoints.BuildDoaSignatureAction("grant", studyId, siteId, "crc-pg-2", "folio.ecrf.enter", SiteCode),
            semanticAction: "atlas.delegation.grant",
            roles: ["principal_investigator"]);
        using (HttpClient signedPiGrant2 = host.CreateSignedClient(piIdentity with { SigToken = grantSig2 }))
        {
            HttpResponseMessage doaResp2 = await signedPiGrant2.PostAsJsonAsync(
                GrantDoaPath,
                new DoaAssignmentRequest(
                    tenantId,
                    studyId,
                    siteId,
                    "crc-pg-2",
                    "folio.ecrf.enter",
                    SiteCode,
                    "Dr. Elena Vance, MD",
                    "DELEGATE_SITE_DUTY",
                    "Delegate replacement CRC for greenlight"),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            doaResp2.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        string revisionR5;
        using (HttpClient ctmClient = host.CreateSignedClient(ctmIdentity))
        {
            HttpResponseMessage statusR5Resp = await ctmClient.GetAsync(
                $"/api/v1/atlas/startup/studies/{studyKeyStr}/sites/{siteKeyStr}/greenlight", ct);
            statusR5Resp.StatusCode.Should().Be(HttpStatusCode.OK);
            SiteGreenlightStatus? statusR5 = await statusR5Resp.Content.ReadFromJsonAsync<SiteGreenlightStatus>(
                SingleProductTestHost.PlatformJsonOptions, ct);
            statusR5.Should().NotBeNull();
            statusR5!.CompletedFacetCount.Should().Be(6);
            statusR5.IsGreenlit.Should().BeFalse();
            revisionR5 = statusR5.ReadinessRevision!;
            statusR5Resp.Headers.ETag?.Tag.Should().Be($"\"{revisionR5}\"");
        }

        string currentSigR5 = TestSecurityContext.CreateSigToken(
            userId: ctmIdentity.UserId,
            action: AtlasEndpoints.BuildGreenlightCertifySignatureAction(studyId, siteId, revisionR5),
            semanticAction: "atlas.greenlight.certify",
            roles: ["CTM"]);

        using (HttpClient currentClient = host.CreateSignedClient(ctmIdentity with { SigToken = currentSigR5 }))
        {
            SiteGreenlightRequest certifyPayload = readyRequest with { ExpectedReadinessRevision = revisionR5 };
            using var certifyReq = new HttpRequestMessage(HttpMethod.Post, CertifyPath)
            {
                Content = JsonContent.Create(certifyPayload, options: SingleProductTestHost.PlatformJsonOptions),
            };
            certifyReq.Headers.TryAddWithoutValidation("If-Match", $"\"{revisionR5}\"");

            HttpResponseMessage certifyResp = await currentClient.SendAsync(certifyReq, ct);
            certifyResp.StatusCode.Should().Be(HttpStatusCode.OK);
            SiteGreenlightStatus? certified = await certifyResp.Content.ReadFromJsonAsync<SiteGreenlightStatus>(
                SingleProductTestHost.PlatformJsonOptions, ct);
            certified.Should().NotBeNull();
            certified!.IsGreenlit.Should().BeTrue();
            certified.Status.Should().Be("Greenlit");
            certified.ReadinessRevision.Should().NotBe(revisionR5);
            certifyResp.Headers.ETag?.Tag.Should().Be($"\"{certified.ReadinessRevision}\"");
            certified.CertifiedBy.Should().Be(ctmIdentity.UserId);
            certified.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
            certified.GreenlightToken.Should().NotBeNullOrWhiteSpace();
            AtlasGreenlightTokenService.VerifyToken(
                certified.GreenlightToken,
                SiteCode,
                StudyCode,
                TestSecurityContext.GatewaySecret,
                certified.CertifiedAtUtc!.Value).Should().BeTrue();

            // Single-use signature replay is still rejected after successful certification.
            HttpResponseMessage replayResp = await currentClient.PostAsJsonAsync(
                CertifyPath, certifyPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // Verify persisted PostgreSQL state and Merkle audit chain integrity.
        using (IServiceScope finalScope = host.Services.CreateScope())
        using (finalScope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenantId.Value))
        {
            AtlasDbContext db = finalScope.ServiceProvider.GetRequiredService<AtlasDbContext>();
            AtlasSiteGreenlightRecord record = await db.SiteGreenlightRecords
                .SingleAsync(r => r.StudyKey == studyId && r.SiteKey == siteId, ct);
            record.IsGreenlit.Should().BeTrue();
            record.CertifiedBy.Should().Be(ctmIdentity.UserId);
            record.GreenlightToken.Should().NotBeNullOrWhiteSpace();

            int certifyAuditCount = await db.AuditLogEntries
                .CountAsync(
                    a => EF.Property<ClinicalTenantId>(a, StandaloneTenantModelExtensions.TenantPropertyName) == tenantId
                        && a.Action == "CERTIFY_GREENLIGHT",
                    ct);
            certifyAuditCount.Should().Be(1, "exactly one CERTIFY_GREENLIGHT audit entry should exist after current-revision sign-off");

            GxPAuditChainVerificationOutcome auditOutcome = await GxPAuditChainVerifier.VerifyDbContextChainAsync(
                db, tenantId, "AtlasSiteGreenlightRecord", ct);
            auditOutcome.Result.IsValid.Should().BeTrue("Atlas Merkle audit chain must remain intact");
        }
    }
}
