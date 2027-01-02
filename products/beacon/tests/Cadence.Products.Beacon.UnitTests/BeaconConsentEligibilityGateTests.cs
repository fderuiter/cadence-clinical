using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Epro;
using Cadence.Products.Beacon.OfflineSync;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;
using Cadence.Products.Beacon.Subjects;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

/// <summary>
/// Verifies durable consent &amp; eligibility persistence across fresh <see cref="BeaconDbContext"/>
/// instances, preservation of signed consent evidence on withdrawal, zero-prior-consent withdrawal,
/// and bidirectional synchronization between <see cref="BeaconSubjectService"/> and the transactional
/// ePRO / offline replay eligibility gate.
/// </summary>
public sealed class BeaconConsentEligibilityGateTests
{
    private const string SampleDigestV1 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // # pragma: allowlist secret

    private static readonly DateTimeOffset FixedNow = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey =
        new Dictionary<string, string>(StringComparer.Ordinal) { ["q1"] = "yes" };

    private static readonly IOptions<BeaconComprehensionOptions> TestComprehensionOptions =
        Options.Create(new BeaconComprehensionOptions { KeyBase64 = TestSecurityContext.BeaconComprehensionKeyBase64 });

    [Fact]
    public async Task WithdrawConsentAsync_WithZeroPriorConsentRecords_PersistsAcrossFreshContexts_AndBlocksEproQuarantineAndOfflineReplay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync(ct);
        await using (BeaconDbContext initDb = CreateSqliteDb(sqlite))
        {
            await initDb.Database.EnsureCreatedAsync(ct);
        }

        using ServiceProvider sp = CreateGxPServiceProvider(out FakeGxPClock clock);
        var replayCache = new ReplayCache(new FakeClock(FixedNow));

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();
        GxPCallerContext participant = ParticipantCaller(tenantId, studyId, participantId);

        // 1. Withdraw with ZERO prior beacon_consent_records.
        await using (BeaconDbContext db1 = CreateSqliteDb(sqlite))
        {
            BeaconConsentService consent1 = CreateConsentService(db1, sp, clock, replayCache);
            ParticipantEligibilityStatus withdrawal = await consent1.WithdrawConsentAsync(
                participant, tenantId, studyId, participantId, "Participant withdrew before signing ICF", ct);
            withdrawal.IsWithdrawn.Should().BeTrue();
            withdrawal.PriorSignedEvidenceCount.Should().Be(0);
        }

        // 2. Open brand-new DbContext & services (simulating process restart / fresh DI scope).
        await using BeaconDbContext db2 = CreateSqliteDb(sqlite);
        BeaconConsentService consent2 = CreateConsentService(db2, sp, clock, replayCache);
        var epro2 = new BeaconEproIngestionService(db2, clock, sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>(), AlwaysWritableClinicalLock.Instance);
        var offline2 = new BeaconOfflineReplayService(db2, clock, sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>(), AlwaysWritableClinicalLock.Instance);

        ParticipantEligibilityStatus status = await consent2.GetEligibilityStatusAsync(tenantId, studyId, participantId, ct);
        status.IsWithdrawn.Should().BeTrue();
        status.HasActiveConsent.Should().BeFalse();

        // Valid ePRO payload must be denied with 403 BEACON.CONSENT_WITHDRAWN and 0 rows persisted.
        BeaconEproIngestionResult eproResult = await epro2.IngestSubmissionAsync(
            participant,
            tenantId,
            studyId,
            new BeaconEproSubmissionRequest(
                participantId, "DIARY-01", "idem-valid-1", "v1.0", FixedNow, "{\"pain_score\":3}"),
            ct);
        eproResult.Accepted.Should().BeFalse();
        eproResult.StatusCode.Should().Be(403);
        eproResult.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");

        // Invalid/quarantinable ePRO payload from withdrawn participant must STILL be denied with 0 quarantine rows.
        BeaconEproIngestionResult quarantineAttempt = await epro2.IngestSubmissionAsync(
            participant,
            tenantId,
            studyId,
            new BeaconEproSubmissionRequest(
                participantId, "DIARY-01", "idem-invalid-1", "v1.0", FixedNow, "{\"pain_score\":999}",
                ValidationErrors: ["pain_score out of range"]),
            ct);
        quarantineAttempt.Accepted.Should().BeFalse();
        quarantineAttempt.StatusCode.Should().Be(403);
        quarantineAttempt.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");

