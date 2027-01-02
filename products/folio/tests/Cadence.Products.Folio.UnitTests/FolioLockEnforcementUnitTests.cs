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
using Cadence.Kernel;
using Cadence.Kernel.Execution;
using Cadence.Products.Folio.Coding;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Endpoints;
using Cadence.Products.Folio.ESource;
using Cadence.Products.Folio.Persistence;
using Cadence.Products.Folio.Subjects;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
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
    public async Task FolioESourceService_ResolvesCanonicalScope_EnforcesLock404AndMismatch()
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
        Guid formId = Guid.CreateVersion7();
        Guid enrollmentId = Guid.CreateVersion7();

        var canonicalScope = new ClinicalFormScope(
            formId,
            tenantKey.Value,
            studyKey.Value,
            enrollmentId,
            "SITE-LOCKED",
            "SUBJ-001");
        var scopeResolver = new StubFormScopeResolver(canonicalScope);

        var writeLock = new RecordingWriteLock { Writable = false };
        var eSource = new FolioESourceService(db, clock, audit, signatures, scopeGuard: null, writeLock: writeLock, formScopeResolver: scopeResolver);

        // 1. Locked canonical scope returns GxPClinicalScopeLockedException even when caller supplies unlocked SiteCode/SubjectCode.
        Func<Task> bypassAttempt = () => eSource.AttestSourceAsync(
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
                SiteCode: "SITE-OPEN",
                SubjectCode: "SUBJ-OPEN"),
            ct);

        await bypassAttempt.Should().ThrowAsync<GxPClinicalScopeLockedException>();
        writeLock.LastStudyCode.Should().Be(studyKey.ToString());
        writeLock.LastSiteCode.Should().Be("SITE-LOCKED");
        writeLock.LastSubjectCode.Should().Be("SUBJ-001");
        writeLock.LastEnrollmentId.Should().Be(enrollmentId);

        // 2. Unknown form returns FolioFormNotFoundException (404).
        writeLock.Writable = true;
        Func<Task> unknownForm = () => eSource.AttestSourceAsync(
            CoordinatorCaller(tenantKey),
            new FolioESourceAttestationRequest(
                tenantKey,
                studyKey,
                Guid.CreateVersion7(),
                "EHR-FHIR-R4",
                "OBS-UNKNOWN-001",
                "{\"bp\":120}",
                "Dr. Investigator",
                "Attest unknown form"),
            ct);
        await unknownForm.Should().ThrowAsync<FolioFormNotFoundException>();

        // 3. Out-of-study form returns FolioFormNotFoundException (404).
        Func<Task> outOfStudyForm = () => eSource.AttestSourceAsync(
            CoordinatorCaller(tenantKey),
            new FolioESourceAttestationRequest(
                tenantKey,
                ClinicalStudyId.New(),
                formId,
                "EHR-FHIR-R4",
                "OBS-OUTOFSTUDY-001",
                "{\"bp\":120}",
                "Dr. Investigator",
                "Attest wrong study"),
            ct);
        await outOfStudyForm.Should().ThrowAsync<FolioFormNotFoundException>();

        // 4. Unlocked form with contradicting caller SiteCode/SubjectCode/EnrollmentId throws FolioScopeMismatchException.
        Func<Task> mismatchSite = () => eSource.AttestSourceAsync(
            CoordinatorCaller(tenantKey),
            new FolioESourceAttestationRequest(
                tenantKey,
                studyKey,
                formId,
                "EHR-FHIR-R4",
                "OBS-MISMATCH-001",
                "{\"bp\":120}",
                "Dr. Investigator",
                "Attest wrong site",
                SiteCode: "SITE-OTHER"),
            ct);
        await mismatchSite.Should().ThrowAsync<FolioScopeMismatchException>();

        Func<Task> mismatchSubject = () => eSource.AttestSourceAsync(
            CoordinatorCaller(tenantKey),
            new FolioESourceAttestationRequest(
                tenantKey,
                studyKey,
                formId,
                "EHR-FHIR-R4",
                "OBS-MISMATCH-002",
                "{\"bp\":120}",
                "Dr. Investigator",
                "Attest wrong subject",
                SubjectCode: "SUBJ-OTHER"),
            ct);
        await mismatchSubject.Should().ThrowAsync<FolioScopeMismatchException>();

        Func<Task> mismatchEnrollment = () => eSource.AttestSourceAsync(
            CoordinatorCaller(tenantKey),
            new FolioESourceAttestationRequest(
                tenantKey,
                studyKey,
                formId,
                "EHR-FHIR-R4",
                "OBS-MISMATCH-003",
                "{\"bp\":120}",
                "Dr. Investigator",
                "Attest wrong enrollment",
                EnrollmentId: Guid.CreateVersion7()),
            ct);
        await mismatchEnrollment.Should().ThrowAsync<FolioScopeMismatchException>();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task GxPClinicalScopeLockedExceptionHandler_MapsExceptionToHttp423LockedProblemDetails()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var handler = new GxPClinicalScopeLockedExceptionHandler();
        var httpContext = new DefaultHttpContext();
        httpContext.Response.Body = new System.IO.MemoryStream();

        bool handled = await handler.TryHandleAsync(
            httpContext,
            new GxPClinicalScopeLockedException("Clinical scope is locked."),
            ct);

        handled.Should().BeTrue();
        httpContext.Response.StatusCode.Should().Be(StatusCodes.Status423Locked);
        httpContext.Response.Body.Position = 0;
        using var reader = new System.IO.StreamReader(httpContext.Response.Body);
        string body = await reader.ReadToEndAsync(ct);
        body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);

        bool ignored = await handler.TryHandleAsync(
            new DefaultHttpContext(),
            new InvalidOperationException("Not a lock exception"),
            ct);
        ignored.Should().BeFalse();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task SynonymImportService_ThrowsGxPClinicalScopeLockedException_WhenStudyIsLocked()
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

        var writeLock = new RecordingWriteLock { Writable = false };
        var service = new SynonymImportService(db, clock, audit, writeLock);
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        byte[] csv = System.Text.Encoding.UTF8.GetBytes(
            "verbatim_text,dictionary_type,dictionary_version,target_code,target_term,target_level\n" +
            "Headache,MEDDRA,27.0,10019211,Headache,PT\n");

        Func<Task> importCall = () => service.ImportSynonymRulesAsync(
            CoordinatorCaller(tenantKey),
            csv,
            "synonyms.csv",
            "STUDY",
            "STUDY-LOCKED-01",
            "Import post-lock",
            ct);

        await importCall.Should().ThrowAsync<GxPClinicalScopeLockedException>();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task FolioESourceService_AcceptsCanonicalSiteCodeStudySiteGuidSiteGuidAndNodeRef_RejectsOtherSiteGuids()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync(ct);
        DbContextOptions<FolioDbContext> options = new DbContextOptionsBuilder<FolioDbContext>().UseSqlite(conn).Options;
        using var db = new FolioDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 15, 11, 30, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        using ServiceProvider sp = services.BuildServiceProvider();

        IGxPMerkleAuditService<FolioDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<FolioDbContext>>();
        IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        Guid formId = Guid.CreateVersion7();
        Guid enrollmentId = Guid.CreateVersion7();
        Guid studySiteId = Guid.CreateVersion7();
        Guid siteId = Guid.CreateVersion7();

        var canonicalScope = new ClinicalFormScope(
            formId,
            tenantKey.Value,
            studyKey.Value,
            enrollmentId,
            "SITE-01",
            "SUBJ-001",
            StudySiteId: studySiteId,
            SiteId: siteId);
        var eSource = new FolioESourceService(
            db,
            clock,
            audit,
            signatures,
            scopeGuard: null,
            writeLock: new RecordingWriteLock { Writable = true },
            formScopeResolver: new StubFormScopeResolver(canonicalScope));

        string[] validSiteIdentifiers =
        [
            "site-01",
            studySiteId.ToString("D"),
            siteId.ToString("D"),
            $"study_site:{studySiteId:D}",
        ];

        for (int i = 0; i < validSiteIdentifiers.Length; i++)
        {
            FolioESourceSummary summary = await eSource.AttestSourceAsync(
                CoordinatorCaller(tenantKey),
                new FolioESourceAttestationRequest(
                    tenantKey,
                    studyKey,
                    formId,
                    "EHR-FHIR-R4",
                    $"OBS-VALID-SITE-{i}",
                    "{\"bp\":120}",
                    "Dr. Investigator",
                    "Attest with canonical site identifier",
                    SiteCode: validSiteIdentifiers[i]),
                ct);
            summary.FormId.Should().Be(formId);
        }

        Func<Task> wrongGuid = () => eSource.AttestSourceAsync(
            CoordinatorCaller(tenantKey),
            new FolioESourceAttestationRequest(
                tenantKey,
                studyKey,
                formId,
                "EHR-FHIR-R4",
                "OBS-WRONG-GUID",
                "{\"bp\":120}",
                "Dr. Investigator",
                "Attest with unrelated site GUID",
                SiteCode: Guid.CreateVersion7().ToString("D")),
            ct);
        await wrongGuid.Should().ThrowAsync<FolioScopeMismatchException>();
    }

    private sealed class StubFormScopeResolver(ClinicalFormScope scope) : IClinicalFormScopeResolver
    {
        public Task<ClinicalFormScope?> ResolveAsync(TenantId tenantId, Guid formId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ClinicalFormScope?>(
                tenantId.Value == scope.TenantId && formId == scope.FormId ? scope : null);
    }
}
