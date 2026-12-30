using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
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
/// Unit tests verifying post-lock 423 enforcement across Assure disposition &amp; KRI services,
/// grounded deterministic inspection binder assembly, and uncapped paginated RFC 6962 Merkle proofs.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AssureUnifiedLockAndGroundedBinderTests
{
    private sealed class SwitchableWriteLock : IGxPClinicalWriteLock
    {
        public bool Writable { get; set; } = true;

        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(Writable);
    }

    private sealed class StubKernelLockClient(GxPKernelActiveStudyLock activeLock) : IGxPKernelLockClient
    {
        public Task<GxPKernelLockReadiness> GetLockReadinessAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPKernelLockReadiness(true, true, 0, 0, 0, 0, 0, 0, 0, 0, 0));

        public Task<GxPKernelApplyLockResult> ApplyStudyLockAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            string reasonForChange,
            string idempotencyKey,
            string? sigToken,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPKernelApplyLockResult(true, false, activeLock.LockRef, null, activeLock.CertificateId, activeLock.LockedAtUtc, null, "Locked"));

        public Task<GxPKernelActiveStudyLock> GetActiveStudyLockAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(activeLock);
    }

    private sealed class StubExportManifestPort(IReadOnlyList<string> digests) : IGxPKernelExportManifestPort
    {
        public Task<IReadOnlyList<string>> GetStudyCasebookDigestsAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            DateTimeOffset? cutAtUtc = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(digests);
    }

    private static GxPCallerContext QaCaller(ClinicalTenantId tenantKey) =>
        new(
            "qa-lead-01",
            tenantKey,
            new HashSet<string>(["qa_lead", "auditor"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task ReleaseDispositionAndKriWrites_RejectWithStudyLockActiveException_WhenStudyIsLocked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync(ct);
        DbContextOptions<AssureDbContext> options = new DbContextOptionsBuilder<AssureDbContext>().UseSqlite(conn).Options;
        using var db = new AssureDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        using ServiceProvider sp = services.BuildServiceProvider();

        IGxPMerkleAuditService<AssureDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AssureDbContext>>();
        IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();
        var writeLock = new SwitchableWriteLock { Writable = true };

        var kri = new AssureKriMonitoringService(db, clock, audit, writeLock);
        var disposition = new AssureReleaseDispositionService(db, clock, audit, signatures, writeLock);

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = QaCaller(tenantKey);

        KriPolicySummary policy = await kri.CreatePolicyAsync(
            caller,
            new KriPolicyRequest(tenantKey, studyKey, "KRI-01", "Protocol Deviations", "EventCount", "SubjectDays", "Site", "Standardized", 1.5m, 2.5m, 5, 1.0m, "Init KRI"),
            ct);

        KriSignalEvaluationSummary eval = await kri.EvaluateSignalsAsync(
            caller,
            new KriSignalEvaluationRequest(tenantKey, studyKey, policy.PolicyId, "SNAP-1", [new KriObservationInput("SUBJ-001", "SITE-01", true, 1, 10)], "Init eval"),
            ct);

        // Lock the study: all subsequent KRI and release-disposition mutations must fail with LOCK_ACTIVE.
        writeLock.Writable = false;

        Func<Task> dispositionWrite = () => disposition.RecordDispositionAsync(
            caller,
            new ReleaseDispositionRequest(tenantKey, studyKey, "v1.0", "Low", "Evidence complete", "Acceptable", true, null, null, "Post-lock disposition"),
            "Dr. QA Lead",
            ct);
        (await dispositionWrite.Should().ThrowAsync<StudyLockActiveException>())
            .Which.ErrorCode.Should().Be(StudyLockActiveException.LockActiveCode);

        Func<Task> policyWrite = () => kri.CreatePolicyAsync(
            caller,
            new KriPolicyRequest(tenantKey, studyKey, "KRI-02", "Late Policy", "EventCount", "SubjectDays", "Site", "Standardized", 1.5m, 2.5m, 5, 1.0m, "Post-lock policy"),
            ct);
        await policyWrite.Should().ThrowAsync<StudyLockActiveException>();

        Func<Task> mappingWrite = () => kri.CreateMeasureMappingAsync(
            caller,
            new KriMeasureMappingRequest(tenantKey, studyKey, policy.PolicyId, "MAP-01", "AE", "subjid", "siteid", "count(*)", "days", "{}", "Post-lock map"),
            ct);
        await mappingWrite.Should().ThrowAsync<StudyLockActiveException>();

        Func<Task> evalWrite = () => kri.EvaluateSignalsAsync(
            caller,
            new KriSignalEvaluationRequest(tenantKey, studyKey, policy.PolicyId, "SNAP-2", [new KriObservationInput("SUBJ-001", "SITE-01", true, 2, 10)], "Post-lock eval"),
            ct);
        await evalWrite.Should().ThrowAsync<StudyLockActiveException>();

        Func<Task> reviewWrite = () => kri.RecordSignalReviewAsync(
            caller,
            new KriSignalReviewRequest(tenantKey, studyKey, eval.EvaluationId, "SITE-01", "Resolved", "Reviewed", null, "Post-lock review"),
            ct);
        await reviewWrite.Should().ThrowAsync<StudyLockActiveException>();
    }

    [Fact]
    [KernelRule("K-PROV-1")]
    public async Task InspectionBinder_EmbedsRealKernelLockCert_BlindedCasebooks_RealRtmStatus_DeterministicPinnedCut_AndFullPaginatedProofs()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync(ct);
        DbContextOptions<AssureDbContext> options = new DbContextOptionsBuilder<AssureDbContext>().UseSqlite(conn).Options;
        using var db = new AssureDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        DateTimeOffset lockTime = new(2026, 12, 15, 12, 30, 0, TimeSpan.Zero);
        var clock = new FakeGxPClock(lockTime.AddMinutes(-5));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        using ServiceProvider sp = services.BuildServiceProvider();

        IGxPMerkleAuditService<AssureDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AssureDbContext>>();
        IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();
        var writeLock = new SwitchableWriteLock { Writable = true };

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = QaCaller(tenantKey);

        // Seed 12 CtQ factors so the Merkle tree has > 8 leaves (proving the old 8-leaf cap is removed).
        var ctqService = new AssureCtqCapaService(db, clock, audit, writeLock);
        for (int i = 1; i <= 12; i++)
        {
            await ctqService.RegisterCtqFactorAsync(
                caller,
                new CtqFactorRegistration(tenantKey, studyKey, $"CTQ-{i:D2}", $"Endpoint Integrity #{i}", "High", "0% missing", $"Seed CtQ {i}"),
                ct);
        }

        // Record an approved release disposition so iq_oq_pq_rtm_status computes VERIFIED_RELEASED_LOCKED.
        var disposition = new AssureReleaseDispositionService(db, clock, audit, signatures, writeLock);
        await disposition.RecordDispositionAsync(
            caller,
            new ReleaseDispositionRequest(tenantKey, studyKey, "v1.0", "Low", "IQ/OQ/PQ verified", "Residual risk acceptable", true, null, null, "Approve release"),
            "Dr. QA Lead",
            ct);

        // Now study is locked with a real Kernel LockCertificate and real blinded casebook digests.
        writeLock.Writable = false;
        const string realCertId = "cert-2026-real-kernel-lock-001";
        const string realCertSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var lockClient = new StubKernelLockClient(new GxPKernelActiveStudyLock(
            IsAvailable: true,
            IsLocked: true,
            LockRef: "assertion:11111111-1111-1111-1111-111111111111",
            CertificateId: realCertId,
            CertificateSha256: realCertSha,
            LockedAtUtc: lockTime));
        string[] expectedCasebooks =
        [
            "enrollment:22222222-2222-2222-2222-222222222222:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            "enrollment:33333333-3333-3333-3333-333333333333:cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc",
        ];
        var manifestPort = new StubExportManifestPort(expectedCasebooks);
        var binderService = new AssureInspectionBinderService(db, audit, signatures, writeLock, clock, null, lockClient, manifestPort);

        clock.Advance(TimeSpan.FromMinutes(10));
        InspectionBinderSummary first = await binderService.AssemblePersistedBinderAsync(
            caller, tenantKey, studyKey, "PROTO-01", "Dr. QA Lead", "Final inspection binder", null, ct, pinnedCutAtUtc: lockTime);

        // Advance wall clock and re-assemble with the same pinned cut -> deterministic identical identity & digest.
        clock.Advance(TimeSpan.FromHours(2));
        InspectionBinderSummary second = await binderService.AssemblePersistedBinderAsync(
            caller, tenantKey, studyKey, "PROTO-01", "Dr. QA Lead", "Final inspection binder", null, ct, pinnedCutAtUtc: lockTime);

        second.BinderId.Should().Be(first.BinderId);
        second.BinderCode.Should().Be(first.BinderCode);
        second.BinderDigestSha256.Should().Be(first.BinderDigestSha256);

        InspectionBinderDetail? detail = await binderService.GetInspectionBinderAsync(tenantKey, first.BinderId, ct);
        detail.Should().NotBeNull();
        detail!.LockCertificateRef.Should().Be(realCertId);
        detail.CasebookDigests.Should().BeEquivalentTo(expectedCasebooks);
        detail.MerkleProofs.Count.Should().BeGreaterThan(8, "8-leaf Merkle proof cap must be removed");

        using JsonDocument manifestDoc = JsonDocument.Parse(detail.CsaManifestJson);
        manifestDoc.RootElement.GetProperty("iq_oq_pq_rtm_status").GetString().Should().Be("VERIFIED_RELEASED_LOCKED");
        manifestDoc.RootElement.GetProperty("lock_certificate_sha256").GetString().Should().Be(realCertSha);
        manifestDoc.RootElement.GetProperty("casebook_count").GetInt32().Should().Be(2);

        // Verify paginated /proofs endpoint returns all leaves cleanly across pages.
        InspectionBinderMerkleProofPage? page1 = await binderService.GetInspectionBinderProofsAsync(tenantKey, first.BinderId, page: 1, pageSize: 5, ct);
        InspectionBinderMerkleProofPage? page2 = await binderService.GetInspectionBinderProofsAsync(tenantKey, first.BinderId, page: 2, pageSize: 5, ct);
        page1.Should().NotBeNull();
        page2.Should().NotBeNull();
        page1!.TotalCount.Should().Be(detail.MerkleProofs.Count);
        page1.Items.Should().HaveCount(5);
        page2!.Items.Should().HaveCount(5);
        page2.Items[0].LeafIndex.Should().Be(5);

        // Verify full cryptographic verification passes on the pinned deterministic binder.
        InspectionBinderVerificationResult? verification = await binderService.VerifyInspectionBinderAsync(tenantKey, first.BinderId, ct);
        verification.Should().NotBeNull();
        verification!.Verified.Should().BeTrue(verification.FailureReason ?? string.Empty);
    }
}
