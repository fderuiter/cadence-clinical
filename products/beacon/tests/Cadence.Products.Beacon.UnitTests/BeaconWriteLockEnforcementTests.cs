using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Epro;
using Cadence.Products.Beacon.OfflineSync;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

/// <summary>
/// Verifies CAD-3281 post-lock write refusal (<c>423 Locked</c> / <see cref="GxPClinicalScopeLockedException"/>)
/// with zero persisted mutations across Beacon ePRO ingestion, offline replay, and eConsent write paths,
/// plus canonical HTTP 423 mapping in <see cref="DomainErrorHttpMapping"/>.
/// </summary>
public sealed class BeaconWriteLockEnforcementTests
{
    private static readonly DateTimeOffset FixedNow = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
    private const string SampleDigestV1 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // # pragma: allowlist secret
    private static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey =
        new Dictionary<string, string>(StringComparer.Ordinal) { ["q1"] = "yes" };

    [Fact]
    public async Task EproIngestion_WhenScopeIsLocked_ThrowsScopeLockedAndPersistsZeroMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BeaconDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<BeaconDbContext> audit, _, _) = CreateHarness();
        await using (db)
        {
            var epro = new BeaconEproIngestionService(db, clock, audit, new AlwaysLockedClinicalWriteLock());
            ClinicalTenantId tenantId = ClinicalTenantId.New();
            ClinicalStudyId studyId = ClinicalStudyId.New();
            ClinicalParticipantId participantId = ClinicalParticipantId.New();
            GxPCallerContext participant = ParticipantCaller(tenantId, studyId, participantId);

            Func<Task> act = () => epro.IngestSubmissionAsync(
                participant,
                tenantId,
                studyId,
                new BeaconEproSubmissionRequest(participantId, "DIARY-01", "idem-lock-1", "v1.0", FixedNow, "{\"pain\":4}"),
                ct);

            await act.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            (await db.EproSubmissions.CountAsync(ct)).Should().Be(0);
            (await db.EproQuarantinedSubmissions.CountAsync(ct)).Should().Be(0);
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task OfflineReplay_WhenScopeIsLocked_ThrowsScopeLockedAndPersistsZeroMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BeaconDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<BeaconDbContext> audit, _, _) = CreateHarness();
        await using (db)
        {
            var offline = new BeaconOfflineReplayService(db, clock, audit, new AlwaysLockedClinicalWriteLock());
            ClinicalTenantId tenantId = ClinicalTenantId.New();
            ClinicalStudyId studyId = ClinicalStudyId.New();
            ClinicalParticipantId participantId = ClinicalParticipantId.New();
            GxPCallerContext participant = ParticipantCaller(tenantId, studyId, participantId);

            Func<Task> act = () => offline.ProcessOfflineSubmissionAsync(
                participant,
                tenantId,
                studyId,
                new OfflineSubmissionEnvelope("op-lock-1", "v1.0", participantId, FixedNow, SampleDigestV1, "en-US"),
                ct);

            await act.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            (await db.OfflineSubmissionReceipts.CountAsync(ct)).Should().Be(0);
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task ConsentPinTemplateAndSubmitConsent_WhenScopeIsLocked_ThrowScopeLockedAndPersistZeroMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BeaconDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<BeaconDbContext> audit, ServiceProvider sp, ReplayCache replay) = CreateHarness();
        await using (db)
        using (sp)
        {
            var toggleLock = new ToggleableClinicalWriteLock { IsWritable = false };
            var consent = new BeaconConsentService(
                db,
                clock,
                audit,
                sp.GetRequiredService<IGxPESignatureService>(),
                new SigTokenUseStoreGxPAdapter(replay),
                new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions),
                Options.Create(new BeaconComprehensionOptions { KeyBase64 = TestSecurityContext.BeaconComprehensionKeyBase64 }),
                toggleLock);

            ClinicalTenantId tenantId = ClinicalTenantId.New();
            ClinicalStudyId studyId = ClinicalStudyId.New();
            ClinicalSiteId siteId = ClinicalSiteId.New();
            ClinicalParticipantId participantId = ClinicalParticipantId.New();
            GxPCallerContext staff = StaffCaller(tenantId);
            GxPCallerContext participant = ParticipantCaller(tenantId, studyId, participantId);

            var template = new ConsentTemplateSummary(
                "ICF-LOCK", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, FixedNow, DefaultAnswerKey);

            // 1. PinTemplateAsync refuses while locked with zero rows/audit written.
            Func<Task> pinAct = () => consent.PinTemplateAsync(staff, tenantId, studyId, template, ct);
            await pinAct.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            (await db.ConsentTemplates.CountAsync(ct)).Should().Be(0);
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Should().BeEmpty();

            // 2. Unlock to pin template & pass comprehension, then lock before SubmitConsentAsync.
            toggleLock.IsWritable = true;
            await consent.PinTemplateAsync(staff, tenantId, studyId, template, ct);
            int auditCountAfterPin = (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Count;

            ParticipantComprehensionAttemptOutcome attempt = await consent.SubmitComprehensionAttemptAsync(
                participant,
                new ParticipantComprehensionAttemptRequest(tenantId, studyId, participantId, "ICF-LOCK", "v1.0", "en-US", SampleDigestV1, DefaultAnswerKey),
                ct);
            attempt.Passed.Should().BeTrue();
            int auditCountBeforeLockedSubmit = (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Count;

            string livenessToken = BiometricLivenessTokenService.IssueToken(
                subjectPseudonym: participantId.ToString(),
                antiSpoofScore: 0.97m,
                isLive: true,
                mode: BiometricLivenessTokenService.CameraMode,
                secret: TestSecurityContext.BiometricLivenessKeyBytes,
                now: FixedNow,
                tenantId: tenantId.ToString(),
                issuerId: participantId.ToString(),
                studyId: studyId.ToString(),
                siteId: siteId.ToString());

            toggleLock.IsWritable = false;
            Func<Task> submitAct = () => consent.SubmitConsentAsync(
                participant,
                new ParticipantConsentSubmissionRequest(
                    tenantId, studyId, siteId, participantId,
                    "ICF-LOCK", "v1.0", "en-US", attempt.AttestationToken!, livenessToken, "I consent", SampleDigestV1),
                ct);

            await submitAct.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            (await db.ConsentRecords.CountAsync(ct)).Should().Be(0);
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Count.Should().Be(auditCountBeforeLockedSubmit);
            auditCountAfterPin.Should().BeGreaterThan(0);
        }
    }

    [Fact]
    public async Task BeaconWritePaths_ResolveCanonicalSubjectEnrollmentAndSiteScopeForLockChecks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BeaconDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<BeaconDbContext> audit, ServiceProvider sp, ReplayCache replay) = CreateHarness();
        await using (db)
        using (sp)
        {
            ClinicalTenantId tenantId = ClinicalTenantId.New();
            ClinicalStudyId studyId = ClinicalStudyId.New();
            ClinicalSiteId siteId = ClinicalSiteId.New();
            Guid kernelEnrollmentId = Guid.CreateVersion7();
            var subjectId = BeaconSubjectId.New();
            ClinicalParticipantId participantId = subjectId.AsParticipantId();

            ClinicalSubject subject = ClinicalSubject.Create(
                tenantId,
                new BeaconSubjectCode("SUBJ-LOCK-001"),
                new BeaconStudyCode(studyId.ToString()),
                new BeaconSiteCode(siteId.ToString()),
                enrollmentIndex: 1,
                encryptedDemographics: null,
                stratFactors: null,
                kernelEnrollmentId: kernelEnrollmentId,
                id: subjectId);
            db.ClinicalSubjects.Add(subject);
            await db.SaveChangesAsync(ct);

            var recordingLock = new RecordingClinicalWriteLock { Allow = false };
            GxPCallerContext participant = ParticipantCaller(tenantId, studyId, participantId);

            var epro = new BeaconEproIngestionService(db, clock, audit, recordingLock);
            await FluentActions.Awaiting(() => epro.IngestSubmissionAsync(
                participant,
                tenantId,
                studyId,
                new BeaconEproSubmissionRequest(participantId, "DIARY-01", "idem-scope-1", "v1.0", FixedNow, "{\"pain\":3}"),
                ct)).Should().ThrowAsync<GxPClinicalScopeLockedException>();

            var offline = new BeaconOfflineReplayService(db, clock, audit, recordingLock);
            await FluentActions.Awaiting(() => offline.ProcessOfflineSubmissionAsync(
                participant,
                tenantId,
                studyId,
                new OfflineSubmissionEnvelope("op-scope-1", "v1.0", participantId, FixedNow, SampleDigestV1, "en-US"),
                ct)).Should().ThrowAsync<GxPClinicalScopeLockedException>();

            var consent = new BeaconConsentService(
                db,
                clock,
                audit,
                sp.GetRequiredService<IGxPESignatureService>(),
                new SigTokenUseStoreGxPAdapter(replay),
                new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions),
                Options.Create(new BeaconComprehensionOptions { KeyBase64 = TestSecurityContext.BeaconComprehensionKeyBase64 }),
                recordingLock);
            await FluentActions.Awaiting(() => consent.SubmitConsentAsync(
                participant,
                new ParticipantConsentSubmissionRequest(
                    tenantId, studyId, siteId, participantId,
                    "ICF-LOCK", "v1.0", "en-US", "comp-token", "live-token", "I consent", SampleDigestV1),
                ct)).Should().ThrowAsync<GxPClinicalScopeLockedException>();

            recordingLock.Calls.Should().HaveCount(3);
            foreach ((string StudyCode, string? SiteCode, string? SubjectCode, Guid? EnrollmentId) call in recordingLock.Calls)
            {
                call.StudyCode.Should().Be(studyId.ToString());
                call.SiteCode.Should().Be(siteId.ToString());
                call.SubjectCode.Should().Be("SUBJ-LOCK-001");
                call.EnrollmentId.Should().Be(kernelEnrollmentId);
            }
        }
    }

    [Fact]
    public async Task EproIngestion_WhenSubjectExistsOnlyInAnotherStudy_FallsThroughToParticipantEnrollmentAndRejectsStudyXLock()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BeaconDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<BeaconDbContext> audit, _, _) = CreateHarness();
        await using (db)
        {
            ClinicalTenantId tenantId = ClinicalTenantId.New();
            ClinicalStudyId studyX = ClinicalStudyId.New();
            var subjectId = BeaconSubjectId.New();
            ClinicalParticipantId participantId = subjectId.AsParticipantId();
            Guid studyYEnrollmentId = Guid.CreateVersion7();

            // Seed a single Beacon subject in Study Y with a non-GUID study code that does NOT map to studyX.
            ClinicalSubject studyYSubject = ClinicalSubject.Create(
                tenantId,
                new BeaconSubjectCode("SUBJ-STUDY-Y-001"),
                new BeaconStudyCode("STUDY-Y-NON-GUID"),
                new BeaconSiteCode("SITE-Y-01"),
                enrollmentIndex: 1,
                encryptedDemographics: null,
                stratFactors: null,
                kernelEnrollmentId: studyYEnrollmentId,
                id: subjectId);
            db.ClinicalSubjects.Add(studyYSubject);
            await db.SaveChangesAsync(ct);

            // Only lock (studyX, enrollmentId == participantId.Value). If Study Y's subject were wrongly reused,
            // studyYEnrollmentId would be passed instead and this write would slip through.
            var scopedLock = new ScopedEnrollmentWriteLock(studyX.ToString(), participantId.Value);
            var epro = new BeaconEproIngestionService(db, clock, audit, scopedLock);
            GxPCallerContext participant = ParticipantCaller(tenantId, studyX, participantId);

            Func<Task> act = () => epro.IngestSubmissionAsync(
                participant,
                tenantId,
                studyX,
                new BeaconEproSubmissionRequest(participantId, "DIARY-X", "idem-cross-study-1", "v1.0", FixedNow, "{\"pain\":5}"),
                ct);

            await act.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            scopedLock.Calls.Should().ContainSingle();
            (string StudyCode, string? SiteCode, string? SubjectCode, Guid? EnrollmentId) call = scopedLock.Calls[0];
            call.StudyCode.Should().Be(studyX.ToString());
            call.SiteCode.Should().BeNull();
            call.SubjectCode.Should().BeNull();
            call.EnrollmentId.Should().Be(participantId.Value);
            (await db.EproSubmissions.CountAsync(ct)).Should().Be(0);
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task SubmitConsent_WhenLockedBetweenPreCheckAndTransaction_ThrowsScopeLockedAndPersistsZeroRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (BeaconDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<BeaconDbContext> audit, ServiceProvider sp, ReplayCache replay) = CreateHarness();
        await using (db)
        using (sp)
        {
            var scriptedLock = new ScriptedClinicalWriteLock([true, true, false]);
            var consent = new BeaconConsentService(
                db,
                clock,
                audit,
                sp.GetRequiredService<IGxPESignatureService>(),
                new SigTokenUseStoreGxPAdapter(replay),
                new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions),
                Options.Create(new BeaconComprehensionOptions { KeyBase64 = TestSecurityContext.BeaconComprehensionKeyBase64 }),
                scriptedLock);

            ClinicalTenantId tenantId = ClinicalTenantId.New();
            ClinicalStudyId studyId = ClinicalStudyId.New();
            ClinicalSiteId siteId = ClinicalSiteId.New();
            ClinicalParticipantId participantId = ClinicalParticipantId.New();
            GxPCallerContext staff = StaffCaller(tenantId);
            GxPCallerContext participant = ParticipantCaller(tenantId, studyId, participantId);

            var template = new ConsentTemplateSummary(
                "ICF-RACE", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, FixedNow, DefaultAnswerKey);
            await consent.PinTemplateAsync(staff, tenantId, studyId, template, ct); // call 1 -> true

            ParticipantComprehensionAttemptOutcome attempt = await consent.SubmitComprehensionAttemptAsync(
                participant,
                new ParticipantComprehensionAttemptRequest(tenantId, studyId, participantId, "ICF-RACE", "v1.0", "en-US", SampleDigestV1, DefaultAnswerKey),
                ct);
            attempt.Passed.Should().BeTrue();
            int auditCountBeforeSubmit = (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Count;

            string livenessToken = BiometricLivenessTokenService.IssueToken(
                subjectPseudonym: participantId.ToString(),
                antiSpoofScore: 0.97m,
                isLive: true,
                mode: BiometricLivenessTokenService.CameraMode,
                secret: TestSecurityContext.BiometricLivenessKeyBytes,
                now: FixedNow,
                tenantId: tenantId.ToString(),
                issuerId: participantId.ToString(),
                studyId: studyId.ToString(),
                siteId: siteId.ToString());

            // SubmitConsentAsync: pre-check (call 2 -> true), in-transaction check (call 3 -> false -> 423).
            Func<Task> submitAct = () => consent.SubmitConsentAsync(
                participant,
                new ParticipantConsentSubmissionRequest(
                    tenantId, studyId, siteId, participantId,
                    "ICF-RACE", "v1.0", "en-US", attempt.AttestationToken!, livenessToken, "I consent", SampleDigestV1),
                ct);

            await submitAct.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            scriptedLock.Calls.Should().Be(3);
            (await db.ConsentRecords.CountAsync(ct)).Should().Be(0);
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Count.Should().Be(auditCountBeforeSubmit);
        }
    }

    [Theory]
    [InlineData("KERNEL_LOCK_ACTIVE")]
    [InlineData("KERNEL_SCOPE_LOCKED")]
    public void DomainErrorHttpMapping_MapsKernelLockCodesTo423Locked(string errorCode)
    {
        DomainError error = DomainError.Conflict(errorCode, "Clinical scope is locked.");
        DomainErrorHttpMapping.GetStatusCode(error).Should().Be(StatusCodes.Status423Locked);
        error.ToProblemResult().StatusCode.Should().Be(StatusCodes.Status423Locked);
    }

    private static (BeaconDbContext Db, FakeGxPClock Clock, IGxPMerkleAuditService<BeaconDbContext> Audit, ServiceProvider Services, ReplayCache Replay) CreateHarness()
    {
        var clock = new FakeGxPClock(FixedNow);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseInMemoryDatabase($"beacon-lock-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return (new BeaconDbContext(options), clock, sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>(), sp, new ReplayCache(new FakeClock(FixedNow)));
    }

    private static GxPCallerContext StaffCaller(ClinicalTenantId tenantId) =>
        new(
            "crc-lock-test",
            tenantId,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null,
            DisplayName: "CRC Lock Test");

    private static GxPCallerContext ParticipantCaller(ClinicalTenantId tenantId, ClinicalStudyId studyId, ClinicalParticipantId participantId) =>
        new(
            participantId.ToString(),
            tenantId,
            new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.ToString()], StringComparer.OrdinalIgnoreCase),
            IsParticipant: true,
            ParticipantSubject: participantId.ToString(),
            DisplayName: "Participant Lock Test");

    private sealed class AlwaysLockedClinicalWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }

    private sealed class ToggleableClinicalWriteLock : IGxPClinicalWriteLock
    {
        public bool IsWritable { get; set; }

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(IsWritable);
    }

    private sealed class RecordingClinicalWriteLock : IGxPClinicalWriteLock
    {
        public bool Allow { get; set; }

        public List<(string StudyCode, string? SiteCode, string? SubjectCode, Guid? EnrollmentId)> Calls { get; } = [];

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            IsWritableAsync(studyCode, siteCode, subjectCode, enrollmentId: null, cancellationToken);

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, Guid? enrollmentId, CancellationToken cancellationToken)
        {
            Calls.Add((studyCode, siteCode, subjectCode, enrollmentId));
            return Task.FromResult(Allow);
        }
    }

    private sealed class ScriptedClinicalWriteLock(bool[] outcomes) : IGxPClinicalWriteLock
    {
        public int Calls { get; private set; }

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken)
        {
            int index = Calls++;
            return Task.FromResult(index < outcomes.Length && outcomes[index]);
        }
    }

    private sealed class ScopedEnrollmentWriteLock(string lockedStudyCode, Guid lockedEnrollmentId) : IGxPClinicalWriteLock
    {
        public List<(string StudyCode, string? SiteCode, string? SubjectCode, Guid? EnrollmentId)> Calls { get; } = [];

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            IsWritableAsync(studyCode, siteCode, subjectCode, enrollmentId: null, cancellationToken);

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, Guid? enrollmentId, CancellationToken cancellationToken)
        {
            Calls.Add((studyCode, siteCode, subjectCode, enrollmentId));
            bool isLocked = string.Equals(studyCode, lockedStudyCode, StringComparison.OrdinalIgnoreCase)
                && enrollmentId == lockedEnrollmentId;
            return Task.FromResult(!isLocked);
        }
    }
}
