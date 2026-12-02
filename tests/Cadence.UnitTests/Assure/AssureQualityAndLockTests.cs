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

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Assure;

public sealed class AssureQualityAndLockTests
{
    private static (AssureQualityService Quality, FakeGxPClock Clock, IGxPMerkleAuditService Audit) CreateSut()
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        IGxPMerkleAuditService audit = sp.GetRequiredService<IGxPMerkleAuditService>();
        IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();
        var quality = new AssureQualityService(clock, audit, signatures);
        return (quality, clock, audit);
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
    public async Task CtqCapaAndLockReadiness_BlocksLockUntilCleared_ThenEnforcesLockActiveAndVerifiesBinder()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (quality, clock, audit) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = QualityLeadCaller(tenantKey);

        CtqFactorSummary ctq = await quality.RegisterCtqFactorAsync(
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

        AssureCapaSummary capa = await quality.OpenCapaAsync(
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

        // Open queries + unsigned CRFs + open CAPA block database lock.
        LockReadinessSnapshot blockedSnapshot = await quality.EvaluateLockReadinessAsync(
            caller,
            new LockReadinessRequest(tenantKey, studyKey, OpenQueriesCount: 2, UnsignedCrfsCount: 1, PendingSdvItemsCount: 0, "Pre-lock readiness check"),
            ct);
        blockedSnapshot.IsLockReady.Should().BeFalse();
        blockedSnapshot.ReadinessScorePercent.Should().Be(25);
        blockedSnapshot.Blockers.Select(b => b.BlockerCode).Should().BeEquivalentTo(
            "ASSURE.OPEN_QUERIES", "ASSURE.UNSIGNED_CRFS", "ASSURE.OPEN_CAPAS");

        StudyLockEnforcementResult refusedLock = await quality.LockStudyAsync(
            caller, tenantKey, studyKey, "Dr. Elena QA", "Premature lock attempt", ct);
        refusedLock.IsLocked.Should().BeFalse();
        refusedLock.ErrorCode.Should().Be("LOCK_BLOCKERS_PRESENT");

        // Close CAPA and clear all lock readiness blockers.
        clock.Advance(TimeSpan.FromHours(1));
        AssureCapaSummary closedCapa = await quality.CloseCapaAsync(
            caller, tenantKey, studyKey, capa.CapaId, "Corrective action verified", ct);
        closedCapa.Status.Should().Be("Closed");
        closedCapa.ClosedAtUtc.Should().NotBeNull();

        LockReadinessSnapshot readySnapshot = await quality.EvaluateLockReadinessAsync(
            caller,
            new LockReadinessRequest(tenantKey, studyKey, OpenQueriesCount: 0, UnsignedCrfsCount: 0, PendingSdvItemsCount: 0, "Final pre-lock readiness check"),
            ct);
        readySnapshot.IsLockReady.Should().BeTrue();
        readySnapshot.ReadinessScorePercent.Should().Be(100);
        readySnapshot.Blockers.Should().BeEmpty();

        // Lock study and confirm subsequent writes are refused with LOCK_ACTIVE.
        StudyLockEnforcementResult locked = await quality.LockStudyAsync(
            caller, tenantKey, studyKey, "Dr. Elena QA", "Final database lock sign-off", ct);
        locked.IsLocked.Should().BeTrue();
        locked.WriteAllowed.Should().BeFalse();
        locked.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();

        StudyLockEnforcementResult writeCheck = await quality.CheckStudyWriteAllowedAsync(tenantKey, studyKey, ct);
        writeCheck.IsLocked.Should().BeTrue();
        writeCheck.WriteAllowed.Should().BeFalse();
        writeCheck.ErrorCode.Should().Be("LOCK_ACTIVE");

        Func<Task> postLockWrite = () => quality.RegisterCtqFactorAsync(
            caller,
            new CtqFactorRegistration(tenantKey, studyKey, "CTQ-LATE", "Late factor", "Minor", "N/A", "Post-lock write"),
            ct);
        StudyLockActiveException ex = (await postLockWrite.Should().ThrowAsync<StudyLockActiveException>()).Which;
        ex.ErrorCode.Should().Be("LOCK_ACTIVE");

        // Assemble Merkle-verified, e-signed inspection evidence binder.
        InspectionEvidenceBinder binder = await quality.AssembleInspectionBinderAsync(
            caller, tenantKey, studyKey, "Dr. Elena QA", "FDA inspection readiness export", ct);
        binder.CtqFactorCount.Should().Be(1);
        binder.CapaCount.Should().Be(1);
        binder.OpenCapaCount.Should().Be(0);
        binder.IsStudyLocked.Should().BeTrue();
        binder.MerkleChainValid.Should().BeTrue();
        binder.VerifiedAuditEntries.Should().BeGreaterThanOrEqualTo(6);
        binder.BinderDigestSha256.Should().HaveLength(64);
        binder.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        audit.VerifyChain(tenantKey).IsValid.Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task RegisterCtqFactor_CrossTenantCaller_IsRejected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (quality, _, _) = CreateSut();
        ClinicalTenantId callerTenant = ClinicalTenantId.New();
        ClinicalTenantId targetTenant = ClinicalTenantId.New();

        Func<Task> act = () => quality.RegisterCtqFactorAsync(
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
        })
        {
            sql.Should().Contain(GxPTenantRlsSql.EnableForTenantColumn("assure", table));
        }

        foreach (Type entityType in new[]
        {
            typeof(AssureCtqFactor),
            typeof(AssureCapaRecord),
            typeof(AssureLockReadinessSnapshot),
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
