using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Kernel.Execution;
using Cadence.Products.Atlas.Compliance;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Atlas.Startup;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Atlas.UnitTests;

public sealed class AtlasSiteActivationPropagationTests
{
    [Fact]
    [GxPRequirement("PRD-SSU-003")]
    [KernelRule("K-XS-2")]
    public async Task ActivateSiteAsync_PropagatesIdempotentlyToKernel_AndVerifyActivationReadinessTracksState()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (AtlasDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<AtlasDbContext> audit, IConfiguration config) = CreateContext();
        await using AtlasDbContext _ = db;

        var propagator = new RecordingPropagator();
        var service = new SiteComplianceApplicationService(db, clock, audit, config, activationPropagator: propagator);
        GxPCallerContext caller = CreateCaller();

        // Before eTMF + greenlight: readiness is ineligible.
        SiteActivationReadinessResponse beforeAny = await service.VerifyActivationReadinessAsync(
            caller.TenantId, "STUDY-PROP-01", "SITE-201", "STUDY-PROP-01", "SITE-201", ct);
        beforeAny.IsEligible.Should().BeFalse();
        beforeAny.EtmfComplete.Should().BeFalse();
        beforeAny.GreenlightCertified.Should().BeFalse();

        // Sync eTMF only: still ineligible because 6-facet greenlight is missing.
        await SeedEtmfCompleteAsync(service, caller, "STUDY-PROP-01", "SITE-201", ct);
        SiteActivationReadinessResponse etmfOnly = await service.VerifyActivationReadinessAsync(
            caller.TenantId, "STUDY-PROP-01", "SITE-201", "STUDY-PROP-01", "SITE-201", ct);
        etmfOnly.IsEligible.Should().BeFalse();
        etmfOnly.EtmfComplete.Should().BeTrue();
        etmfOnly.GreenlightCertified.Should().BeFalse();

        // Certify 6-facet greenlight: now eligible.
        await SeedCertifiedGreenlightAsync(db, clock, audit, config, caller, "STUDY-PROP-01", "SITE-201", ct);
        SiteActivationReadinessResponse ready = await service.VerifyActivationReadinessAsync(
            caller.TenantId, "STUDY-PROP-01", "SITE-201", "STUDY-PROP-01", "SITE-201", ct);
        ready.IsEligible.Should().BeTrue();
        ready.EtmfComplete.Should().BeTrue();
        ready.GreenlightCertified.Should().BeTrue();
        ready.UnfulfilledFacets.Should().BeEmpty();

        // Activate site: propagator is invoked AFTER Atlas commit with epoch-scoped idempotency key.
        DateTimeOffset initialActivationAt = clock.UtcNow;
        Result<bool> activated = await service.ActivateSiteAsync(
            caller, "SITE-201", new SiteActivationRequest("STUDY-PROP-01"), "Initial activation", ct);
        activated.IsSuccess.Should().BeTrue();
        propagator.Requests.Should().ContainSingle();
        propagator.Requests[0].TenantId.Value.Should().Be(caller.TenantId.Value);
        propagator.Requests[0].StudyKey.Should().Be("STUDY-PROP-01");
        propagator.Requests[0].SiteKey.Should().Be("SITE-201");
        propagator.Requests[0].IdempotencyKey.Should().Be(
            $"atlas-site-activate:{caller.TenantId.Value:D}:STUDY-PROP-01:SITE-201:{initialActivationAt.UtcTicks}");

