using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Domain;
using Cadence.Apps.Etmf.Endpoints;
using Cadence.Apps.Etmf.Infrastructure.Persistence;
using Cadence.Apps.Etmf.Services;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

using AtlasComplianceStatusResponse = Cadence.Products.Atlas.Contracts.ComplianceStatusResponse;
using AtlasEtmfCompletenessBatchWebhookPayload = Cadence.Products.Atlas.Contracts.EtmfCompletenessBatchWebhookPayload;
using AtlasEtmfSiteCompletenessItem = Cadence.Products.Atlas.Contracts.EtmfSiteCompletenessItem;
using AtlasSiteActivationRequest = Cadence.Products.Atlas.Contracts.SiteActivationRequest;
using AtlasSiteCode = Cadence.Products.Atlas.Contracts.AtlasSiteCode;
using AtlasSiteComplianceCache = Cadence.Products.Atlas.Compliance.SiteComplianceCache;
using AtlasStudyCode = Cadence.Products.Atlas.Contracts.AtlasStudyCode;

namespace Cadence.UnitTests.Etmf;

/// <summary>
/// Verifies that staging and approving required site artifacts in eTMF posts a signed completeness webhook
/// as <see cref="PermissionMatrix.EtmfServiceRole"/> to Atlas's <c>POST /api/v1/atlas/webhooks/etmf</c> on
/// <c>Cadence.Platform.Host</c>, updating <c>SITE_ACTIVATION</c> completeness for unseeded sites such as <c>SITE-102</c>,
/// propagating signed caller tenant scope (ADR-2548), and unblocking sponsor site activation, subject enrollment, and randomization.
/// </summary>
public sealed class EtmfCompletenessWebhookTests : IDisposable
{
    private const string StudyId = "CADENCE-101";
    private const string SiteId = "SITE-102";
    private const string Reason = "Sponsor clinical QC approval for site startup essential documents";

    private static readonly JsonSerializerOptions PlatformJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly ConcurrentQueue<string?> _observedWebhookTenants = new();
    private readonly ConcurrentQueue<(HttpMethod Method, string Path)> _observedWebhookRequests = new();
    private readonly WebApplicationFactory<Cadence.Platform.Host.Program> _platformFactory;
    private readonly WebApplicationFactory<Cadence.Apps.Etmf.Program> _etmfFactory;