        (await db2.EproSubmissions.CountAsync(ct)).Should().Be(0);
        (await db2.EproQuarantinedSubmissions.CountAsync(ct)).Should().Be(0);

        // Offline replay must also be denied with BEACON.CONSENT_WITHDRAWN and 0 receipt rows.
        OfflineSubmissionResult offlineResult = await offline2.ProcessOfflineSubmissionAsync(
            participant,
            tenantId,
            studyId,
            new OfflineSubmissionEnvelope("op-1", "v1.0", participantId, FixedNow, SampleDigestV1, "en-US"),
            ct);
        offlineResult.Accepted.Should().BeFalse();
        offlineResult.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");
        (await db2.OfflineSubmissionReceipts.CountAsync(ct)).Should().Be(0);
    }

    [Fact]
    public async Task WithdrawConsentAsync_PreservesPriorSignedEvidenceColumnsIntact()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync(ct);
        await using (BeaconDbContext initDb = CreateSqliteDb(sqlite))
        {
            await initDb.Database.EnsureCreatedAsync(ct);
        }

        using ServiceProvider sp = CreateGxPServiceProvider(out FakeGxPClock clock);
        var replayCache = new ReplayCache(new FakeClock(FixedNow));

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();
        GxPCallerContext staff = StaffCaller(tenantId);
        GxPCallerContext participant = ParticipantCaller(tenantId, studyId, participantId);

        string originalSigReceiptId;
        string originalAuditHash;

        await using (BeaconDbContext db1 = CreateSqliteDb(sqlite))
        {
            BeaconConsentService consent = CreateConsentService(db1, sp, clock, replayCache);
            ParticipantConsentCaptureOutcome captured = await CaptureValidConsentAsync(
                consent, staff, participant, tenantId, studyId, siteId, participantId, "v1.0", ct);
            captured.Succeeded.Should().BeTrue();
            originalSigReceiptId = captured.Confirmation!.SignatureReceiptId;
            originalAuditHash = captured.Confirmation.AuditBlockHash;

            ParticipantEligibilityStatus withdrawal = await consent.WithdrawConsentAsync(
                participant, tenantId, studyId, participantId, "Participant withdrew consent", ct);
            withdrawal.IsWithdrawn.Should().BeTrue();
            withdrawal.PriorSignedEvidenceCount.Should().Be(1);
        }

        await using BeaconDbContext db2 = CreateSqliteDb(sqlite);
        BeaconConsentRecord preserved = (await db2.ConsentRecords.AsNoTracking().ToListAsync(ct))
            .Should().ContainSingle().Subject;
        preserved.Status.Should().Be("Withdrawn");
        preserved.SignatureReceiptId.Should().Be(originalSigReceiptId);
        preserved.DocumentDigestSha256.Should().Be(SampleDigestV1);
        preserved.AuditBlockHash.Should().Be(originalAuditHash);
    }

    [Fact]
    public async Task StaffSubjectReconsentAndWithdrawal_ImmediatelyBlockEproAndOfflineReplay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync(ct);
        await using (BeaconDbContext initDb = CreateSqliteDb(sqlite))
        {
            await initDb.Database.EnsureCreatedAsync(ct);
        }

        using ServiceProvider sp = CreateGxPServiceProvider(out FakeGxPClock clock);
        var replayCache = new ReplayCache(new FakeClock(FixedNow));
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        const string studyCode = "STUDY-SYNC-01";
        const string siteCode = "SITE-SYNC-01";
        ClinicalStudyId studyId = BeaconSubjectService.ToKernelStudyId(studyCode);
        ClinicalSiteId siteId = BeaconSubjectService.ToKernelSiteId(siteCode);
        GxPCallerContext staff = StaffCaller(tenantId);

        byte[] key = RandomNumberGenerator.GetBytes(32);
        var keyProvider = new HkdfDemographicsKeyProvider(
            Options.Create(new DemographicsEncryptionOptions { KeyBase64 = Convert.ToBase64String(key) }));
        var encryptor = new AesGcmDemographicsEncryptionService(keyProvider);

        await using BeaconDbContext db = CreateSqliteDb(sqlite);
        var subjectService = new BeaconSubjectService(db, clock, audit, encryptor, AlwaysWritableClinicalLock.Instance);
        var created = await subjectService.CreateAsync(
            staff,
            new SubjectCreateRequest(
                "SUBJ-SYNC-001",
                studyCode,
                siteCode,
                IcfSigned: true,
                IcfSignedDate: FixedNow,
                ProtocolVersion: new ProtocolVersionPayload(studyCode, "v1.0", 1)),
            "Initial enrollment",
            ct);
        created.IsSuccess.Should().BeTrue(created.Error?.ToString() ?? "CreateAsync should succeed");
        var subjectId = new BeaconSubjectId(created.Value!.Id);
        ClinicalParticipantId participantId = subjectId.AsParticipantId();

        GxPCallerContext participant = ParticipantCaller(tenantId, studyId, participantId);
        BeaconConsentService consent = CreateConsentService(db, sp, clock, replayCache);
        ParticipantConsentCaptureOutcome captured = await CaptureValidConsentAsync(
            consent, staff, participant, tenantId, studyId, siteId, participantId, "v1.0", ct);
        captured.Succeeded.Should().BeTrue();

        // 1. Staff triggers amendment re-consent (IcfSigned: false) -> must block ePRO & offline replay with 409 BEACON.RECONSENT_REQUIRED.
        var reconsent = await subjectService.ReconsentAmendmentAsync(
            staff,
            new SubjectReconsentRequest("SUBJ-SYNC-001", studyCode, "v2.0", VersionIndex: 2, IcfSigned: false),
            "Protocol amendment v2.0 requires re-consent",
            ct);
        reconsent.IsSuccess.Should().BeTrue(reconsent.Error?.ToString() ?? "ReconsentAmendmentAsync should succeed");

        var epro = new BeaconEproIngestionService(db, clock, audit, AlwaysWritableClinicalLock.Instance);
        var offline = new BeaconOfflineReplayService(db, clock, audit, AlwaysWritableClinicalLock.Instance);

        BeaconEproIngestionResult reconsentBlocked = await epro.IngestSubmissionAsync(
            participant,
            tenantId,
            studyId,
            new BeaconEproSubmissionRequest(
                participantId, "DIARY-01", "idem-reconsent-1", "v1.0", FixedNow, "{\"pain_score\":2}"),
            ct);
        reconsentBlocked.Accepted.Should().BeFalse();
        reconsentBlocked.StatusCode.Should().Be(409);
        reconsentBlocked.DenialCode.Should().Be("BEACON.RECONSENT_REQUIRED");

        OfflineSubmissionResult offlineReconsentBlocked = await offline.ProcessOfflineSubmissionAsync(
            participant,
            tenantId,
            studyId,
            new OfflineSubmissionEnvelope("op-reconsent-1", "v1.0", participantId, FixedNow, SampleDigestV1, "en-US"),
            ct);
        offlineReconsentBlocked.Accepted.Should().BeFalse();
        offlineReconsentBlocked.DenialCode.Should().Be("BEACON.RECONSENT_REQUIRED");

        // 2. Staff transitions subject to Withdrawn -> must immediately block ePRO (including invalid/quarantinable payloads) & offline replay with 403 BEACON.CONSENT_WITHDRAWN.
        var withdrawn = await subjectService.AdvanceStateAsync(
            staff,
            subjectId.Value.ToString("D"),
            new SubjectStateUpdateRequest("WITHDRAWN", null),
            "Participant requested full clinical study withdrawal at clinic visit.",
            ct);
        withdrawn.IsSuccess.Should().BeTrue(withdrawn.Error?.ToString() ?? "AdvanceStateAsync should succeed");

        BeaconEproIngestionResult withdrawnBlocked = await epro.IngestSubmissionAsync(
            participant,
            tenantId,
            studyId,
            new BeaconEproSubmissionRequest(
                participantId, "DIARY-01", "idem-withdrawn-invalid-1", "v1.0", FixedNow, "{\"pain_score\":999}",
                ValidationErrors: ["pain_score out of range"]),
            ct);
        withdrawnBlocked.Accepted.Should().BeFalse();
        withdrawnBlocked.StatusCode.Should().Be(403);
        withdrawnBlocked.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");

        (await db.EproSubmissions.CountAsync(ct)).Should().Be(0);
        (await db.EproQuarantinedSubmissions.CountAsync(ct)).Should().Be(0);

        OfflineSubmissionResult offlineWithdrawnBlocked = await offline.ProcessOfflineSubmissionAsync(
            participant,
            tenantId,
            studyId,
            new OfflineSubmissionEnvelope("op-withdrawn-1", "v1.0", participantId, FixedNow, SampleDigestV1, "en-US"),
            ct);
        offlineWithdrawnBlocked.Accepted.Should().BeFalse();
        offlineWithdrawnBlocked.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");
    }

    private static BeaconDbContext CreateSqliteDb(SqliteConnection connection)
    {
        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseSqlite(connection)
            .UseInternalServiceProvider(TestEfServiceProviders.Sqlite)
            .AddInterceptors(new GxPAuditInterceptor(() => "beacon-gate-test", new FakeClock(FixedNow)))
            .Options;
        return new BeaconDbContext(options);
    }

    private static ServiceProvider CreateGxPServiceProvider(out FakeGxPClock clock)
    {
        clock = new FakeGxPClock(FixedNow);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        return services.BuildServiceProvider();
    }

    private static BeaconConsentService CreateConsentService(
        BeaconDbContext db,
        IServiceProvider sp,
        IGxPClock clock,
        ISigTokenUseStore replayCache) =>
        new(
            db,
            clock,
            sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>(),
            sp.GetRequiredService<IGxPESignatureService>(),
            new SigTokenUseStoreGxPAdapter(replayCache),
            new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions),
            TestComprehensionOptions,
            AlwaysWritableClinicalLock.Instance);

    private static async Task<ParticipantConsentCaptureOutcome> CaptureValidConsentAsync(
        BeaconConsentService consent,
        GxPCallerContext staff,
        GxPCallerContext participant,
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        ClinicalSiteId siteId,
        ClinicalParticipantId participantId,
        string revision,
        CancellationToken ct)
    {
        await consent.PinTemplateAsync(
            staff, tenantId, studyId,
            new ConsentTemplateSummary("ICF-MAIN", revision, "en-US", "P-1.0", SampleDigestV1, 80, false, FixedNow, DefaultAnswerKey),
            ct);

        ParticipantComprehensionAttemptOutcome attempt = await consent.SubmitComprehensionAttemptAsync(
            participant,
            new ParticipantComprehensionAttemptRequest(tenantId, studyId, participantId, "ICF-MAIN", revision, "en-US", SampleDigestV1, DefaultAnswerKey),
            ct);
        attempt.Passed.Should().BeTrue();

        string livenessToken = BiometricLivenessTokenService.IssueToken(
            subjectPseudonym: participantId.ToString(),
            antiSpoofScore: 0.96m,
            isLive: true,
            mode: BiometricLivenessTokenService.CameraMode,
            secret: TestSecurityContext.BiometricLivenessKeyBytes,
            now: FixedNow,
            tenantId: tenantId.ToString(),
            issuerId: participantId.ToString(),
            studyId: studyId.ToString(),
            siteId: siteId.ToString());

        return await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantId, studyId, siteId, participantId,
                "ICF-MAIN", revision, "en-US", attempt.AttestationToken!, livenessToken, "I voluntarily consent", SampleDigestV1),
            ct);
    }

    private static GxPCallerContext StaffCaller(ClinicalTenantId tenantId) =>
        new(
            "crc-gate-test",
            tenantId,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null,
            DisplayName: "CRC Gate Test");

    private static GxPCallerContext ParticipantCaller(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        ClinicalParticipantId participantId) =>
        new(
            participantId.ToString(),
            tenantId,
            new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.ToString()], StringComparer.OrdinalIgnoreCase),
            IsParticipant: true,
            ParticipantSubject: participantId.ToString(),
            DisplayName: "Gate Test Participant");
}
