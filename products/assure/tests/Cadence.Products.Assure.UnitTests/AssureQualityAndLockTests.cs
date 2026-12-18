using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Assure.UnitTests;

/// <summary>
/// Unit tests for Cadence Assure CtQ/CAPA quality controls and database lock governance.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AssureQualityAndLockTests
{
    private sealed class FakeKernelLockState : IGxPKernelLockClient, IGxPClinicalWriteLock
    {
        public GxPKernelLockReadiness Readiness { get; set; } = new(
            IsAvailable: true,
            ReadyForLock: true,
            OpenQueryCount: 0,
            UnsignedFormCount: 0,
            UnverifiedValueCount: 0,
            UnopenedVisitCount: 0,
            MissingRequiredItemCount: 0,
            OpenErrorFindingCount: 0,
            ScreeningEnrollmentCount: 0,
            PendingScheduledVisitCount: 0,
            UnreviewedValueCount: 0);

        public HashSet<ClinicalStudyId> LockedStudies { get; } = [];
        public int ApplyLockCalls { get; private set; }
        public string? LastForwardedSigToken { get; private set; }
        public string? LastForwardedIdempotencyKey { get; private set; }

        public Task<GxPKernelLockReadiness> GetLockReadinessAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Readiness);

        public Task<GxPKernelApplyLockResult> ApplyStudyLockAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            string reasonForChange,
            string idempotencyKey,
            string? sigToken,
            CancellationToken cancellationToken = default)
        {
            ApplyLockCalls++;
            LastForwardedSigToken = sigToken;
            LastForwardedIdempotencyKey = idempotencyKey;
            if (!Readiness.ReadyForLock)
            {
                return Task.FromResult(new GxPKernelApplyLockResult(
                    Succeeded: false,
                    AlreadyLocked: false,
                    LockRef: null,
                    AttestationRef: null,
                    CertificateId: null,
                    LockedAtUtc: null,
                    ErrorCode: "LOCK_BLOCKERS_PRESENT",
                    Message: "Core reported blockers."));
            }

            LockedStudies.Add(studyKey);
            return Task.FromResult(new GxPKernelApplyLockResult(
                Succeeded: true,
                AlreadyLocked: false,
                LockRef: $"assertion:{Guid.CreateVersion7():D}",
                AttestationRef: $"attestation:{Guid.CreateVersion7():D}",
                CertificateId: $"cert:{Guid.CreateVersion7():D}",
                LockedAtUtc: new DateTimeOffset(2026, 12, 1, 13, 0, 0, TimeSpan.Zero),
                ErrorCode: null,
                Message: null));
        }

        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken)
        {
            string raw = studyCode.StartsWith("study:", StringComparison.OrdinalIgnoreCase)
                ? studyCode["study:".Length..]
                : studyCode;
            if (Guid.TryParse(raw, out Guid id))
            {
                return Task.FromResult(!LockedStudies.Contains(new ClinicalStudyId(id)));
            }

            return Task.FromResult(true);
        }
    }

    private sealed class TestHarness : IDisposable
    {
        public SqliteConnection Connection { get; }
        public AssureDbContext DbContext { get; }
        public AssureQualityService Quality { get; }
        public FakeGxPClock Clock { get; }
        public IGxPMerkleAuditService<AssureDbContext> Audit { get; }
        public FakeKernelLockState KernelLock { get; }

        public TestHarness()
        {
            Connection = new SqliteConnection("DataSource=:memory:");
            Connection.Open();

            DbContextOptions<AssureDbContext> options = new DbContextOptionsBuilder<AssureDbContext>()
                .UseSqlite(Connection)
                .Options;
            DbContext = new AssureDbContext(options);
            DbContext.Database.EnsureCreated();

            Clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
            var services = new ServiceCollection();
            services.AddSingleton<IGxPClock>(Clock);
            services.AddCadenceCoreGxP();
            ServiceProvider sp = services.BuildServiceProvider();

            Audit = sp.GetRequiredService<IGxPMerkleAuditService<AssureDbContext>>();
            IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();
            KernelLock = new FakeKernelLockState();

            var ctqCapa = new AssureCtqCapaService(DbContext, Clock, Audit, KernelLock);
            var lockGov = new AssureLockGovernanceService(DbContext, Clock, Audit, signatures, KernelLock, KernelLock);
            var binder = new AssureInspectionBinderService(DbContext, Audit, signatures, KernelLock);
            Quality = new AssureQualityService(ctqCapa, lockGov, binder);
        }

        public void Dispose()
        {
            DbContext.Dispose();
            Connection.Dispose();
        }
    }

    private static GxPCallerContext QualityLeadCaller(ClinicalTenantId tenantKey, string actorId = "qa-lead-1") =>
        new(
            actorId,
            tenantKey,
            new HashSet<string>(["qa_lead"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task CtqCapaAndLockReadiness_UsesAuthoritativeCoreReadiness_DelegatesLockAndEnforcesLockActive()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var harness = new TestHarness();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = QualityLeadCaller(tenantKey);

        CtqFactorSummary ctq = await harness.Quality.RegisterCtqFactorAsync(
            caller,
            new CtqFactorRegistration(
                tenantKey,
                studyKey,
                "CTQ-ENDPOINT-01",
                "Primary efficacy endpoint completeness",
                "Critical",
                "<= 1% missing assessments",
                "ICH E6(R3) quality by design setup"),
            ct);

        AssureCapaSummary capa = await harness.Quality.OpenCapaAsync(
            caller,
            new AssureCapaRequest(
                tenantKey,
                studyKey,
                ctq.FactorId,
                "CAPA-2026-001",
                "Critical",
                "Missing endpoint window check at Site 104",
                "Deviation logged during interim QA review"),
            ct);

        // Core reports open queries + unsigned CRFs, while Assure has an open CAPA -> lock blocked.
        harness.KernelLock.Readiness = new GxPKernelLockReadiness(
            IsAvailable: true,
            ReadyForLock: false,
            OpenQueryCount: 2,
            UnsignedFormCount: 1,
            UnverifiedValueCount: 0,
            UnopenedVisitCount: 0,
            MissingRequiredItemCount: 0,
            OpenErrorFindingCount: 0,
            ScreeningEnrollmentCount: 0,
            PendingScheduledVisitCount: 0,
            UnreviewedValueCount: 0);

        LockReadinessSnapshot blockedSnapshot = await harness.Quality.EvaluateLockReadinessAsync(
            caller,
            new LockReadinessRequest(tenantKey, studyKey, "Pre-lock readiness check"),
            ct);
        blockedSnapshot.IsLockReady.Should().BeFalse();
        blockedSnapshot.ReadinessScorePercent.Should().BeLessThan(100);
        blockedSnapshot.Blockers.Select(b => b.BlockerCode).Should().BeEquivalentTo(
            "ASSURE.OPEN_QUERIES", "ASSURE.UNSIGNED_CRFS", "ASSURE.OPEN_CAPAS");

        // Readiness snapshot must be persisted to AssureDbContext.
        (await harness.DbContext.LockReadinessSnapshots.CountAsync(ct)).Should().Be(1);

        StudyLockEnforcementResult refusedLock = await harness.Quality.LockStudyAsync(
            caller, tenantKey, studyKey, "Dr. Elena QA", "Premature lock attempt", cancellationToken: ct);
        refusedLock.IsLocked.Should().BeFalse();
        refusedLock.ErrorCode.Should().Be("LOCK_BLOCKERS_PRESENT");
        harness.KernelLock.ApplyLockCalls.Should().Be(0);

        // Close CAPA and clear Core blockers.
        harness.Clock.Advance(TimeSpan.FromHours(1));
        AssureCapaSummary closedCapa = await harness.Quality.CloseCapaAsync(
            caller, tenantKey, studyKey, capa.CapaId, "Corrective action verified", ct);
        closedCapa.Status.Should().Be("Closed");
        closedCapa.ClosedAtUtc.Should().NotBeNull();

        harness.KernelLock.Readiness = harness.KernelLock.Readiness with
        {
            ReadyForLock = true,
            OpenQueryCount = 0,
            UnsignedFormCount = 0,
        };

        LockReadinessSnapshot readySnapshot = await harness.Quality.EvaluateLockReadinessAsync(
            caller,
            new LockReadinessRequest(tenantKey, studyKey, "Final pre-lock readiness check"),
            ct);
        readySnapshot.IsLockReady.Should().BeTrue();
        readySnapshot.ReadinessScorePercent.Should().Be(100);
        readySnapshot.Blockers.Should().BeEmpty();

        // Lock study -> delegates to Core with forwarded sig token and idempotency key.
        StudyLockEnforcementResult locked = await harness.Quality.LockStudyAsync(
            caller,
            tenantKey,
            studyKey,
            "Dr. Elena QA",
            "Final database lock sign-off",
            sigToken: "sig-tok-123",
            idempotencyKey: "lock-idem-1",
            cancellationToken: ct);
        locked.IsLocked.Should().BeTrue();
        locked.WriteAllowed.Should().BeFalse();
        locked.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        harness.KernelLock.ApplyLockCalls.Should().Be(1);
        harness.KernelLock.LastForwardedSigToken.Should().Be("sig-tok-123");
        harness.KernelLock.LastForwardedIdempotencyKey.Should().Be("lock-idem-1");

        // Write check delegates to IGxPClinicalWriteLock -> LOCK_ACTIVE.
        StudyLockEnforcementResult writeCheck = await harness.Quality.CheckStudyWriteAllowedAsync(tenantKey, studyKey, ct);
        writeCheck.IsLocked.Should().BeTrue();
        writeCheck.WriteAllowed.Should().BeFalse();
        writeCheck.ErrorCode.Should().Be("LOCK_ACTIVE");

        Func<Task> postLockWrite = () => harness.Quality.RegisterCtqFactorAsync(
            caller,
            new CtqFactorRegistration(tenantKey, studyKey, "CTQ-LATE", "Late factor", "Minor", "N/A", "Post-lock write"),
            ct);
        StudyLockActiveException ex = (await postLockWrite.Should().ThrowAsync<StudyLockActiveException>()).Which;
        ex.ErrorCode.Should().Be("LOCK_ACTIVE");

        // Assemble Merkle-verified, e-signed inspection evidence binder.
        InspectionEvidenceBinder binder = await harness.Quality.AssembleInspectionBinderAsync(
            caller, tenantKey, studyKey, "Dr. Elena QA", "FDA inspection readiness export", ct);
        binder.CtqFactorCount.Should().Be(1);
        binder.CapaCount.Should().Be(1);
        binder.OpenCapaCount.Should().Be(0);
        binder.IsStudyLocked.Should().BeTrue();
        binder.MerkleChainValid.Should().BeTrue();
        binder.VerifiedAuditEntries.Should().BeGreaterThanOrEqualTo(5);
        binder.BinderDigestSha256.Should().HaveLength(64);
        binder.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        (await harness.Audit.VerifyChainAsync(tenantKey, cancellationToken: ct)).IsValid.Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task EvaluateLockReadiness_FailsClosed_WhenCoreLockClientIsUnavailable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var harness = new TestHarness();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = QualityLeadCaller(tenantKey);

        harness.KernelLock.Readiness = new GxPKernelLockReadiness(
            IsAvailable: false,
            ReadyForLock: false,
            OpenQueryCount: 0,
            UnsignedFormCount: 0,
            UnverifiedValueCount: 0,
            UnopenedVisitCount: 0,
            MissingRequiredItemCount: 0,
            OpenErrorFindingCount: 0,
            ScreeningEnrollmentCount: 0,
            PendingScheduledVisitCount: 0,
            UnreviewedValueCount: 0,
            FailureReason: "Core unavailable");

        LockReadinessSnapshot snapshot = await harness.Quality.EvaluateLockReadinessAsync(
            caller,
            new LockReadinessRequest(tenantKey, studyKey, "Check during Core outage"),
            ct);
        snapshot.IsLockReady.Should().BeFalse();
        snapshot.Blockers.Should().Contain(b => b.BlockerCode == "ASSURE.CORE_READINESS_UNAVAILABLE");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task RegisterCtqFactor_CrossTenantCaller_IsRejected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var harness = new TestHarness();
        ClinicalTenantId callerTenant = ClinicalTenantId.New();
        ClinicalTenantId targetTenant = ClinicalTenantId.New();

        Func<Task> act = () => harness.Quality.RegisterCtqFactorAsync(
            QualityLeadCaller(callerTenant),
            new CtqFactorRegistration(targetTenant, ClinicalStudyId.New(), "CTQ-1", "Title", "Major", "1%", "Cross-tenant"),
            ct);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void AssureDbContext_EnforcesAssureSchema_ForcedRlsOnAuditAndDomainTables_RestrictDelete_AndGxpConventions()
    {
        DbContextOptions<AssureDbContext> options = new DbContextOptionsBuilder<AssureDbContext>()
            .UseNpgsql("Host=localhost;Database=cadence_assure_model_test")
            .Options;

        using var context = new AssureDbContext(options);
        context.SchemaName.Should().Be("assure");

        IMigrationsAssembly migrations = context.GetService<IMigrationsAssembly>();
        string provider = context.Database.ProviderName!;
        string sql = string.Join(
            Environment.NewLine,
            migrations.Migrations.Values
                .SelectMany(type => migrations.CreateMigration(type, provider).UpOperations.OfType<SqlOperation>())
                .Select(op => op.Sql));

        foreach (string table in new[]
        {
            "audit_log_entries",
            "assure_ctq_factors",
            "assure_capa_records",
            "assure_lock_readiness_snapshots",
            "assure_idempotency_records",
            "assure_kri_policies",
            "assure_kri_measure_mappings",
            "assure_kri_signal_evaluations",
            "assure_kri_signal_reviews",
            "assure_release_dispositions",
        })
        {
            sql.Should().Contain(GxPTenantRlsSql.EnableForTenantColumn("assure", table));
        }

        foreach (Type entityType in new[]
        {
            typeof(AssureCtqFactor),
            typeof(AssureCapaRecord),
            typeof(AssureLockReadinessSnapshot),
            typeof(AssureKriPolicy),
            typeof(AssureKriMeasureMapping),
            typeof(AssureKriSignalEvaluation),
            typeof(AssureKriSignalReview),
            typeof(AssureReleaseDisposition),
        })
        {
            typeof(IGxPAuditable).IsAssignableFrom(entityType).Should().BeTrue();
            var efEntity = context.Model.FindEntityType(entityType);
            efEntity.Should().NotBeNull();
            efEntity!.GetSchema().Should().Be("assure");
            efEntity.FindProperty("TenantId")!.GetColumnName().Should().Be("tenant_id");
            efEntity.FindProperty(nameof(IGxPAuditable.VersionIndex))!.IsConcurrencyToken.Should().BeTrue();
            efEntity.GetForeignKeys().Should().OnlyContain(fk => fk.DeleteBehavior == DeleteBehavior.Restrict);
        }
    }
}
