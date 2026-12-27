using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Domain;
using Cadence.Apps.Etmf.Endpoints;
using Cadence.Apps.Etmf.Infrastructure.Persistence;
using Cadence.Apps.Etmf.Services;
using Cadence.Apps.Etmf.Workers;
using Cadence.Core.Domain;
using Cadence.Core.Domain.Tmf;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Xunit;

using AtlasComplianceStatusResponse = Cadence.Products.Atlas.Contracts.ComplianceStatusResponse;

namespace Cadence.UnitTests.Etmf;

/// <summary>
/// Verifies canonical DIA TMF v3.3.1 taxonomy validation, deterministic completeness evaluation,
/// Core <see cref="DefaultGxPAuthorityEvaluator"/> service-identity authorization for <c>svc:etmf</c>,
/// 21 CFR Part 11 e-signature enforcement and replay protection on eTMF sign-off &amp; QC review,
/// and durable transactional outbox retry/recovery and 4xx dead-lettering.
/// </summary>
public sealed class EtmfTaxonomyCompletenessSignOffAndOutboxTests : IDisposable
{
    private const string StudyId = "CADENCE-TAX-01";
    private const string SiteId = "SITE-TAX-01";
    private const string Reason = "21 CFR Part 11 clinical eTMF taxonomy, sign-off, and outbox verification";

    private static readonly JsonSerializerOptions SnakeCaseJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    // Runs with the real clock plus an offset, so signed headers stay fresh while a test skips a retry delay.
    private readonly OffsetClock _clock = new();
    private readonly ToggleableAtlasHandler _atlasHandler;
    private readonly WebApplicationFactory<Cadence.Platform.Host.Program> _platformFactory;
    private readonly WebApplicationFactory<Cadence.Apps.Etmf.Program> _etmfFactory;

