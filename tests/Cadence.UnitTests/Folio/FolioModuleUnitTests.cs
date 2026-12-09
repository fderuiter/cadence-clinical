using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;
using Cadence.Products.Folio;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Persistence;
using Cadence.Products.Folio.Persistence.Migrations;
using Cadence.Products.Folio.Subjects;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Folio;

/// <summary>
/// Unit proofs for Cadence Folio module registration (canonical EDC consolidated onto <c>Cadence.Products.Folio.Ecrf</c>,
/// scoped durable eSource/form-reader services, zero volatile EDC singletons), Core enrollment transition rules,
/// Folio -> Core -> Assure lock-readiness synchronization (1f920117), FolioDbContext RLS DDL, and zero Allocate coupling.
/// </summary>
public sealed class FolioModuleUnitTests
{
    private sealed class EnrollmentAwareKernelLockClient(IGxPEnrollmentService enrollments) : IGxPKernelLockClient, IGxPClinicalWriteLock
    {
        public async Task<GxPKernelLockReadiness> GetLockReadinessAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<GxPEnrollmentRecord> all = await enrollments
                .ListByStudyAsync(tenantKey, studyKey, cancellationToken)
                .ConfigureAwait(false);
            int screening = all.Count(static e => e.Status == GxPEnrollmentStatus.Screening);
            return new GxPKernelLockReadiness(
                IsAvailable: true,
                ReadyForLock: screening == 0,
                OpenQueryCount: 0,
                UnsignedFormCount: 0,
                UnverifiedValueCount: 0,
                UnopenedVisitCount: 0,
                MissingRequiredItemCount: 0,
                OpenErrorFindingCount: 0,
                ScreeningEnrollmentCount: screening);
        }