    public EtmfCompletenessWebhookTests()
    {
        _platformFactory = CreatePlatformAtlasFactory();
        var etmfDbName = $"etmf-webhook-{Guid.NewGuid():N}";
        _etmfFactory = new WebApplicationFactory<Cadence.Apps.Etmf.Program>().WithWebHostBuilder(host =>
        {
            host.UseTestGatewaySecret()
                .UseTestPostgresConnectionString()
                .UseTestStorage();

            host.ConfigureTestServices(services =>
            {
                TestSupport.TestEfServiceProviders.RemoveBackgroundHostedServices(services);

                services.RemoveAll<DbContextOptions<EtmfDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<EtmfDbContext>>();
                services.AddDbContext<EtmfDbContext>(options =>
                {
                    options.UseInMemoryDatabase(etmfDbName);
                    options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemory);
                });

                services.AddHttpClient<IEtmfCompletenessWebhookPublisher, HttpEtmfCompletenessWebhookPublisher>(client =>
                {
                    client.BaseAddress = new Uri("http://localhost");
                }).ConfigurePrimaryHttpMessageHandler(() => new RecordingForwardingHandler(
                    _platformFactory.Server.CreateHandler(),
                    _observedWebhookTenants,
                    _observedWebhookRequests));

                services.AddLogging(logging =>
                {
                    logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
                    logging.AddFilter("MassTransit", LogLevel.None);
                });
            });
        });
    }

    public void Dispose()
    {
        _etmfFactory.Dispose();
        _platformFactory.Dispose();
    }

    [Fact]
    public async Task SponsorApprovingSiteArtifactsInEtmf_UpdatesSite102CompletenessOverSignedWebhook_AndUnlocksActivationEnrollmentAndRandomization()
    {
        var ct = TestContext.Current.CancellationToken;

        var craStagerIdentity = new GatewayIdentity(
            UserId: "cra-stager-1",
            Roles: ["CRA"],
            SiteIds: [SiteId],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [StudyId]);

        var sponsorIdentity = new GatewayIdentity(
            UserId: "sponsor-dm-1",
            Roles: ["Data Manager"],
            SiteIds: [SiteId],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [StudyId]);

        using var atlasSponsorClient = _platformFactory.CreateSignedClient(sponsorIdentity);
        using var etmfCraClient = _etmfFactory.CreateSignedClient(craStagerIdentity);
        using var etmfSponsorClient = _etmfFactory.CreateSignedClient(sponsorIdentity);

        // 1. Initially SITE-102 is NOT complete for SITE_ACTIVATION and activation returns 422 Unprocessable Entity.
        var initialStatusResp = await atlasSponsorClient.GetAsync(
            $"/api/v1/atlas/sites/{SiteId}/compliance-status?study_id={StudyId}", ct);
        initialStatusResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var initialStatus = await initialStatusResp.Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(
            PlatformJsonOptions, ct);
        initialStatus.Should().NotBeNull();
        initialStatus!.IsComplete.Should().BeFalse();

        var blockedActivateResp = await atlasSponsorClient.PostAsJsonAsync(
            $"/api/v1/atlas/sites/{SiteId}/activate",
            new AtlasSiteActivationRequest(StudyId),
            PlatformJsonOptions,
            ct);
        blockedActivateResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 2. Stage two startup documents for SITE-102 in eTMF -> webhook reports missing unapproved artifacts.
        var stage1572Resp = await etmfCraClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "FDA Form 1572 signed by Principal Investigator at SITE-102",
                Filename: "FDA_Form_1572_SITE_102.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                ReasonForChange: Reason),
            ct);
        stage1572Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var staged1572 = await stage1572Resp.Content.ReadFromJsonAsync<CraqcStagingItem>(ct);
        staged1572.Should().NotBeNull();

        var stageIrbResp = await etmfCraClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "IRB approval notification letter for SITE-102",
                Filename: "IRB_Approval_SITE_102.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                ReasonForChange: Reason),
            ct);
        stageIrbResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var stagedIrb = await stageIrbResp.Content.ReadFromJsonAsync<CraqcStagingItem>(ct);
        stagedIrb.Should().NotBeNull();

        var pendingStatus = await (await atlasSponsorClient.GetAsync(
                $"/api/v1/atlas/sites/{SiteId}/compliance-status?study_id={StudyId}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(PlatformJsonOptions, ct);
        pendingStatus!.IsComplete.Should().BeFalse();
        pendingStatus.MissingDocuments.Should().Contain(["FDA Form 1572", "IRB/IEC Approval Notification"]);

        // 3. Sponsor DM reviews and approves first document -> still 1 missing artifact (IRB/IEC Approval Notification).
        var review1572Resp = await PostQcReviewAsync(
            sponsorIdentity,
            staged1572!.DocumentId,
            new CraqcReviewRequest("ACCEPT", Reason),
            ct);
        review1572Resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var partialStatus = await (await atlasSponsorClient.GetAsync(
                $"/api/v1/atlas/sites/{SiteId}/compliance-status?study_id={StudyId}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(PlatformJsonOptions, ct);
        partialStatus!.IsComplete.Should().BeFalse();
        partialStatus.MissingDocuments.Should().Equal("IRB/IEC Approval Notification");

        // 4. Sponsor DM reviews and approves second document -> SITE_ACTIVATION becomes IsComplete = true!
        var reviewIrbResp = await PostQcReviewAsync(
            sponsorIdentity,
            stagedIrb!.DocumentId,
            new CraqcReviewRequest("ACCEPT", Reason),
            ct);
        reviewIrbResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var completeStatus = await (await atlasSponsorClient.GetAsync(
                $"/api/v1/atlas/sites/{SiteId}/compliance-status?study_id={StudyId}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(PlatformJsonOptions, ct);
        completeStatus!.IsComplete.Should().BeTrue();
        completeStatus.MissingDocuments.Should().BeEmpty();

        // 5a. Even after eTMF completeness is true, activation returns 422 until 6-facet Atlas greenlight is certified.
        var blockedWithoutGreenlightResp = await atlasSponsorClient.PostAsJsonAsync(
            $"/api/v1/atlas/sites/{SiteId}/activate",
            new AtlasSiteActivationRequest(StudyId),
            PlatformJsonOptions,
            ct);
        blockedWithoutGreenlightResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 5b. Certify 6-facet Atlas greenlight for SITE-102, then Sponsor activates SITE-102 -> 200 OK.
        await SeedCertifiedGreenlightForSiteAsync(TestSecurityContext.TenantCode, StudyId, SiteId, ct);

        var activateResp = await atlasSponsorClient.PostAsJsonAsync(
            $"/api/v1/atlas/sites/{SiteId}/activate",
            new AtlasSiteActivationRequest(StudyId),
            PlatformJsonOptions,
            ct);
        activateResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 6. Verify that updating SITE_ACTIVATION completeness unblocks SubjectApplicationService enrollment
        // and RandomizationApplicationService randomization for SITE-102.
        await AssertEnrollmentAndRandomizationUnblockedForSite102Async(completeStatus, ct);
    }

    [Fact]
    public async Task PostApprovalTaxonomyRetagging_Returns409Conflict_AndKeepsSiteActivationAndEnrollmentBlocked()
    {
        var ct = TestContext.Current.CancellationToken;

        using (var warmEtmf = _etmfFactory.CreateSignedClient())
        using (var etmfScope = _etmfFactory.Services.CreateScope())
        {
            var etmfDb = etmfScope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            etmfDb.TmfExpectedDocuments.AddRange(
                new TmfExpectedDocument
                {
                    StudyId = StudyId,
                    SiteId = SiteId,
                    Milestone = "SITE_ACTIVATION",
                    Zone = 4,
                    Section = "04.02",
                    ArtifactType = "IRB/IEC Approval Notification",
                },
                new TmfExpectedDocument
                {
                    StudyId = StudyId,
                    SiteId = SiteId,
                    Milestone = "SITE_ACTIVATION",
                    Zone = 5,
                    Section = "05.02",
                    ArtifactType = "FDA Form 1572",
                });
            await etmfDb.SaveChangesAsync(ct);
        }

        var craIdentity = new GatewayIdentity(
            UserId: "cra.stager",
            Roles: ["CRA"],
            SiteIds: [SiteId],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [StudyId]);
        var sponsorIdentity = new GatewayIdentity(
            UserId: "sponsor-dm-reviewer",
            Roles: ["Data Manager"],
            SiteIds: [SiteId],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [StudyId]);
        var crcIdentity = new GatewayIdentity(
            UserId: "crc.retagger",
            Roles: ["CRC"],
            SiteIds: [SiteId],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "Reclassify approved CV marker to gated startup artifact",
            StudyIds: [StudyId]);

        using var atlasSponsorClient = _platformFactory.CreateSignedClient(sponsorIdentity);
        using var etmfCraClient = _etmfFactory.CreateSignedClient(craIdentity);
        using var etmfSponsorClient = _etmfFactory.CreateSignedClient(sponsorIdentity);
        using var etmfCrcClient = _etmfFactory.CreateSignedClient(crcIdentity);

        // Stage and approve IRB notification + benign Investigator CV at SITE-102 (leaving FDA Form 1572 missing).
        var stageIrbResp = await etmfCraClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "IRB approval notification letter for SITE-102",
                Filename: "IRB_Approval_SITE_102.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                ReasonForChange: Reason),
            ct);
        stageIrbResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var stagedIrb = await stageIrbResp.Content.ReadFromJsonAsync<CraqcStagingItem>(ct);

        (await PostQcReviewAsync(
            sponsorIdentity,
            stagedIrb!.DocumentId,
            new CraqcReviewRequest("ACCEPT", Reason),
            ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        var stageCvResp = await etmfCraClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "Investigator CV 2026 for SITE-102 Principal Investigator",
                Filename: "Investigator_CV_2026.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                ReasonForChange: Reason),
            ct);
        stageCvResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var stagedCv = await stageCvResp.Content.ReadFromJsonAsync<CraqcStagingItem>(ct);
        string benignDocId = stagedCv!.DocumentId;

        // While staged in TECHNICAL_QC, CRC lacks etmf_document:transition_clinical_qc -> 403 Forbidden.
        var crcStagedPatchResp = await etmfCrcClient.PatchAsJsonAsync(
            $"/api/v1/etmf/documents/{benignDocId}/taxonomy",
            new UpdateDocumentTaxonomyRequest(
                Zone: 5,
                Section: "05.02",
                ArtifactCode: "05.02.01",
                ArtifactType: "FDA Form 1572",
                ReasonForChange: "Reclassify staged CV marker without clinical QC permission"),
            ct);
        crcStagedPatchResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Approve the Investigator CV via independent reviewer -> Status becomes APPROVED.
        (await PostQcReviewAsync(
            sponsorIdentity,
            benignDocId,
            new CraqcReviewRequest("ACCEPT", Reason),
            ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Vector 1: CRC attempts to reclassify APPROVED Investigator CV into missing FDA Form 1572 via PATCH /taxonomy -> 409 Conflict.
        var patchTaxonomyResp = await etmfCrcClient.PatchAsJsonAsync(
            $"/api/v1/etmf/documents/{benignDocId}/taxonomy",
            new UpdateDocumentTaxonomyRequest(
                Zone: 5,
                Section: "05.02",
                ArtifactCode: "05.02.01",
                ArtifactType: "FDA Form 1572",
                ReasonForChange: "Reclassify approved CV marker to gated startup artifact"),
            ct);
        patchTaxonomyResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Even a CRA/Sponsor DM cannot retag an APPROVED document via PATCH /taxonomy -> 409 Conflict.
        var craPostApprovalPatchResp = await etmfCraClient.PatchAsJsonAsync(
            $"/api/v1/etmf/documents/{benignDocId}/taxonomy",
            new UpdateDocumentTaxonomyRequest(
                Zone: 5,
                Section: "05.02",
                ArtifactCode: "05.02.01",
                ArtifactType: "FDA Form 1572",
                ReasonForChange: "Attempt post-approval taxonomy retag as CRA"),
            ct);
        craPostApprovalPatchResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var statusAfterAttempt = await (await atlasSponsorClient.GetAsync(
                $"/api/v1/atlas/sites/{SiteId}/compliance-status?study_id={StudyId}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(PlatformJsonOptions, ct);
        statusAfterAttempt!.IsComplete.Should().BeFalse();
        statusAfterAttempt.MissingDocuments.Should().Equal("FDA Form 1572");

        var blockedActivate = await atlasSponsorClient.PostAsJsonAsync(
            $"/api/v1/atlas/sites/{SiteId}/activate",
            new AtlasSiteActivationRequest(StudyId),
            PlatformJsonOptions,
            ct);
        blockedActivate.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        await AssertEnrollmentRemainsBlockedAsync(statusAfterAttempt, ct);
    }

    [Fact]
    public async Task SingleActorQcSelfApproval_Returns403Forbidden_AndKeepsSiteActivationBlockedUntilSecondReviewerApproves()
    {
        var ct = TestContext.Current.CancellationToken;

        var selfCraIdentity = new GatewayIdentity(
            UserId: "cra.self",
            Roles: ["CRA"],
            SiteIds: [SiteId],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [StudyId]);
        var peerReviewerIdentity = new GatewayIdentity(
            UserId: "sponsor-dm-peer",
            Roles: ["Data Manager"],
            SiteIds: [SiteId],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [StudyId]);

        using var atlasSponsorClient = _platformFactory.CreateSignedClient(peerReviewerIdentity);
        using var etmfCraSelfClient = _etmfFactory.CreateSignedClient(selfCraIdentity);
        using var etmfPeerClient = _etmfFactory.CreateSignedClient(peerReviewerIdentity);

        // Stage and peer-approve IRB notification so FDA Form 1572 is the single remaining gate at SITE-102.
        var stageIrbResp = await etmfCraSelfClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "IRB approval notification letter for SITE-102",
                Filename: "IRB_Approval_SITE_102.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                ReasonForChange: Reason),
            ct);
        stageIrbResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var stagedIrb = await stageIrbResp.Content.ReadFromJsonAsync<CraqcStagingItem>(ct);

        (await PostQcReviewAsync(
            peerReviewerIdentity,
            stagedIrb!.DocumentId,
            new CraqcReviewRequest("ACCEPT", Reason),
            ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Vector 2: Single CRA ('cra.self') stages and attempts to self-approve own QC document at SITE-102.
        var stageResp = await etmfCraSelfClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "inert-canary-1572-self-approval-marker",
                Filename: "FDA_Form_1572_Signed.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                ReasonForChange: Reason),
            ct);
        stageResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var staged1572 = await stageResp.Content.ReadFromJsonAsync<CraqcStagingItem>(ct);
        string stagedDocId = staged1572!.DocumentId;

        var selfApproveResp = await PostQcReviewAsync(
            selfCraIdentity,
            stagedDocId,
            new CraqcReviewRequest("ACCEPT", "Single-actor self-approval verification marker"),
            ct);
        selfApproveResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        selfApproveResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        using (var problemJson = JsonDocument.Parse(await selfApproveResp.Content.ReadAsStringAsync(ct)))
        {
            problemJson.RootElement.GetProperty("code").GetString().Should().Be(TmfDocument.SelfApprovalErrorCode);
            problemJson.RootElement.TryGetProperty("explanation", out _).Should().BeTrue();
        }

        // Self-approval via OVERRIDE is likewise rejected with 403 Forbidden without mutating taxonomy.
        var selfOverrideResp = await PostQcReviewAsync(
            selfCraIdentity,
            stagedDocId,
            new CraqcReviewRequest("OVERRIDE", "Single-actor override self-approval attempt", OverrideArtifactCode: "01.01.01"),
            ct);
        selfOverrideResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var statusAfterSelfAttempt = await (await atlasSponsorClient.GetAsync(
                $"/api/v1/atlas/sites/{SiteId}/compliance-status?study_id={StudyId}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(PlatformJsonOptions, ct);
        statusAfterSelfAttempt!.IsComplete.Should().BeFalse();
        statusAfterSelfAttempt.MissingDocuments.Should().Equal("FDA Form 1572");

        var blockedActivate = await atlasSponsorClient.PostAsJsonAsync(
            $"/api/v1/atlas/sites/{SiteId}/activate",
            new AtlasSiteActivationRequest(StudyId),
            PlatformJsonOptions,
            ct);
        blockedActivate.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Independent second reviewer approves -> 200 OK and SITE_ACTIVATION becomes complete.
        var peerApproveResp = await PostQcReviewAsync(
            peerReviewerIdentity,
            stagedDocId,
            new CraqcReviewRequest("ACCEPT", Reason),
            ct);
        peerApproveResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var completeStatus = await (await atlasSponsorClient.GetAsync(
                $"/api/v1/atlas/sites/{SiteId}/compliance-status?study_id={StudyId}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(PlatformJsonOptions, ct);
        completeStatus!.IsComplete.Should().BeTrue();
        completeStatus.MissingDocuments.Should().BeEmpty();
    }

    [Fact]
    public async Task SponsorApprovingSiteArtifactsInEtmf_PropagatesSignedCallerTenantScope_IsolatingOtherTenants()
    {
        var ct = TestContext.Current.CancellationToken;
        const string tenantAlpha = "tenant-alpha";
        const string tenantBeta = "tenant-beta";

        var alphaCra = new GatewayIdentity(
            UserId: "cra-alpha",
            Roles: ["CRA"],
            SiteIds: [SiteId],
            TenantId: tenantAlpha,
            ChangeReason: Reason,
            StudyIds: [StudyId]);

        var alphaSponsor = new GatewayIdentity(
            UserId: "sponsor-dm-alpha",
            Roles: ["Data Manager"],
            SiteIds: [SiteId],
            TenantId: tenantAlpha,
            ChangeReason: Reason,
            StudyIds: [StudyId]);

        var betaSponsor = new GatewayIdentity(
            UserId: "sponsor-dm-beta",
            Roles: ["Data Manager"],
            SiteIds: [SiteId],
            TenantId: tenantBeta,
            ChangeReason: Reason,
            StudyIds: [StudyId]);

        using var etmfAlphaCraClient = _etmfFactory.CreateSignedClient(alphaCra);
        using var etmfAlphaClient = _etmfFactory.CreateSignedClient(alphaSponsor);
        using var atlasAlphaClient = _platformFactory.CreateSignedClient(alphaSponsor);
        using var atlasBetaClient = _platformFactory.CreateSignedClient(betaSponsor);

        var stageResp = await etmfAlphaCraClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "FDA Form 1572 signed by Principal Investigator at SITE-102",
                Filename: "FDA_Form_1572_SITE_102_Alpha.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                ReasonForChange: Reason),
            ct);
        stageResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var staged = await stageResp.Content.ReadFromJsonAsync<CraqcStagingItem>(ct);
        staged.Should().NotBeNull();

        var reviewResp = await PostQcReviewAsync(
            alphaSponsor,
            staged!.DocumentId,
            new CraqcReviewRequest("ACCEPT", Reason),
            ct);
        reviewResp.StatusCode.Should().Be(HttpStatusCode.OK);

        _observedWebhookTenants.Should().NotBeEmpty();
        _observedWebhookTenants.Should().OnlyContain(t => t == tenantAlpha);

        var alphaStatus = await (await atlasAlphaClient.GetAsync(
                $"/api/v1/atlas/sites/{SiteId}/compliance-status?study_id={StudyId}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(PlatformJsonOptions, ct);
        alphaStatus!.IsComplete.Should().BeTrue();

        var betaStatus = await (await atlasBetaClient.GetAsync(
                $"/api/v1/atlas/sites/{SiteId}/compliance-status?study_id={StudyId}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(PlatformJsonOptions, ct);
        betaStatus!.IsComplete.Should().BeFalse("signed webhook carries caller tenant scope and must not mutate another tenant's site compliance cache");
    }

    [Fact]
    public async Task ReviewingCentralNonStartupDocument_Returns200_SendsZeroWebhooks_AndLeavesSiteComplianceCacheUntouched()
    {
        var ct = TestContext.Current.CancellationToken;
        const string studyCode = "CADENCE-CENTRAL-SKIP";
        string[] studySites = ["SITE-201", "SITE-202", "SITE-203"];

        // Seed study-level SITE_ACTIVATION expectation ("Clinical Trial Protocol") and site-specific expectations.
        using (var warm = _etmfFactory.CreateSignedClient())
        using (var scope = _etmfFactory.Services.CreateScope())
        {
            var etmfDb = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            etmfDb.TmfExpectedDocuments.Add(new TmfExpectedDocument
            {
                StudyId = studyCode,
                SiteId = null,
                Milestone = "SITE_ACTIVATION",
                Zone = 1,
                Section = "01.01",
                ArtifactType = "Clinical Trial Protocol",
            });
            foreach (string site in studySites)
            {
                etmfDb.TmfExpectedDocuments.Add(new TmfExpectedDocument
                {
                    StudyId = studyCode,
                    SiteId = site,
                    Milestone = "SITE_ACTIVATION",
                    Zone = 5,
                    Section = "05.02",
                    ArtifactType = "FDA Form 1572",
                });
            }

            // Stage a central non-startup document ("Data Management Plan" / "10.01.01") in TECHNICAL_QC.
            etmfDb.TmfDocuments.Add(CreateTestDocument(
                id: "central-non-startup-doc",
                studyCode: studyCode,
                siteId: null,
                filename: "Data_Management_Plan_v1.pdf",
                content: "Central non-startup DMP document",
                status: TmfDocumentLifecycleState.TechnicalQc,
                zone: 10,
                section: "10.01",
                artifactCode: "10.01.01",
                artifactType: "Data Management Plan"));
            await etmfDb.SaveChangesAsync(ct);
        }

        var sponsorIdentity = new GatewayIdentity(
            UserId: "sponsor-dm-central",
            Roles: ["Data Manager"],
            SiteIds: studySites,
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [studyCode]);

        using var etmfClient = _etmfFactory.CreateSignedClient(sponsorIdentity);
        _observedWebhookRequests.Clear();

        var reviewResp = await PostQcReviewAsync(
            sponsorIdentity,
            "central-non-startup-doc",
            new CraqcReviewRequest("ACCEPT", Reason),
            ct);
        reviewResp.StatusCode.Should().Be(HttpStatusCode.OK);

        _observedWebhookRequests.Should().BeEmpty("reviewing a central document outside SITE_ACTIVATION expectations must send zero webhooks");

        using var atlasScope = _platformFactory.Services.CreateScope();
        var atlasDb = atlasScope.ServiceProvider.GetRequiredService<AtlasDbContext>();
        var touched = await atlasDb.SiteComplianceCaches
            .AsNoTracking()
            .Where(c => c.StudyCode == new AtlasStudyCode(studyCode))
            .ToListAsync(ct);
        touched.Should().BeEmpty();
    }

    [Fact]
    public async Task ReviewingCentralStartupDocument_AndOverride_SendsSingleBatchWebhook_AndPreservesUnchangedSiteVersionsAndAuditRows()
    {
        var ct = TestContext.Current.CancellationToken;
        const string studyCode = "CADENCE-CENTRAL-BATCH";
        string[] studySites = ["SITE-301", "SITE-302", "SITE-303"];

        // Seed Execution baseline: SITE-301 already has exact incomplete state ["Clinical Trial Protocol"] (Version=1),
        // SITE-302 has stale state ["Clinical Trial Protocol", "FDA Form 1572"] (Version=1), and SITE-303 has no row yet.
        var sponsorIdentity = new GatewayIdentity(
            UserId: "sponsor-dm-batch",
            Roles: ["Data Manager"],
            SiteIds: studySites,
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [studyCode]);

        var etmfSvcIdentity = new GatewayIdentity(
            UserId: "svc:etmf",
            Roles: [PermissionMatrix.EtmfServiceRole],
            SiteIds: studySites,
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [studyCode]);

        using var atlasEtmfClient = _platformFactory.CreateSignedClient(etmfSvcIdentity);
        using var atlasSponsorClient = _platformFactory.CreateSignedClient(sponsorIdentity);
        using var etmfSponsorClient = _etmfFactory.CreateSignedClient(sponsorIdentity);

        (await atlasEtmfClient.PostAsJsonAsync(
            "/api/v1/atlas/webhooks/etmf/batch",
            new AtlasEtmfCompletenessBatchWebhookPayload(
                new AtlasStudyCode(studyCode),
                "SITE_ACTIVATION",
                [
                    new AtlasEtmfSiteCompletenessItem(new AtlasSiteCode("SITE-301"), IsComplete: false, MissingArtifacts: ["Clinical Trial Protocol"]),
                    new AtlasEtmfSiteCompletenessItem(new AtlasSiteCode("SITE-302"), IsComplete: false, MissingArtifacts: ["Clinical Trial Protocol", "FDA Form 1572"]),
                ]),
            PlatformJsonOptions,
            ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Seed eTMF: study-level expected "Clinical Trial Protocol", site-level expected "FDA Form 1572" for SITE-301/302/303,
        // approved 1572 for SITE-301 and SITE-302 (not SITE-303), plus two central docs in TECHNICAL_QC.
        using (var scope = _etmfFactory.Services.CreateScope())
        {
            var etmfDb = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            etmfDb.TmfExpectedDocuments.Add(new TmfExpectedDocument
            {
                StudyId = studyCode,
                SiteId = null,
                Milestone = "SITE_ACTIVATION",
                Zone = 1,
                Section = "01.01",
                ArtifactType = "Clinical Trial Protocol",
            });

            foreach (string site in studySites)
            {
                etmfDb.TmfExpectedDocuments.Add(new TmfExpectedDocument
                {
                    StudyId = studyCode,
                    SiteId = site,
                    Milestone = "SITE_ACTIVATION",
                    Zone = 5,
                    Section = "05.02",
                    ArtifactType = "FDA Form 1572",
                });
            }

            foreach (string readySite in new[] { "SITE-301", "SITE-302" })
            {
                etmfDb.TmfDocuments.Add(CreateTestDocument(
                    id: $"1572-{readySite}",
                    studyCode: studyCode,
                    siteId: readySite,
                    filename: $"1572_{readySite}.pdf",
                    content: "Approved FDA Form 1572",
                    status: TmfDocumentLifecycleState.Approved,
                    zone: 5,
                    section: "05.02",
                    artifactCode: "05.02.02",
                    artifactType: "FDA Form 1572"));
            }

            // Doc 1: staged as Clinical Trial Protocol, will be OVERRIDDEN away to 10.01.01 (pre-override taxonomy matches startup!).
            etmfDb.TmfDocuments.Add(CreateTestDocument(
                id: "central-override-away-doc",
                studyCode: studyCode,
                siteId: null,
                filename: "Misclassified_Protocol.pdf",
                content: "Misclassified protocol document",
                status: TmfDocumentLifecycleState.TechnicalQc,
                zone: 1,
                section: "01.01",
                artifactCode: "01.01.01",
                artifactType: "Clinical Trial Protocol"));

            // Doc 2: staged as misclassified 10.01.01, will be OVERRIDDEN to 01.01.01 (Clinical Trial Protocol).
            etmfDb.TmfDocuments.Add(CreateTestDocument(
                id: "central-protocol-doc",
                studyCode: studyCode,
                siteId: null,
                filename: "Master_Protocol_v1.pdf",
                content: "Master clinical trial protocol",
                status: TmfDocumentLifecycleState.TechnicalQc,
                zone: 10,
                section: "10.01",
                artifactCode: "10.01.01",
                artifactType: "Data Management Plan"));

            await etmfDb.SaveChangesAsync(ct);
        }

        _observedWebhookRequests.Clear();

        // Step 1: Override Doc 1 away from Clinical Trial Protocol -> pre-override taxonomy still triggers 1 batch sync:
        // SITE-301 is UNCHANGED (still missing ["Clinical Trial Protocol"]), SITE-302 updates from 2 missing -> 1 missing, SITE-303 is created!
        var overrideAwayResp = await PostQcReviewAsync(
            sponsorIdentity,
            "central-override-away-doc",
            new CraqcReviewRequest("OVERRIDE", Reason, OverrideArtifactCode: "10.01.01"),
            ct);
        overrideAwayResp.StatusCode.Should().Be(HttpStatusCode.OK);

        _observedWebhookRequests.Should().ContainSingle()
            .Which.Should().Be((HttpMethod.Post, "/api/v1/atlas/webhooks/etmf/batch"));

        using (var atlasScope = _platformFactory.Services.CreateScope())
        {
            var atlasDb = atlasScope.ServiceProvider.GetRequiredService<AtlasDbContext>();
            var caches = await atlasDb.SiteComplianceCaches.AsNoTracking()
                .Where(c => c.StudyCode == new AtlasStudyCode(studyCode))
                .ToListAsync(ct);
            caches.Should().HaveCount(3);

            var c301 = caches.Single(c => c.SiteCode == new AtlasSiteCode("SITE-301"));
            var c302 = caches.Single(c => c.SiteCode == new AtlasSiteCode("SITE-302"));
            var c303 = caches.Single(c => c.SiteCode == new AtlasSiteCode("SITE-303"));

            c301.Version.Should().Be(1, "SITE-301 state did not change so Version must remain 1");
            c302.Version.Should().Be(2, "SITE-302 missing documents changed so Version incremented to 2");
            c303.Version.Should().Be(1, "SITE-303 was created at Version 1");

            var periods301 = await atlasDb.SiteActivationPeriods.AsNoTracking()
                .CountAsync(p => p.SiteComplianceCacheId == c301.Id, ct);
            periods301.Should().Be(1, "unchanged SITE-301 must not append duplicate SiteActivationPeriod rows");

            var audits301 = await atlasDb.AuditLogEntries.AsNoTracking()
                .CountAsync(a => a.Action == "ETMF_COMPLIANCE_UPDATE" && a.EntityId == c301.Id.ToString("D"), ct);
            audits301.Should().Be(1, "unchanged SITE-301 must not append duplicate ETMF_COMPLIANCE_UPDATE audit entries");
        }

        _observedWebhookRequests.Clear();

        // Step 2: Override Doc 2 TO 01.01.01 (Clinical Trial Protocol) -> 1 batch sync flips SITE-301 and SITE-302 to IsComplete = true!
        var approveProtocolResp = await PostQcReviewAsync(
            sponsorIdentity,
            "central-protocol-doc",
            new CraqcReviewRequest("OVERRIDE", Reason, OverrideArtifactCode: "01.01.01"),
            ct);
        approveProtocolResp.StatusCode.Should().Be(HttpStatusCode.OK);

        _observedWebhookRequests.Should().ContainSingle()
            .Which.Should().Be((HttpMethod.Post, "/api/v1/atlas/webhooks/etmf/batch"));

        var s301 = await (await atlasSponsorClient.GetAsync(
                $"/api/v1/atlas/sites/SITE-301/compliance-status?study_id={studyCode}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(PlatformJsonOptions, ct);
        s301!.IsComplete.Should().BeTrue();

        var s302 = await (await atlasSponsorClient.GetAsync(
                $"/api/v1/atlas/sites/SITE-302/compliance-status?study_id={studyCode}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(PlatformJsonOptions, ct);
        s302!.IsComplete.Should().BeTrue();

        var s303 = await (await atlasSponsorClient.GetAsync(
                $"/api/v1/atlas/sites/SITE-303/compliance-status?study_id={studyCode}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(PlatformJsonOptions, ct);
        s303!.IsComplete.Should().BeFalse();
        s303.MissingDocuments.Should().Equal("FDA Form 1572");
    }

    [Fact]
    public async Task MultiSiteCentralStartupEvaluation_UsesProjectedSqlSingleConnectionScopeAndConstantBatchScaling_Across10And150Sites()
    {
        var ct = TestContext.Current.CancellationToken;

        var smallMetrics = await RunMultiSiteRelationalScalingScenarioAsync(siteCount: 10, ct);
        var largeMetrics = await RunMultiSiteRelationalScalingScenarioAsync(siteCount: 150, ct);

        // Constant O(1) SQL queries, connection opens, Execution batch webhooks, and Kernel batch lock checks across 10 -> 150 sites.
        smallMetrics.EtmfSelectCount.Should().Be(2);
        largeMetrics.EtmfSelectCount.Should().Be(2);

        smallMetrics.EtmfConnectionOpenCount.Should().Be(1);
        largeMetrics.EtmfConnectionOpenCount.Should().Be(1);

        smallMetrics.ExecutionWebhookRequests.Should().Be(1);
        largeMetrics.ExecutionWebhookRequests.Should().Be(1);

        smallMetrics.KernelLockBatchRequests.Should().Be(1);
        largeMetrics.KernelLockBatchRequests.Should().Be(1);

        foreach (string sql in smallMetrics.ExecutedSql.Concat(largeMetrics.ExecutedSql))
        {
            sql.Should().NotContainEquivalentOf("content", "projected completeness queries must not load binary document content");
            sql.Should().NotContainEquivalentOf("metadata_json", "projected completeness queries must not load JSON metadata blobs");
            sql.Should().NotContainEquivalentOf("signature_manifestation", "projected completeness queries must not load signature blobs");
            sql.Should().NotContainEquivalentOf("redaction_manifest_json", "projected completeness queries must not load redaction blobs");
        }
    }

    private static async Task<(int EtmfSelectCount, int EtmfConnectionOpenCount, int ExecutionWebhookRequests, int KernelLockBatchRequests, IReadOnlyList<string> ExecutedSql)>
        RunMultiSiteRelationalScalingScenarioAsync(int siteCount, CancellationToken ct)
    {
        string studyCode = $"STUDY-SCALE-{siteCount}";
        var sqlRecorder = new SqlAndConnectionRecorder();

        // Keep an underlying SQLite memory database alive via a shared named in-memory URI so OpenConnectionAsync/CloseConnectionAsync
        // exercises real relational connection open/close lifecycle per evaluation.
        string connString = $"Data Source=etmf_scale_{siteCount}_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keepAliveConnection = new SqliteConnection(connString);
        await keepAliveConnection.OpenAsync(ct);

        var dbOptions = new DbContextOptionsBuilder<EtmfDbContext>()
            .UseSqlite(connString)
            .AddInterceptors(sqlRecorder)
            .Options;

        await using (var seedDb = new EtmfDbContext(dbOptions))
        {
            await seedDb.Database.EnsureCreatedAsync(ct);
            seedDb.TmfExpectedDocuments.Add(new TmfExpectedDocument
            {
                StudyId = studyCode,
                SiteId = null,
                Milestone = "SITE_ACTIVATION",
                Zone = 1,
                Section = "01.01",
                ArtifactType = "Clinical Trial Protocol",
                MetadataJson = "{\"large_expected_meta\":true}",
            });

            string largePayload = new('X', 16_384);

            seedDb.TmfDocuments.Add(CreateTestDocument(
                id: $"central-proto-{siteCount}",
                studyCode: studyCode,
                siteId: null,
                filename: "Protocol.pdf",
                content: largePayload,
                status: TmfDocumentLifecycleState.Approved,
                zone: 1,
                section: "01.01",
                artifactCode: "01.01.01",
                artifactType: "Clinical Trial Protocol",
                metadataJson: "{\"extracted\":\"protocol\"}",
                signatureManifestation: "{\"sig\":\"valid\"}",
                redactionManifestJson: "[{\"box\":1}]"));

            for (int i = 1; i <= siteCount; i++)
            {
                string site = $"SITE-{i:D4}";
                seedDb.TmfExpectedDocuments.Add(new TmfExpectedDocument
                {
                    StudyId = studyCode,
                    SiteId = site,
                    Milestone = "SITE_ACTIVATION",
                    Zone = 5,
                    Section = "05.02",
                    ArtifactType = "FDA Form 1572",
                });
                seedDb.TmfDocuments.Add(CreateTestDocument(
                    id: $"doc-{siteCount}-{i:D4}",
                    studyCode: studyCode,
                    siteId: site,
                    filename: $"1572_{site}.pdf",
                    content: largePayload,
                    status: i % 2 == 0 ? TmfDocumentLifecycleState.Approved : TmfDocumentLifecycleState.TechnicalQc,
                    zone: 5,
                    section: "05.02",
                    artifactCode: "05.02.02",
                    artifactType: "FDA Form 1572",
                    metadataJson: "{\"site_doc\":true}",
                    signatureManifestation: "{\"sig\":\"pi\"}",
                    redactionManifestJson: "[]"));
            }

            await seedDb.SaveChangesAsync(ct);
        }

        int kernelLockRequests = 0;
        var countingWriteLock = new CountingWritableClinicalLock(() => Interlocked.Increment(ref kernelLockRequests));

        using var platformFactory = CreatePlatformAtlasFactory(countingWriteLock);

        var observedTenants = new ConcurrentQueue<string?>();
        var observedWebhookRequests = new ConcurrentQueue<(HttpMethod Method, string Path)>();
        using var atlasForwarder = new RecordingForwardingHandler(
            platformFactory.Server.CreateHandler(),
            observedTenants,
            observedWebhookRequests);
        using var webhookHttpClient = new HttpClient(atlasForwarder) { BaseAddress = new Uri("http://localhost") };

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            })
            .Build();
        var atlasClock = platformFactory.Services.GetRequiredService<IClock>();
        var publisher = new HttpEtmfCompletenessWebhookPublisher(
            webhookHttpClient,
            new StaticGatewayOptions(TestSecurityContext.GatewaySecret),
            config,
            atlasClock,
            NullLogger<HttpEtmfCompletenessWebhookPublisher>.Instance);

        sqlRecorder.Reset();

        await using (var evalDb = new EtmfDbContext(dbOptions))
        {
            await publisher.PublishSiteActivationCompletenessAsync(
                evalDb,
                studyCode,
                siteId: null,
                tenantId: TestSecurityContext.TenantCode,
                reasonForChange: Reason,
                reviewContext: new EtmfDocumentReviewContext(
                    Current: new EtmfArtifactTaxonomy("Clinical Trial Protocol", "01.01.01")),
                ct: ct);
        }

        using (var verifyScope = platformFactory.Services.CreateScope())
        {
            var atlasDb = verifyScope.ServiceProvider.GetRequiredService<AtlasDbContext>();
            int persistedCount = await atlasDb.SiteComplianceCaches.AsNoTracking()
                .CountAsync(c => c.StudyCode == new AtlasStudyCode(studyCode), ct);
            persistedCount.Should().Be(siteCount);
        }

        return (
            sqlRecorder.SelectCommands.Count,
            sqlRecorder.ConnectionOpenCount,
            observedWebhookRequests.Count,
            kernelLockRequests,
            sqlRecorder.SelectCommands.ToList());
    }

    private async Task<HttpResponseMessage> PostQcReviewAsync(
        GatewayIdentity identity,
        string documentId,
        CraqcReviewRequest request,
        CancellationToken ct)
    {
        string path = $"/api/v1/etmf/intelligence/qc-review/{documentId}";
        string sigToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: path,
            semanticAction: "etmf.qc.review",
            roles: identity.Roles.ToArray());

        using var signedClient = _etmfFactory.CreateSignedClient(identity with { SigToken = sigToken });
        return await signedClient.PostAsJsonAsync(path, request, ct);
    }

    private static TmfDocument CreateTestDocument(
        string id,
        string studyCode,
        string? siteId,
        string filename,
        string content,
        string status,
        int zone,
        string section,
        string artifactCode,
        string artifactType,
        string? metadataJson = null,
        string? signatureManifestation = null,
        string? redactionManifestJson = null)
    {
        var stamp = new DateTimeOffset(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
        var doc = new TmfDocument(id)
        {
            StudyId = studyCode,
            SiteId = siteId,
            Filename = filename,
            Content = content,
            Zone = zone,
            Section = section,
            ArtifactCode = artifactCode,
            ArtifactType = artifactType,
            MetadataJson = metadataJson,
            SignatureManifestation = signatureManifestation,
            RedactionManifestJson = redactionManifestJson,
        };

        if (!string.Equals(status, TmfDocumentLifecycleState.Draft, StringComparison.OrdinalIgnoreCase))
        {
            doc.TransitionTo(TmfDocumentLifecycleState.TechnicalQc, "seed-cra", "CRA", Reason, stamp, 1);
        }

        if (string.Equals(status, TmfDocumentLifecycleState.Approved, StringComparison.OrdinalIgnoreCase))
        {
            doc.TransitionTo(TmfDocumentLifecycleState.Approved, "seed-dm", "Data Manager", Reason, stamp, 2);
        }

        return doc;
    }

    private async Task SeedCertifiedGreenlightForSiteAsync(
        string tenantCode,
        string studyCode,
        string siteCode,
        CancellationToken ct)
    {
        using var scope = _platformFactory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AtlasDbContext>();
        var startup = scope.ServiceProvider.GetRequiredService<IAtlasSiteStartupService>();
        var clock = scope.ServiceProvider.GetRequiredService<Cadence.Core.GxP.Time.IGxPClock>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(tenantCode));
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();

        db.DoaAssignmentRecords.Add(new AtlasDoaAssignmentRecord
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            StudyKey = studyId,
            SiteKey = siteId,
            AssigneeActorId = "crc-site-102",
            Capability = "folio.ecrf.enter",
            ScopeKey = siteCode,
            Status = "Active",
            SignatureReceiptId = "sig-doa-webhook-test",
            ReasonForChange = Reason,
            CreatedBy = "pi-site-102",
            CreatedAt = clock.UtcNow.UtcDateTime,
            RecordedAtUtc = clock.UtcNow,
        });
        await db.SaveChangesAsync(ct);

        var caller = new GxPCallerContext(
            "sponsor-dm-1",
            tenantId,
            new HashSet<string>(["Data Manager"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteCode], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyCode], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        var greenlightRequest = new SiteGreenlightRequest(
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
            ReasonForChange: Reason,
            StudyCode: studyCode,
            SiteCode: siteCode);
        SiteGreenlightStatus evaluated = await startup.EvaluateGreenlightAsync(caller, greenlightRequest, ct);
        SiteGreenlightStatus certified = await startup.CertifyGreenlightAsync(
            caller,
            greenlightRequest with { ExpectedReadinessRevision = evaluated.ReadinessRevision },
            verifiedSignerDisplayName: "sponsor-dm-1",
            signatureReceiptId: $"sig-gl-{Guid.NewGuid():N}",
            ct);
        certified.IsGreenlit.Should().BeTrue();
    }

    private async Task AssertEnrollmentRemainsBlockedAsync(
        AtlasComplianceStatusResponse incompleteStatus,
        CancellationToken ct)
    {
        incompleteStatus.IsComplete.Should().BeFalse();
        using var scope = _platformFactory.Services.CreateScope();
        var subjectService = scope.ServiceProvider.GetRequiredService<IBeaconSubjectService>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        var caller = new GxPCallerContext(
            "crc-site-102",
            tenantId,
            new HashSet<string>(["CRC"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([SiteId], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([StudyId], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        string subjectCode = $"SUBJ-102-BLOCKED-{Guid.NewGuid():N}"[..24];
        var created = await subjectService.CreateAsync(
            caller,
            new SubjectCreateRequest(
                subjectCode,
                StudyId,
                SiteId,
                IcfSigned: true,
                IcfSignedDate: new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero),
                ProtocolVersion: new ProtocolVersionPayload(StudyId, "v1.0", 1),
                ChangeReason: Reason),
            Reason,
            ct);
        created.IsSuccess.Should().BeTrue();

        var blockedEnroll = await subjectService.AdvanceStateAsync(
            caller,
            subjectCode,
            new SubjectStateUpdateRequest(Status: "ENROLLED", State: null),
            Reason,
            ct);
        blockedEnroll.IsFailure.Should().BeTrue();
        blockedEnroll.Error!.Code.Should().Be("BLOCKED_ENROLLMENT");
    }

    private async Task AssertEnrollmentAndRandomizationUnblockedForSite102Async(
        AtlasComplianceStatusResponse syncedStatus,
        CancellationToken ct)
    {
        syncedStatus.IsComplete.Should().BeTrue();
        using var scope = _platformFactory.Services.CreateScope();
        var subjectService = scope.ServiceProvider.GetRequiredService<IBeaconSubjectService>();
        var schemeService = scope.ServiceProvider.GetRequiredService<IAllocateSchemeGovernanceService>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));

        var crcCaller = new GxPCallerContext(
            "crc-site-102",
            tenantId,
            new HashSet<string>(["CRC"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([SiteId], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([StudyId], StringComparer.OrdinalIgnoreCase),
            false,
            null);
        var statDrafter = new GxPCallerContext(
            "stat-a",
            tenantId,
            new HashSet<string>(["biostatistician"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([StudyId], StringComparer.OrdinalIgnoreCase),
            false,
            null);
        var statApprover = new GxPCallerContext(
            "stat-b",
            tenantId,
            new HashSet<string>(["biostatistician"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([StudyId], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        string subjectCode = $"SUBJ-102-001-{Guid.NewGuid():N}"[..24];
        var created = await subjectService.CreateAsync(
            crcCaller,
            new SubjectCreateRequest(
                subjectCode,
                StudyId,
                SiteId,
                IcfSigned: true,
                IcfSignedDate: new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero),
                ProtocolVersion: new ProtocolVersionPayload(StudyId, "v1.0", 1),
                ChangeReason: Reason),
            Reason,
            ct);
        created.IsSuccess.Should().BeTrue();

        var drafted = await schemeService.DraftSchemeAsync(
            statDrafter,
            new RandomizationSchemeDraftRequest(
                StudyCode: StudyId,
                Method: "minimization",
                Arms: new Dictionary<string, int> { ["PLACEBO"] = 1, ["ACTIVE"] = 1 },
                StratificationFactors: new Dictionary<string, List<string>> { ["sex"] = ["F", "M"] },
                PreferredArmProbability: 0.8,
                RequiresKit: false,
                ReasonForChange: Reason),
            Reason,
            ct);
        drafted.IsSuccess.Should().BeTrue();

        var approved = await schemeService.ApproveSchemeAsync(statApprover, drafted.Value!.Id, Reason, ct);
        approved.IsSuccess.Should().BeTrue();

        var enrolled = await subjectService.AdvanceStateAsync(
            crcCaller,
            subjectCode,
            new SubjectStateUpdateRequest(Status: "ENROLLED", State: null),
            Reason,
            ct);
        enrolled.IsSuccess.Should().BeTrue();
        enrolled.Value!.Status.Should().Be("ENROLLED");

        var randomized = await schemeService.RandomizeAsync(
            crcCaller,
            subjectCode,
            new RandomizeSubjectRequest(
                StratificationFactors: new Dictionary<string, string> { ["sex"] = "F" },
                SiteCode: SiteId,
                ReasonForChange: Reason,
                StudyCode: StudyId),
            Reason,
            ct);
        randomized.IsSuccess.Should().BeTrue();
        randomized.Value!.Status.Should().Be("RANDOMIZED");
    }

    private sealed class RecordingForwardingHandler(
        HttpMessageHandler inner,
        ConcurrentQueue<string?> observedTenants,
        ConcurrentQueue<(HttpMethod Method, string Path)>? observedRequests = null) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            request.Headers.TryGetValues(GatewayHeaders.TenantId, out var values);
            observedTenants.Enqueue(values?.FirstOrDefault());
            observedRequests?.Enqueue((request.Method, request.RequestUri?.AbsolutePath ?? string.Empty));
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class StaticGatewayOptions(string secret) : IOptionsMonitor<GatewayAuthenticationOptions>
    {
        public GatewayAuthenticationOptions CurrentValue { get; } = new() { GatewaySecret = secret };

        public GatewayAuthenticationOptions Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<GatewayAuthenticationOptions, string?> listener) => null;
    }

    private sealed class SqlAndConnectionRecorder : DbCommandInterceptor, IDbConnectionInterceptor
    {
        public ConcurrentQueue<string> SelectCommands { get; } = new();

        public int ConnectionOpenCount;

        public void Reset()
        {
            SelectCommands.Clear();
            Interlocked.Exchange(ref ConnectionOpenCount, 0);
        }

        public void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
            Interlocked.Increment(ref ConnectionOpenCount);

        public Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref ConnectionOpenCount);
            return Task.CompletedTask;
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            RecordIfSelect(command.CommandText);
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            RecordIfSelect(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        private void RecordIfSelect(string sql)
        {
            if (sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                SelectCommands.Enqueue(sql);
            }
        }
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreatePlatformAtlasFactory(
        IGxPClinicalWriteLock? writeLock = null)
    {
        string atlasDbName = $"atlas-webhook-{Guid.NewGuid():N}";
        string beaconDbName = $"beacon-webhook-{Guid.NewGuid():N}";
        string allocateDbName = $"allocate-webhook-{Guid.NewGuid():N}";
        var factory = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings()
                .UseTestDemographicsKey()
                .UseTestRandomizationKey()
                .UseTestCgtBarcodeKey();
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
                    ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                });
            });
            builder.ConfigureTestServices(services =>
            {
                TestSupport.TestEfServiceProviders.RemoveBackgroundHostedServices(services);
                services.RemoveAll<DbContextOptions<CoreAuditDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CoreAuditDbContext>>();
                services.AddDbContext<CoreAuditDbContext>(options =>
                {
                    options.UseInMemoryDatabase($"{atlasDbName}-core-audit");
                    options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions);
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<AssureDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AssureDbContext>>();
                services.AddDbContext<AssureDbContext>(options =>
                {
                    options.UseInMemoryDatabase($"{atlasDbName}-assure");
                    options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions);
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<AtlasDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AtlasDbContext>>();
                services.AddDbContext<AtlasDbContext>(options =>
                {
                    options.UseInMemoryDatabase(atlasDbName);
                    options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions);
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<BeaconDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<BeaconDbContext>>();
                services.AddDbContext<BeaconDbContext>(options =>
                {
                    options.UseInMemoryDatabase(beaconDbName);
                    options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemory);
                });
                services.RemoveAll<DbContextOptions<AllocateDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AllocateDbContext>>();
                services.AddDbContext<AllocateDbContext>(options =>
                {
                    options.UseInMemoryDatabase(allocateDbName);
                    options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemory);
                });
                services.AddSingleton<IGxPClinicalWriteLock>(writeLock ?? new CountingWritableClinicalLock(static () => { }));
                services.AddLogging(logging =>
                {
                    logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
                    logging.AddFilter("MassTransit", LogLevel.None);
                });
            });
        });

        IGxPAuthorityStore store = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        string[] tenants = [TestSecurityContext.TenantCode, "tenant-alpha", "tenant-beta"];
        // Intentionally omit "svc:etmf" from manual grants to prove DefaultGxPAuthorityEvaluator
        // natively authorizes svc:etmf (etmf_service role) for atlas.webhooks.etmf.
        string[] actors =
        [
            "sponsor-dm-1",
            "sponsor-dm-reviewer",
            "sponsor-dm-peer",
            "sponsor-dm-alpha",
            "sponsor-dm-beta",
            "sponsor-dm-batch",
        ];
        string[] capabilities = ["atlas.webhooks.etmf", "atlas.startup.read", "atlas.startup.write"];

        foreach (string tenantCode in tenants)
        {
            var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(tenantCode));
            foreach (string actor in actors)
            {
                foreach (string capability in capabilities)
                {
                    store.Grant(tenantId, actor, capability);
                }
            }
        }

        return factory;
    }

    private sealed class CountingWritableClinicalLock(Action onCheck) : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken)
        {
            onCheck();
            return Task.FromResult(true);
        }
    }
}
