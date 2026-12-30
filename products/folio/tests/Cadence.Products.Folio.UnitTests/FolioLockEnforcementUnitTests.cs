using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.ESource;
using Cadence.Products.Folio.Persistence;
using Cadence.Products.Folio.Subjects;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Folio.UnitTests;

/// <summary>
/// Unit tests verifying Folio enrollment sync and eSource attestation enforce granular
/// <see cref="IGxPClinicalWriteLock"/> checks (study, site, subject, and enrollment scope).
/// </summary>
[Trait("Category", "Unit")]
public sealed class FolioLockEnforcementUnitTests
{
    private sealed class RecordingWriteLock : IGxPClinicalWriteLock
    {
        public bool Writable { get; set; } = true;
        public string? LastStudyCode { get; private set; }
        public string? LastSiteCode { get; private set; }
        public string? LastSubjectCode { get; private set; }
        public Guid? LastEnrollmentId { get; private set; }

        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) =>
            IsWritableAsync(studyCode, siteCode, subjectCode, enrollmentId: null, cancellationToken);

        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            Guid? enrollmentId,
            CancellationToken cancellationToken)
        {
            LastStudyCode = studyCode;
            LastSiteCode = siteCode;
            LastSubjectCode = subjectCode;
            LastEnrollmentId = enrollmentId;
            return Task.FromResult(Writable);
        }
    }

    private sealed class StubEnrollmentService(GxPEnrollmentRecord existing) : IGxPEnrollmentService
    {
        public Task<GxPEnrollmentRecord> ScreenAsync(GxPCallerContext caller, GxPScreenEnrollmentRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(existing);

        public Task<GxPEnrollmentRecord> ChangeStatusAsync(GxPCallerContext caller, GxPChangeEnrollmentStatusRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(existing with { Status = request.TargetStatus });

        public Task<GxPEnrollmentRecord?> GetAsync(ClinicalTenantId tenantId, Guid enrollmentId, CancellationToken cancellationToken = default) =>
            Task.FromResult<GxPEnrollmentRecord?>(enrollmentId == existing.EnrollmentId ? existing : null);

        public Task<IReadOnlyList<GxPEnrollmentRecord>> ListByStudyAsync(ClinicalTenantId tenantId, ClinicalStudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GxPEnrollmentRecord>>([existing]);

        public Task<int> CountScreeningEnrollmentsAsync(ClinicalTenantId tenantId, ClinicalStudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);
    }

    private static GxPCallerContext CoordinatorCaller(ClinicalTenantId tenantKey) =>
        new(
            "crc-01",
            tenantKey,
            new HashSet<string>(["site_coordinator", "investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task FolioEnrollmentSync_EnforcesWriteLockWithEnrollmentScope_AndRejectsLockedMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        Guid enrollmentId = Guid.CreateVersion7();

        var existing = new GxPEnrollmentRecord(
            enrollmentId,
            tenantKey,
            studyKey,
            siteKey,
            participantKey,
            "SUBJ-001",
            GxPEnrollmentStatus.Screening,
            null,
            new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero),
            "hash-01",
            1);

        var writeLock = new RecordingWriteLock { Writable = false };
        var sync = new FolioEnrollmentSyncService(new StubEnrollmentService(existing), writeLock);
        GxPCallerContext caller = CoordinatorCaller(tenantKey);

        Func<Task> screenCall = () => sync.ScreenSubjectAsync(
            caller,
            new FolioScreenSubjectRequest(tenantKey, studyKey, siteKey, participantKey, "SUBJ-002", "Screen post-lock"),
            ct);
        await screenCall.Should().ThrowAsync<FolioClinicalScopeLockedException>();
        writeLock.LastStudyCode.Should().Be(studyKey.ToString());
        writeLock.LastSiteCode.Should().Be(siteKey.ToString());
        writeLock.LastSubjectCode.Should().Be("SUBJ-002");

        Func<Task> transitionCall = () => sync.TransitionSubjectStatusAsync(
            caller,
            new FolioTransitionSubjectStatusRequest(tenantKey, enrollmentId, GxPEnrollmentStatus.Enrolled, "Enroll post-lock"),
            ct);
        await transitionCall.Should().ThrowAsync<FolioClinicalScopeLockedException>();
        writeLock.LastStudyCode.Should().Be(studyKey.ToString());
        writeLock.LastSiteCode.Should().Be(siteKey.ToString());
        writeLock.LastSubjectCode.Should().Be("SUBJ-001");
        writeLock.LastEnrollmentId.Should().Be(enrollmentId);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task FolioESourceService_ResolvesSiteSubjectAndEnrollmentScope_FromFormRecordAndRequest()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync(ct);
        DbContextOptions<FolioDbContext> options = new DbContextOptionsBuilder<FolioDbContext>().UseSqlite(conn).Options;
        using var db = new FolioDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 15, 11, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        using ServiceProvider sp = services.BuildServiceProvider();

        IGxPMerkleAuditService<FolioDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<FolioDbContext>>();
        IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        Guid formId = Guid.CreateVersion7();
        Guid enrollmentId = Guid.CreateVersion7();

        db.FormRecords.Add(new FolioFormRecord
        {
            Id = formId,
            TenantId = tenantKey,
            StudyKey = studyKey,
            SiteKey = siteKey,
            ParticipantKey = participantKey,
            VisitCode = "V1",
            FormCode = "VITALS",
            Status = "InProgress",
            ObservationsJson = "{}",
            AuditBlockHash = "abc",
            CreatedAt = clock.UtcNow.UtcDateTime,
            CreatedBy = "crc-01",
            ReasonForChange = "Init",
            VersionIndex = 1,
        });
        await db.SaveChangesAsync(ct);

        var writeLock = new RecordingWriteLock { Writable = false };
        var eSource = new FolioESourceService(db, clock, audit, signatures, scopeGuard: null, writeLock: writeLock);

        Func<Task> attestCall = () => eSource.AttestSourceAsync(
            CoordinatorCaller(tenantKey),
            new FolioESourceAttestationRequest(
                tenantKey,
                studyKey,
                formId,
                "EHR-FHIR-R4",
                "OBS-LOCK-001",
                "{\"bp\":120}",
                "Dr. Investigator",
                "Attest post-lock",
                EnrollmentId: enrollmentId),
            ct);

        await attestCall.Should().ThrowAsync<FolioClinicalScopeLockedException>();
        writeLock.LastStudyCode.Should().Be(studyKey.ToString());
        writeLock.LastSiteCode.Should().Be(siteKey.ToString());
        writeLock.LastSubjectCode.Should().Be(participantKey.ToString());
        writeLock.LastEnrollmentId.Should().Be(enrollmentId);
    }
}
