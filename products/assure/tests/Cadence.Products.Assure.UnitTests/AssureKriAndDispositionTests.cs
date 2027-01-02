using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Disposition;
using Cadence.Products.Assure.Kri;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Assure.UnitTests;

/// <summary>
/// Unit tests for Cadence Assure KRI scoring, signal evaluation, and release disposition governance.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AssureKriAndDispositionTests
{
    private sealed class AlwaysWritableLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class Harness : IDisposable
    {
        public SqliteConnection Connection { get; }
        public AssureDbContext DbContext { get; }
        public FakeGxPClock Clock { get; }
        public AssureKriMonitoringService KriService { get; }
        public AssureReleaseDispositionService DispositionService { get; }
        public AssureCtqCapaService CtqCapaService { get; }

        public Harness()
        {
            Connection = new SqliteConnection("DataSource=:memory:");
            Connection.Open();

            DbContextOptions<AssureDbContext> options = new DbContextOptionsBuilder<AssureDbContext>()
                .UseSqlite(Connection)
                .Options;
            DbContext = new AssureDbContext(options);
            DbContext.Database.EnsureCreated();

            Clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
            var services = new ServiceCollection();
            services.AddSingleton<IGxPClock>(Clock);
            services.AddCadenceCoreGxP();
            ServiceProvider sp = services.BuildServiceProvider();

            IGxPMerkleAuditService<AssureDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AssureDbContext>>();
            IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();
            var writeLock = new AlwaysWritableLock();

            KriService = new AssureKriMonitoringService(DbContext, Clock, audit, writeLock);
            DispositionService = new AssureReleaseDispositionService(DbContext, Clock, audit, signatures, writeLock);
            CtqCapaService = new AssureCtqCapaService(DbContext, Clock, audit, writeLock);
        }

        public void Dispose()
        {
            DbContext.Dispose();
            Connection.Dispose();
        }
    }

    private static GxPCallerContext QaCaller(ClinicalTenantId tenantKey) =>
        new(
            "qa-kri-lead",
            tenantKey,
            new HashSet<string>(["qa_lead"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public void KriScoringEngine_EvaluatesAccrualGating_SeverityAndCohortEvidence()
    {
        var policy = new AssureKriPolicy
        {
            Id = Guid.CreateVersion7(),
            TenantId = ClinicalTenantId.New(),
            StudyKey = ClinicalStudyId.New(),
            PolicyCode = "KRI-AE-01",
            Title = "AE Rate",
            MeasureType = "EventCount",
            DenominatorUnit = "PatientMonths",
            GroupingLevel = "Site",
            ComparisonMethod = "CountIdentity",
            WarningThreshold = 4m,
            SevereThreshold = 7m,
            MinimumAccrualSupport = 10m,
            Weight = 2.0m,
            AuditBlockHash = "hash",
            CreatedAtUtc = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero),
            CreatedAt = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc),
            CreatedBy = "qa-kri-lead",
            ReasonForChange = "Test policy",
            VersionIndex = 1,
        };

        var observations = new List<KriObservationInput>
        {
            new("SUBJ-01", "SITE-01", Qualifies: true, NumeratorContribution: 2m, DenominatorContribution: 20m),
            new("SUBJ-10", "SITE-02", Qualifies: true, NumeratorContribution: 8m, DenominatorContribution: 20m),
            new("SUBJ-20", "SITE-03", Qualifies: true, NumeratorContribution: 1m, DenominatorContribution: 3m), // below min accrual 10
        };

        KriScoringEngine.EvaluationComputation result = KriScoringEngine.Evaluate(policy, observations);

        result.GroupResults.Should().HaveCount(3);
        result.InsufficientAccrualGroupCount.Should().Be(1);
        result.SevereGroupCount.Should().Be(1);
        result.GroupResults.Single(r => r.GroupCode == "SITE-03").RiskClassification.Should().Be("InsufficientAccrual");
        result.GroupResults.Single(r => r.GroupCode == "SITE-01").RiskClassification.Should().Be("Normal");
        KriGroupSignalResult site2 = result.GroupResults.Single(r => r.GroupCode == "SITE-02");
        site2.RiskClassification.Should().Be("Severe");
        site2.Rate.Should().Be(0.4m);
        site2.EvidenceCohortParticipants.Should().Contain("SUBJ-10");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task KriMonitoring_PolicyMappingEvaluationReviewAndDelta_EndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var harness = new Harness();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = QaCaller(tenantKey);

        KriPolicySummary policy = await harness.KriService.CreatePolicyAsync(
            caller,
            new KriPolicyRequest(
                tenantKey,
                studyKey,
                "KRI-AE-01",
                "Adverse Event Reporting Rate",
                "EventCount",
                "Patient-Months",
                "Site",
                "CountIdentity",
                WarningThreshold: 4m,
                SevereThreshold: 7m,
                MinimumAccrualSupport: 10m,
                Weight: 2.0m,
                ReasonForChange: "Define protocol AE KRI"),
            ct);

        KriMeasureMappingSummary mapping = await harness.KriService.CreateMeasureMappingAsync(
            caller,
            new KriMeasureMappingRequest(
                tenantKey,
                studyKey,
                policy.PolicyId,
                "MAP-AE-01",
                "folio.ae_events",
                "participant_key",
                "site_code",
                "count(ae_id)",
                "sum(exposure_months)",
                "{\"severity_min\":\"Moderate\"}",
                "Map AE KRI to Folio exposure"),
            ct);
        mapping.InputDomain.Should().Be("folio.ae_events");

        KriSignalEvaluationSummary eval1 = await harness.KriService.EvaluateSignalsAsync(
            caller,
            new KriSignalEvaluationRequest(
                tenantKey,
                studyKey,
                policy.PolicyId,
                "SNAP-2026-12-01",
                [
                    new KriObservationInput("S-1", "SITE-101", true, 2m, 20m),
                    new KriObservationInput("S-3", "SITE-102", true, 9m, 20m),
                ],
                "Monthly KRI snapshot"),
            ct);

        eval1.SevereGroupCount.Should().Be(1);
        eval1.GroupResults.Single(u => u.GroupCode == "SITE-102").RiskClassification.Should().Be("Severe");
        eval1.CompositeRiskScore.Should().BeGreaterThan(0m);
        eval1.DeltaFromPriorCompositeScore.Should().BeNull();

        harness.Clock.Advance(TimeSpan.FromDays(7));
        KriSignalEvaluationSummary eval2 = await harness.KriService.EvaluateSignalsAsync(
            caller,
            new KriSignalEvaluationRequest(
                tenantKey,
                studyKey,
                policy.PolicyId,
                "SNAP-2026-12-08",
                [
                    new KriObservationInput("S-1", "SITE-101", true, 1m, 20m),
                    new KriObservationInput("S-3", "SITE-102", true, 2m, 20m),
                ],
                "Follow-up KRI snapshot"),
            ct);
        eval2.DeltaFromPriorCompositeScore.Should().NotBeNull();
        eval2.SevereGroupCount.Should().Be(0);

        KriSignalReviewSummary review = await harness.KriService.RecordSignalReviewAsync(
            caller,
            new KriSignalReviewRequest(
                tenantKey,
                studyKey,
                eval1.EvaluationId,
                "SITE-102",
                "EscalateToCapa",
                "Investigate high AE rate at Site 102",
                LinkedCapaId: null,
                ReasonForChange: "Triage severe KRI signal"),
            ct);
        review.Decision.Should().Be("EscalateToCapa");

        IReadOnlyList<KriSignalReviewSummary> reviews = await harness.KriService.ListSignalReviewsAsync(
            tenantKey, studyKey, eval1.EvaluationId, ct);
        reviews.Should().ContainSingle(r => r.ReviewId == review.ReviewId);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task ReleaseDisposition_TransitionsFromPendingAndHoldToApprovedWhenEvidenceAndSignalsClear()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var harness = new Harness();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = QaCaller(tenantKey);

        // 1. Missing control evidence -> PendingEvidence.
        ReleaseDispositionSummary pending = await harness.DispositionService.RecordDispositionAsync(
            caller,
            new ReleaseDispositionRequest(
                tenantKey,
                studyKey,
                UseRevision: "REV-2026.1",
                RiskLevel: "High",
                ControlEvidenceSummary: null,
                ResidualRiskRationale: "Awaiting final control evidence package",
                RequiredActivitiesSatisfied: true,
                LinkedCapaIds: null,
                LinkedKriEvaluationIds: null,
                ReasonForChange: "Initial disposition check"),
            signerDisplayName: "Dr. QA Releaser",
            ct);
        pending.DispositionStatus.Should().Be("PendingEvidence");
        pending.ReleaseApproved.Should().BeFalse();
        pending.HoldOrPendingBasis.Should().NotBeNullOrWhiteSpace();

        // 2. Open CAPA -> HoldForReassessment.
        CtqFactorSummary ctq = await harness.CtqCapaService.RegisterCtqFactorAsync(
            caller,
            new CtqFactorRegistration(tenantKey, studyKey, "CTQ-REL", "Release integrity", "Critical", "0%", "Setup"),
            ct);
        AssureCapaSummary capa = await harness.CtqCapaService.OpenCapaAsync(
            caller,
            new AssureCapaRequest(tenantKey, studyKey, ctq.FactorId, "CAPA-REL-1", "Critical", "Open issue", "Deviation"),
            ct);

        ReleaseDispositionSummary held = await harness.DispositionService.RecordDispositionAsync(
            caller,
            new ReleaseDispositionRequest(
                tenantKey,
                studyKey,
                UseRevision: "REV-2026.1",
                RiskLevel: "High",
                ControlEvidenceSummary: "IQ/OQ/PQ evidence verified",
                ResidualRiskRationale: "Re-checking with open CAPA",
                RequiredActivitiesSatisfied: true,
                LinkedCapaIds: [capa.CapaId],
                LinkedKriEvaluationIds: null,
                ReasonForChange: "Re-check with open CAPA"),
            signerDisplayName: "Dr. QA Releaser",
            ct);
        held.DispositionStatus.Should().Be("HoldForReassessment");
        held.ReleaseApproved.Should().BeFalse();
        held.OpenBlockingCapaCount.Should().Be(1);

        // 3. Close CAPA -> ApprovedForRelease with Part 11 signature receipt.
        await harness.CtqCapaService.CloseCapaAsync(caller, tenantKey, studyKey, capa.CapaId, "Resolved", ct);

        ReleaseDispositionSummary approved = await harness.DispositionService.RecordDispositionAsync(
            caller,
            new ReleaseDispositionRequest(
                tenantKey,
                studyKey,
                UseRevision: "REV-2026.1",
                RiskLevel: "High",
                ControlEvidenceSummary: "IQ/OQ/PQ evidence verified",
                ResidualRiskRationale: "All critical CAPAs closed; residual risk acceptable",
                RequiredActivitiesSatisfied: true,
                LinkedCapaIds: [capa.CapaId],
                LinkedKriEvaluationIds: null,
                ReasonForChange: "Final batch release approval"),
            signerDisplayName: "Dr. QA Releaser",
            ct);
        approved.DispositionStatus.Should().Be("ApprovedForRelease");
        approved.ReleaseApproved.Should().BeTrue();
        approved.OpenBlockingCapaCount.Should().Be(0);
        approved.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
    }
}
