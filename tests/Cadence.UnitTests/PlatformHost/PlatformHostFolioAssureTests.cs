using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Subjects;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.PlatformHost;

/// <summary>
/// Cross-product unit proof for Folio -> Core -> Assure enrollment sync clearing
/// <c>ASSURE.SCREENING_ENROLLMENTS</c> lock readiness blockers.
/// </summary>
public sealed class PlatformHostFolioAssureTests
{
    private sealed class UnlockedClinicalWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class EnrollmentAwareKernelLockClient(IGxPEnrollmentService enrollments) : IGxPKernelLockClient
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
        services.AddSingleton<IGxPClinicalWriteLock, UnlockedClinicalWriteLock>();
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

    /// <summary>Verifies Folio -> Core -> Assure enrollment sync clears screening blockers before study lock.</summary>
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
}