    public EtmfTaxonomyCompletenessSignOffAndOutboxTests()
    {
        _platformFactory = CreatePlatformAtlasFactory();
        _atlasHandler = new ToggleableAtlasHandler(_platformFactory.Server.CreateHandler());
        string etmfDbName = $"etmf-tax-outbox-{Guid.NewGuid():N}";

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
                }).ConfigurePrimaryHttpMessageHandler(() => _atlasHandler);

                services.AddSingleton<EtmfCompletenessOutboxDispatcher>();
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(_clock);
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
    public void DiaTmfTaxonomy_ValidatesCanonicalCodes_AndRejectsInvalidOrMismatchedCodes()
    {
        Result<DiaTmfArtifactDefinition> valid = DiaTmfTaxonomy.ValidateArtifactCode("05.02.01");
        valid.IsSuccess.Should().BeTrue();
        valid.Value!.Zone.Should().Be(5);
        valid.Value.Section.Should().Be("05.02");
        valid.Value.ArtifactName.Should().Be("FDA Form 1572");

        Result<DiaTmfArtifactDefinition> invalid = DiaTmfTaxonomy.ValidateArtifactCode("99.99.99");
        invalid.IsFailure.Should().BeTrue();
        invalid.Error!.Code.Should().Be(DiaTmfTaxonomy.InvalidTaxonomyErrorCode);

        Result<DiaTmfArtifactDefinition> malformed = DiaTmfTaxonomy.ValidateArtifactCode("not-a-code");
        malformed.IsFailure.Should().BeTrue();
        malformed.Error!.Code.Should().Be(DiaTmfTaxonomy.InvalidTaxonomyErrorCode);

        Result<DiaTmfArtifactDefinition> mismatch = DiaTmfTaxonomy.ValidateClassification(1, "01.01", "05.02.01");
        mismatch.IsFailure.Should().BeTrue();
        mismatch.Error!.Code.Should().Be(DiaTmfTaxonomy.InvalidTaxonomyErrorCode);
    }

    [Fact]
    public void TmfCompletenessEvaluator_ExcludesDraftAndPostCutoffDocuments_AndDistinguishesSignedFromPresent()
    {
        var cutoff = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        IReadOnlyList<TmfExpectedArtifactSpec> expected =
        [
            new("FDA Form 1572", "05.02.01", SiteId),
            new("IRB/IEC Approval Notification", "04.02.01", SiteId),
            new("Investigator CV", "05.02.03", SiteId),
        ];

        IReadOnlyList<TmfFiledArtifactSnapshot> docs =
        [
            new("doc-1", SiteId, "APPROVED", "FDA Form 1572", "05.02.01", "1572.pdf", 2, true, cutoff.AddHours(-2)),
            new("doc-2", SiteId, "DRAFT", "IRB/IEC Approval Notification", "04.02.01", "irb_draft.pdf", 1, false, cutoff.AddHours(-1)),
            new("doc-3", SiteId, "APPROVED", "Investigator CV", "05.02.03", "cv_future.pdf", 1, true, cutoff.AddHours(3)),
        ];

        TmfCompletenessEvaluation result = TmfCompletenessEvaluator.Evaluate(expected, docs, cutoff);
        result.IsComplete.Should().BeFalse();
        result.ExpectedCount.Should().Be(3);
        result.PresentCount.Should().Be(1);
        result.PresentArtifacts.Should().Equal("FDA Form 1572");
        result.MissingArtifacts.Should().Equal("IRB/IEC Approval Notification", "Investigator CV");
        result.PerArtifactDetail.Single(d => d.ArtifactCode == "05.02.01").Status.Should().Be("SIGNED");
        result.PerArtifactDetail.Single(d => d.ArtifactCode == "04.02.01").Status.Should().Be("PENDING");
        result.PerArtifactDetail.Single(d => d.ArtifactCode == "05.02.03").Status.Should().Be("ABSENT");
    }

    [Fact]
    public async Task DefaultGxPAuthorityEvaluator_AuthorizesEtmfServiceWithoutManualGrant_AndFailsClosedWhenRevokedOrWrongCapability()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ServiceProvider sp = new ServiceCollection().AddCadenceCoreGxP().BuildServiceProvider();
        IGxPAuthorityStore store = sp.GetRequiredService<IGxPAuthorityStore>();
        IGxPAuthorityEvaluator evaluator = sp.GetRequiredService<IGxPAuthorityEvaluator>();
        var tenantId = new ClinicalTenantId(Guid.NewGuid());

        var svcCaller = new GxPCallerContext(
            "svc:etmf",
            tenantId,
            new HashSet<string>(["etmf_service"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        // Authorized without any manual grant for atlas.webhooks.etmf.
        (await evaluator.IsAuthorizedAsync(svcCaller, "atlas.webhooks.etmf", null, ct)).Should().BeTrue();

        // Denied for human-only capability without explicit grant.
        (await evaluator.IsAuthorizedAsync(svcCaller, "atlas.startup.write", null, ct)).Should().BeFalse();

        // Denied when caller is a participant even with service role.
        var participantSpoof = svcCaller with { IsParticipant = true };
        (await evaluator.IsAuthorizedAsync(participantSpoof, "atlas.webhooks.etmf", null, ct)).Should().BeFalse();

        // Explicit revocation overrides built-in service allowance (fail-closed).
        store.Revoke(tenantId, "svc:etmf", "atlas.webhooks.etmf");
        (await evaluator.IsAuthorizedAsync(svcCaller, "atlas.webhooks.etmf", null, ct)).Should().BeFalse();
    }

    [Fact]
    public async Task EtmfCompletenessAndSignOffEndpoints_EnforcePart11ReplayProtection_StampRevisions_AndReportCompleteness()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        var craIdentity = new GatewayIdentity(
            UserId: "cra-signoff-stager",
            Roles: ["CRA"],
            SiteIds: [SiteId],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [StudyId]);

        var sponsorIdentity = new GatewayIdentity(
            UserId: "sponsor-dm-signer",
            Roles: ["Data Manager"],
            SiteIds: [SiteId],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [StudyId]);

        using HttpClient craClient = _etmfFactory.CreateSignedClient(craIdentity);
        using HttpClient sponsorUnsignedClient = _etmfFactory.CreateSignedClient(sponsorIdentity);

        // Seed expected SITE_ACTIVATION artifact for this study/site.
        using (IServiceScope seedScope = _etmfFactory.Services.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            db.TmfExpectedDocuments.Add(new TmfExpectedDocument
            {
                StudyId = StudyId,
                SiteId = SiteId,
                Milestone = "SITE_ACTIVATION",
                Zone = 5,
                Section = "05.02",
                ArtifactType = "FDA Form 1572",
            });
            await db.SaveChangesAsync(ct);
        }

        // Stage a site startup document (FDA Form 1572).
        HttpResponseMessage stageResp = await craClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "FDA Form 1572 signed by Principal Investigator at SITE-TAX-01",
                Filename: "FDA_Form_1572_SITE_TAX_01.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                ReasonForChange: Reason),
            ct);
        stageResp.StatusCode.Should().Be(HttpStatusCode.Created);
        CraqcStagingItem? staged = await stageResp.Content.ReadFromJsonAsync<CraqcStagingItem>(ct);
        staged.Should().NotBeNull();

        // Completeness before sign-off reports 0 present, 1 missing.
        HttpResponseMessage beforeResp = await sponsorUnsignedClient.GetAsync(
            $"/api/v1/etmf/completeness?study_id={StudyId}&site_id={SiteId}&milestone=SITE_ACTIVATION",
            ct);
        beforeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        EtmfCompletenessResponse? beforeReport = await beforeResp.Content.ReadFromJsonAsync<EtmfCompletenessResponse>(SnakeCaseJsonOptions, ct);
        beforeReport.Should().NotBeNull();
        beforeReport!.IsComplete.Should().BeFalse();
        beforeReport.MissingArtifacts.Should().Contain("FDA Form 1572");

        string signOffPath = $"/api/v1/etmf/documents/{staged!.DocumentId}/sign-off";

        // Missing X-Sig-Token -> 401 Unauthorized.
        HttpResponseMessage unsignedResp = await sponsorUnsignedClient.PostAsJsonAsync(
            signOffPath,
            new SignDocumentRequest("SPONSOR_APPROVAL"),
            ct);
        unsignedResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Separation of duties: stager signing off own document -> 403 Forbidden.
        string selfSigToken = TestSecurityContext.CreateSigToken(
            userId: craIdentity.UserId,
            action: signOffPath,
            semanticAction: "etmf.document.sign_off",
            roles: ["CRA"]);
        using (HttpClient craSignedClient = _etmfFactory.CreateSignedClient(craIdentity with { SigToken = selfSigToken }))
        {
            HttpResponseMessage selfSignResp = await craSignedClient.PostAsJsonAsync(
                signOffPath,
                new SignDocumentRequest("SPONSOR_APPROVAL"),
                ct);
            selfSignResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // Independent reviewer signs off with single-use X-Sig-Token -> 200 OK.
        string signerSigToken = TestSecurityContext.CreateSigToken(
            userId: sponsorIdentity.UserId,
            action: signOffPath,
            semanticAction: "etmf.document.sign_off",
            roles: ["Data Manager"]);
        using (HttpClient sponsorSignedClient = _etmfFactory.CreateSignedClient(sponsorIdentity with { SigToken = signerSigToken }))
        {
            HttpResponseMessage signResp = await sponsorSignedClient.PostAsJsonAsync(
                signOffPath,
                new SignDocumentRequest("SPONSOR_APPROVAL"),
                ct);
            signResp.StatusCode.Should().Be(HttpStatusCode.OK);

            // Replaying the exact same X-Sig-Token -> 401 Unauthorized (REAUTHENTICATION_REQUIRED).
            HttpResponseMessage replayResp = await sponsorSignedClient.PostAsJsonAsync(
                signOffPath,
                new SignDocumentRequest("SPONSOR_APPROVAL"),
                ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await replayResp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // Verify signature fields stamped on both TmfDocument and TmfDocumentRevision.
        using (IServiceScope scope = _etmfFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            TmfDocument? doc = await db.TmfDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == staged.DocumentId, ct);
            doc.Should().NotBeNull();
            doc!.Status.Should().Be(TmfDocumentLifecycleState.Approved);
            doc.Signer.Should().Be(sponsorIdentity.UserId);
            doc.SigningTimestamp.Should().NotBeNull();
            doc.SignatureManifestation.Should().Contain("SPONSOR_APPROVAL");

            TmfDocumentRevision? latestRev = await db.TmfDocumentRevisions.AsNoTracking()
                .Where(r => r.DocumentId == staged.DocumentId)
                .OrderByDescending(r => r.RevisionNumber)
                .FirstOrDefaultAsync(ct);
            latestRev.Should().NotBeNull();
            latestRev!.Signer.Should().Be(sponsorIdentity.UserId);
            latestRev.SigningTimestamp.Should().NotBeNull();
            latestRev.SignatureManifestation.Should().Contain("SPONSOR_APPROVAL");
        }

        // Completeness after sign-off reports 100% complete with SIGNED status.
        HttpResponseMessage afterResp = await sponsorUnsignedClient.GetAsync(
            $"/api/v1/etmf/completeness?study_id={StudyId}&site_id={SiteId}&milestone=SITE_ACTIVATION",
            ct);
        afterResp.StatusCode.Should().Be(HttpStatusCode.OK);
        EtmfCompletenessResponse? afterReport = await afterResp.Content.ReadFromJsonAsync<EtmfCompletenessResponse>(SnakeCaseJsonOptions, ct);
        afterReport.Should().NotBeNull();
        afterReport!.IsComplete.Should().BeTrue();
        afterReport.CompletenessPercentage.Should().Be(100.0);
        afterReport.PerArtifactDetail.Single(d => d.ArtifactType == "FDA Form 1572").Status.Should().Be("SIGNED");
    }

    [Fact]
    public async Task OutboxResilience_SurvivesTransient503AndConvergesOnReplay_AndDeadLettersTerminal4xx()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string studyCode = "CADENCE-OUTBOX-01";
        const string siteCode = "SITE-OUTBOX-01";

        var craIdentity = new GatewayIdentity(
            UserId: "cra-outbox",
            Roles: ["CRA"],
            SiteIds: [siteCode],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [studyCode]);

        var sponsorIdentity = new GatewayIdentity(
            UserId: "sponsor-dm-outbox",
            Roles: ["Data Manager"],
            SiteIds: [siteCode],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [studyCode]);

        using HttpClient craClient = _etmfFactory.CreateSignedClient(craIdentity);
        using HttpClient atlasClient = _platformFactory.CreateSignedClient(sponsorIdentity);

        // Stage FDA Form 1572 while Atlas is online.
        HttpResponseMessage stageResp = await craClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "FDA Form 1572 signed by PI for outbox recovery test",
                Filename: "FDA_Form_1572_OUTBOX.pdf",
                StudyId: studyCode,
                SiteId: siteCode,
                ReasonForChange: Reason),
            ct);
        stageResp.StatusCode.Should().Be(HttpStatusCode.Created);
        CraqcStagingItem? staged = await stageResp.Content.ReadFromJsonAsync<CraqcStagingItem>(ct);
        staged.Should().NotBeNull();

        // Simulate Atlas outage (503 Service Unavailable) during QC approval.
        _atlasHandler.ForcedStatusCode = HttpStatusCode.ServiceUnavailable;

        string qcPath = $"/api/v1/etmf/intelligence/qc-review/{staged!.DocumentId}";
        string sigToken = TestSecurityContext.CreateSigToken(
            userId: sponsorIdentity.UserId,
            action: qcPath,
            semanticAction: "etmf.qc.review",
            roles: ["Data Manager"]);
        using (HttpClient signedClient = _etmfFactory.CreateSignedClient(sponsorIdentity with { SigToken = sigToken }))
        {
            HttpResponseMessage qcResp = await signedClient.PostAsJsonAsync(
                qcPath,
                new CraqcReviewRequest("ACCEPT", Reason),
                ct);
            qcResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Verify outbox entry is durably pending with Attempts >= 1 and Atlas has NOT yet flipped to complete.
        using (IServiceScope scope = _etmfFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            List<TransactionalOutboxMessage> pending = await db.TransactionalOutbox
                .AsNoTracking()
                .Where(m => m.EventType == HttpEtmfCompletenessWebhookPublisher.OutboxEventType && m.DispatchedAt == null)
                .ToListAsync(ct);
            pending.Should().NotBeEmpty();
            pending.Should().Contain(m => m.Attempts >= 1 && m.LastError != null && m.LastError.Contains("503"));
        }

        AtlasComplianceStatusResponse? beforeRecovery = await (await atlasClient.GetAsync(
                $"/api/v1/atlas/sites/{siteCode}/compliance-status?study_id={studyCode}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(SnakeCaseJsonOptions, ct);
        beforeRecovery!.IsComplete.Should().BeFalse();

        // Restore Atlas (200 OK) and run the outbox dispatcher once -> SiteComplianceCache converges!
        _atlasHandler.ForcedStatusCode = null;
        _clock.Offset = TimeSpan.FromSeconds(5);
        using (IServiceScope scope = _etmfFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            var publisher = scope.ServiceProvider.GetRequiredService<IEtmfCompletenessWebhookPublisher>();
            int dispatched = await publisher.DispatchPendingOutboxMessagesAsync(db, ct);
            dispatched.Should().BeGreaterThanOrEqualTo(1);
        }

        AtlasComplianceStatusResponse? afterRecovery = await (await atlasClient.GetAsync(
                $"/api/v1/atlas/sites/{siteCode}/compliance-status?study_id={studyCode}", ct))
            .Content.ReadFromJsonAsync<AtlasComplianceStatusResponse>(SnakeCaseJsonOptions, ct);
        afterRecovery!.IsComplete.Should().BeTrue();

        using (IServiceScope scope = _etmfFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            int remaining = await db.TransactionalOutbox
                .AsNoTracking()
                .CountAsync(m => m.EventType == HttpEtmfCompletenessWebhookPublisher.OutboxEventType && m.DispatchedAt == null, ct);
            remaining.Should().Be(0);
        }

        // Verify terminal 4xx dead-letters cleanly without retrying endlessly.
        _atlasHandler.ForcedStatusCode = HttpStatusCode.BadRequest;
        using (IServiceScope scope = _etmfFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            var publisher = scope.ServiceProvider.GetRequiredService<IEtmfCompletenessWebhookPublisher>();
            publisher.EnqueueSiteActivationCompleteness(
                db,
                studyCode,
                siteCode,
                TestSecurityContext.TenantCode,
                Reason);
            await db.SaveChangesAsync(ct);

            await publisher.DispatchPendingOutboxMessagesAsync(db, ct);
        }

        using (IServiceScope scope = _etmfFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            TransactionalOutboxMessage? deadLettered = await db.TransactionalOutbox
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    m => m.EventType == HttpEtmfCompletenessWebhookPublisher.OutboxEventType
                         && m.LastError != null
                         && m.LastError.StartsWith("DEAD_LETTER:"),
                    ct);
            deadLettered.Should().NotBeNull();
            deadLettered!.DispatchedAt.Should().BeNull();
        }
    }

    private sealed class OffsetClock : IClock
    {
        public TimeSpan Offset { get; set; }

        public DateTimeOffset UtcNow => SystemClock.Instance.UtcNow + Offset;
    }

    private sealed class ToggleableAtlasHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public HttpStatusCode? ForcedStatusCode { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (ForcedStatusCode.HasValue)
            {
                return Task.FromResult(new HttpResponseMessage(ForcedStatusCode.Value)
                {
                    Content = new StringContent($"Simulated {(int)ForcedStatusCode.Value}"),
                });
            }

            return base.SendAsync(request, cancellationToken);
        }
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreatePlatformAtlasFactory()
    {
        string atlasDbName = $"atlas-outbox-test-{Guid.NewGuid():N}";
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
                services.AddSingleton<IGxPClinicalWriteLock, AlwaysWritableLock>();
                services.AddLogging(logging =>
                {
                    logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
                    logging.AddFilter("MassTransit", LogLevel.None);
                });
            });
        });

        IGxPAuthorityStore store = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        foreach (string actor in new[] { "sponsor-dm-outbox", "sponsor-dm-signer" })
        {
            store.Grant(tenantId, actor, "atlas.startup.read");
            store.Grant(tenantId, actor, "atlas.startup.write");
        }

        return factory;
    }

    private sealed class AlwaysWritableLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