        public Task<GxPKernelApplyLockResult> ApplyStudyLockAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            string reasonForChange,
            string idempotencyKey,
            string? sigToken,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPKernelApplyLockResult(true, false, "assertion:test", "attestation:test", "cert:test", DateTimeOffset.UnixEpoch, null, null));

        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private static ServiceProvider CreateServiceProvider(FakeGxPClock? clock = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock ?? new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)));
        services.AddCadenceCoreGxP();
        var sqlite = new SqliteConnection("DataSource=:memory:");
        sqlite.Open();
        services.AddSingleton(sqlite);
        services.AddDbContext<AssureDbContext>(opts => opts.UseSqlite(sqlite));
        services.AddSingleton<EnrollmentAwareKernelLockClient>();
        services.AddSingleton<IGxPKernelLockClient>(sp => sp.GetRequiredService<EnrollmentAwareKernelLockClient>());
        services.AddSingleton<IGxPClinicalWriteLock>(sp => sp.GetRequiredService<EnrollmentAwareKernelLockClient>());
        services.AddSingleton<IFolioEnrollmentSyncService, FolioEnrollmentSyncService>();
        services.AddScoped<IAssureCtqCapaService, AssureCtqCapaService>();
        services.AddScoped<IAssureLockGovernanceService, AssureLockGovernanceService>();
        services.AddScoped<IAssureInspectionBinderService, AssureInspectionBinderService>();
        services.AddScoped<IAssureQualityService, AssureQualityService>();
        ServiceProvider sp = services.BuildServiceProvider();
        using IServiceScope scope = sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<AssureDbContext>().Database.EnsureCreated();
        return sp;
    }

    private static GxPCallerContext SiteCoordinatorCaller(ClinicalTenantId tenantKey, string actorId = "crc-site-01") =>
        new(
            actorId,
            tenantKey,
            new HashSet<string>(["site_coordinator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-TX-1")]
    public void FolioModule_RegistersScopedESourceAndFormReader_AndRetiresInMemoryEdcSingletons()
    {
        var services = new ServiceCollection();
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = "Host=localhost;Database=cadence_unit_test;Username=postgres;Password=postgres",
            })
            .Build();
        new FolioModule().RegisterServices(services, config);

        services.Should().ContainSingle(d =>
            d.ServiceType == typeof(IFolioESourceService) && d.Lifetime == ServiceLifetime.Scoped);
        services.Should().ContainSingle(d =>
            d.ServiceType == typeof(IFolioFormReader) && d.Lifetime == ServiceLifetime.Scoped);

        Assembly folioAssembly = typeof(FolioModule).Assembly;
        string[] retiredTypes = ["FolioFormService", "FolioEditCheckService", "FolioQueryService", "FolioSdvService"];
        folioAssembly.GetTypes()
            .Select(static t => t.Name)
            .Should().NotContain(name => retiredTypes.Contains(name, StringComparer.Ordinal));
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-TX-1")]
    public async Task CoreEnrollmentStatusTransitions_EnforceStateMachineAndAssignGapFreeEnrollmentNumbers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ServiceProvider sp = CreateServiceProvider();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        GxPCallerContext caller = SiteCoordinatorCaller(tenantKey);

        IGxPEnrollmentService enrollments = sp.GetRequiredService<IGxPEnrollmentService>();

        GxPEnrollmentRecord subjA = await enrollments.ScreenAsync(
            caller,
            new GxPScreenEnrollmentRequest(tenantKey, studyKey, siteKey, ClinicalParticipantId.New(), "SUBJ-001", "Initial screening"),
            ct);
        GxPEnrollmentRecord subjB = await enrollments.ScreenAsync(
            caller,
            new GxPScreenEnrollmentRequest(tenantKey, studyKey, siteKey, ClinicalParticipantId.New(), "SUBJ-002", "Initial screening"),
            ct);

        subjA.Status.Should().Be(GxPEnrollmentStatus.Screening);
        subjA.EnrollmentNumber.Should().BeNull();

        GxPEnrollmentRecord enrolledA = await enrollments.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenantKey, subjA.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Eligibility confirmed"),
            ct);
        GxPEnrollmentRecord enrolledB = await enrollments.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenantKey, subjB.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Eligibility confirmed"),
            ct);

        enrolledA.EnrollmentNumber.Should().Be(1);
        enrolledB.EnrollmentNumber.Should().Be(2);

        // Terminal transition blocks any subsequent move.
        GxPEnrollmentRecord activeA = await enrollments.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenantKey, subjA.EnrollmentId, GxPEnrollmentStatus.Active, "Treatment started"),
            ct);
        GxPEnrollmentRecord completedA = await enrollments.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenantKey, activeA.EnrollmentId, GxPEnrollmentStatus.Completed, "Study finished"),
            ct);
        completedA.Status.Should().Be(GxPEnrollmentStatus.Completed);

        Func<Task> illegalMove = () => enrollments.ChangeStatusAsync(
            caller,
            new GxPChangeEnrollmentStatusRequest(tenantKey, completedA.EnrollmentId, GxPEnrollmentStatus.Active, "Illegal reopen"),
            ct);
        await illegalMove.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SCOPE-1")]
    public async Task FolioToCoreToAssure_EnrollmentSyncClearsScreeningEnrollmentsBlockerBeforeLock()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using ServiceProvider sp = CreateServiceProvider();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        GxPCallerContext caller = SiteCoordinatorCaller(tenantKey, "dm-lead-01");

        IFolioEnrollmentSyncService folioSync = sp.GetRequiredService<IFolioEnrollmentSyncService>();
        IAssureQualityService assure = sp.GetRequiredService<IAssureQualityService>();

        // 1. Screen subject in Folio -> Core records Screening disposition -> Assure flags ASSURE.SCREENING_ENROLLMENTS.
        GxPEnrollmentRecord screened = await folioSync.ScreenSubjectAsync(
            caller,
            new FolioScreenSubjectRequest(tenantKey, studyKey, siteKey, ClinicalParticipantId.New(), "SUBJ-SYNC-1", "Screening visit"),
            ct);

        LockReadinessSnapshot blocked = await assure.EvaluateLockReadinessAsync(
            caller,
            new LockReadinessRequest(tenantKey, studyKey, "Pre-lock readiness check"),
            ct);
        blocked.IsLockReady.Should().BeFalse();
        blocked.Blockers.Should().ContainSingle(b => b.BlockerCode == "ASSURE.SCREENING_ENROLLMENTS" && b.Count == 1);

        // 2. Transition subject to Enrolled in Folio -> Core assigns EnrollmentNumber = 1 -> Assure blocker clears.
        GxPEnrollmentRecord enrolled = await folioSync.TransitionSubjectStatusAsync(
            caller,
            new FolioTransitionSubjectStatusRequest(tenantKey, screened.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Eligible for enrollment"),
            ct);
        enrolled.Status.Should().Be(GxPEnrollmentStatus.Enrolled);
        enrolled.EnrollmentNumber.Should().Be(1);

        LockReadinessSnapshot ready = await assure.EvaluateLockReadinessAsync(
            caller,
            new LockReadinessRequest(tenantKey, studyKey, "Post-sync readiness check"),
            ct);
        ready.IsLockReady.Should().BeTrue();
        ready.ReadinessScorePercent.Should().Be(100);
        ready.Blockers.Should().BeEmpty();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void FolioDbContext_InitialMigration_EnablesForcedTenantRlsOnAllTables()
    {
        var migration = new InitialFolioSchema();
        List<string> upSql = migration.UpOperations
            .OfType<SqlOperation>()
            .Select(static op => op.Sql)
            .ToList();

        string[] expectedTables =
        [
            "audit_log_entries",
            "folio_form_records",
            "folio_edit_check_results",
            "folio_query_records",
            "folio_sdv_verifications",
            "folio_esource_attestations",
        ];

        foreach (string table in expectedTables)
        {
            upSql.Should().Contain(GxPTenantRlsSql.EnableForTenantColumn(FolioDbContext.FolioSchemaName, table));
        }
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void FolioAssembly_HasZeroReferenceToAllocate()
    {
        Assembly folioAssembly = typeof(FolioModule).Assembly;
        Assembly contractsAssembly = typeof(IFolioESourceService).Assembly;

        folioAssembly.GetReferencedAssemblies()
            .Select(static a => a.Name)
            .Should().NotContain(name => name != null && name.Contains("Allocate", StringComparison.OrdinalIgnoreCase));
        contractsAssembly.GetReferencedAssemblies()
            .Select(static a => a.Name)
            .Should().NotContain(name => name != null && name.Contains("Allocate", StringComparison.OrdinalIgnoreCase));
    }
}