        // Retry activation later: idempotent and reuses the exact same epoch-scoped idempotency key.
        clock.Advance(TimeSpan.FromMinutes(10));
        Result<bool> retry = await service.ActivateSiteAsync(
            caller, "SITE-201", new SiteActivationRequest("STUDY-PROP-01"), "Retry activation", ct);
        retry.IsSuccess.Should().BeTrue();
        propagator.Requests.Should().HaveCount(2);
        propagator.Requests[1].IdempotencyKey.Should().Be(propagator.Requests[0].IdempotencyKey);
    }

    [Fact]
    [GxPRequirement("PRD-SSU-003")]
    [KernelRule("K-TRUTH-1")]
    public async Task ActivateSiteAsync_WhenKernelPropagatorRejects_ReturnsErrorAndConvergesOnRetry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (AtlasDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<AtlasDbContext> audit, IConfiguration config) = CreateContext();
        await using AtlasDbContext _ = db;

        var propagator = new RecordingPropagator
        {
            NextResult = new SiteActivationPropagationResult(
                Succeeded: false,
                AlreadyActive: false,
                ErrorCode: "K.Effectivity.NoEffectiveVersion",
                ErrorMessage: "Protocol version is not yet effective at this site.",
                StatusCode: 409),
        };
        var service = new SiteComplianceApplicationService(db, clock, audit, config, activationPropagator: propagator);
        GxPCallerContext caller = CreateCaller();

        await SeedEtmfCompleteAsync(service, caller, "STUDY-PROP-02", "SITE-202", ct);
        await SeedCertifiedGreenlightAsync(db, clock, audit, config, caller, "STUDY-PROP-02", "SITE-202", ct);

        Result<bool> firstAttempt = await service.ActivateSiteAsync(
            caller, "SITE-202", new SiteActivationRequest("STUDY-PROP-02"), "Attempt activation without protocol effectivity", ct);

        firstAttempt.IsFailure.Should().BeTrue();
        firstAttempt.Error!.Code.Should().Be("K.Effectivity.NoEffectiveVersion");
        propagator.Requests.Should().ContainSingle();

        // Once Kernel effectivity is ready, retrying ActivateSiteAsync re-drives propagation with the exact same key and succeeds.
        clock.Advance(TimeSpan.FromMinutes(5));
        propagator.NextResult = SiteActivationPropagationResult.Success();
        Result<bool> retryAttempt = await service.ActivateSiteAsync(
            caller, "SITE-202", new SiteActivationRequest("STUDY-PROP-02"), "Retry activation after protocol effectivity", ct);

        retryAttempt.IsSuccess.Should().BeTrue();
        propagator.Requests.Should().HaveCount(2);
        propagator.Requests[1].IdempotencyKey.Should().Be(propagator.Requests[0].IdempotencyKey);
    }

    [Fact]
    [GxPRequirement("PRD-SSU-003")]
    [KernelRule("K-TRUTH-1")]
    public async Task ActivateSiteAsync_WhenAtlasAuditAppendFails_DoesNotPropagateToKernel()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (AtlasDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<AtlasDbContext> innerAudit, IConfiguration config) = CreateContext();
        await using AtlasDbContext _ = db;

        var faultInjectingAudit = new FaultInjectingAuditService(innerAudit, failOnAction: "SITE_ACTIVATION");
        var propagator = new RecordingPropagator();
        var service = new SiteComplianceApplicationService(db, clock, faultInjectingAudit, config, activationPropagator: propagator);
        GxPCallerContext caller = CreateCaller();

        await SeedEtmfCompleteAsync(service, caller, "STUDY-PROP-03", "SITE-203", ct);
        await SeedCertifiedGreenlightAsync(db, clock, innerAudit, config, caller, "STUDY-PROP-03", "SITE-203", ct);

        Func<Task> act = () => service.ActivateSiteAsync(
            caller, "SITE-203", new SiteActivationRequest("STUDY-PROP-03"), "Activation with injected audit failure", ct);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Injected SITE_ACTIVATION audit failure*");

        // Neither Kernel nor Atlas may be activated without the Atlas SITE_ACTIVATION Merkle audit entry.
        propagator.Requests.Should().BeEmpty("Kernel propagation must not run when Atlas activation/audit fails");
        db.ChangeTracker.Clear();
        ComplianceStatusResponse status = await service.GetComplianceStatusAsync(
            caller.TenantId, "SITE-203", "STUDY-PROP-03", "SITE_ACTIVATION", ct);
        status.IsActivated.Should().BeFalse();
    }

    private static (AtlasDbContext Db, FakeGxPClock Clock, IGxPMerkleAuditService<AtlasDbContext> Audit, IConfiguration Config) CreateContext()
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var sp = new ServiceCollection().AddCadenceCoreGxP().BuildServiceProvider();
        IGxPMerkleAuditService<AtlasDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AtlasDbContext>>();

        DbContextOptions<AtlasDbContext> options = new DbContextOptionsBuilder<AtlasDbContext>()
            .UseInMemoryDatabase($"AtlasProp_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => "dm-01", new FakeClock(clock.UtcNow)))
            .Options;
        var db = new AtlasDbContext(options);

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            })
            .Build();
        return (db, clock, audit, config);
    }

    private static GxPCallerContext CreateCaller() =>
        new(
            "dm-01",
            ClinicalTenantId.New(),
            new HashSet<string>(["sponsor_dm"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

    private static async Task SeedEtmfCompleteAsync(
        SiteComplianceApplicationService service,
        GxPCallerContext caller,
        string studyCode,
        string siteCode,
        CancellationToken ct)
    {
        Result<bool> synced = await service.ApplyEtmfWebhookAsync(
            caller,
            new EtmfCompletenessWebhookPayload(studyCode, siteCode, "SITE_ACTIVATION", true, []),
            "eTMF complete",
            ct);
        synced.IsSuccess.Should().BeTrue();
    }

    private static async Task SeedCertifiedGreenlightAsync(
        AtlasDbContext db,
        FakeGxPClock clock,
        IGxPMerkleAuditService<AtlasDbContext> audit,
        IConfiguration config,
        GxPCallerContext caller,
        string studyCode,
        string siteCode,
        CancellationToken ct)
    {
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        db.DoaAssignmentRecords.Add(new AtlasDoaAssignmentRecord
        {
            Id = Guid.NewGuid(),
            TenantId = caller.TenantId,
            StudyKey = studyId,
            SiteKey = siteId,
            AssigneeActorId = "crc-01",
            Capability = "folio.ecrf.enter",
            ScopeKey = siteCode,
            Status = "Active",
            SignatureReceiptId = "sig-doa-001",
            ReasonForChange = "Delegate eCRF entry",
            CreatedBy = "pi-01",
            CreatedAt = clock.UtcNow.UtcDateTime,
            RecordedAtUtc = clock.UtcNow,
        });
        await db.SaveChangesAsync(ct);

        var startup = new AtlasSiteStartupService(db, clock, audit, config);
        var greenlightRequest = new SiteGreenlightRequest(
            caller.TenantId,
            studyId,
            siteId,
            "US",
            RegulatoryApproved: true,
            ContractExecuted: true,
            EssentialDocumentsFiled: true,
            StaffDelegated: true,
            TrainingComplete: true,
            SupplyReady: true,
            ReasonForChange: "Part 11 greenlight certification",
            StudyCode: studyCode,
            SiteCode: siteCode);
        SiteGreenlightStatus evaluated = await startup.EvaluateGreenlightAsync(caller, greenlightRequest, ct);
        SiteGreenlightStatus certified = await startup.CertifyGreenlightAsync(
            caller,
            greenlightRequest with { ExpectedReadinessRevision = evaluated.ReadinessRevision },
            verifiedSignerDisplayName: "dm-01",
            signatureReceiptId: "sig-greenlight-001",
            ct);
        certified.IsGreenlit.Should().BeTrue();
    }

    private sealed class RecordingPropagator : ISiteActivationPropagator
    {
        public List<SiteActivationPropagationRequest> Requests { get; } = [];

        public SiteActivationPropagationResult NextResult { get; set; } =
            new(Succeeded: true);

        public Task<SiteActivationPropagationResult> PropagateActivationAsync(
            SiteActivationPropagationRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(NextResult);
        }
    }

    private sealed class FaultInjectingAuditService(
        IGxPMerkleAuditService<AtlasDbContext> inner,
        string failOnAction) : IGxPMerkleAuditService<AtlasDbContext>
    {
        public Task<GxPAuditChainEntry> AppendAsync(
            GxPAuditEntryInput input,
            CancellationToken cancellationToken = default) =>
            inner.AppendAsync(input, cancellationToken);

        public Task<GxPAuditChainEntry> StageAppendAsync(
            AtlasDbContext db,
            GxPAuditEntryInput input,
            CancellationToken cancellationToken = default)
        {
            if (string.Equals(input.Action, failOnAction, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Injected {failOnAction} audit failure.");
            }

            return inner.StageAppendAsync(db, input, cancellationToken);
        }

        public Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(
            ClinicalTenantId tenantId,
            string? entityName = null,
            CancellationToken cancellationToken = default) =>
            inner.GetChainAsync(tenantId, entityName, cancellationToken);

        public Task<GxPAuditVerificationResult> VerifyChainAsync(
            ClinicalTenantId tenantId,
            string? entityName = null,
            CancellationToken cancellationToken = default) =>
            inner.VerifyChainAsync(tenantId, entityName, cancellationToken);
    }
}
