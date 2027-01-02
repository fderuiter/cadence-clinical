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
using Cadence.Database;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.OfflineSync;
using Cadence.Products.Beacon.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

public sealed class BeaconConsentAndOfflineReplayTests
{
    private const string SampleDigestV1 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret
    private const string SampleDigestV2 = "a4f89d9e2b10a26d7c71e21b764c63286e9e4f215d2f6381014e7a83d7121289"; // pragma: allowlist secret

    private static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["q1"] = "voluntary",
        ["q2"] = "withdraw-anytime",
    };

    private static readonly IOptions<BeaconComprehensionOptions> TestComprehensionOptions =
        Options.Create(new BeaconComprehensionOptions { KeyBase64 = TestSecurityContext.BeaconComprehensionKeyBase64 });

    private sealed class RecordingSignatureService(IGxPESignatureService inner) : IGxPESignatureService
    {
        public List<GxPSignatureRequest> Requests { get; } = [];

        public GxPSignatureReceipt Sign(GxPSignatureRequest request)
        {
            Requests.Add(request);
            return inner.Sign(request);
        }

        public bool Verify(GxPSignatureReceipt receipt, string expectedRecordDigest, int expectedRevision) =>
            inner.Verify(receipt, expectedRecordDigest, expectedRevision);
    }

    private static BeaconDbContext CreateInMemoryDb(string? databaseName = null, DateTimeOffset? now = null)
    {
        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseInMemoryDatabase(databaseName ?? $"BeaconConsent_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => "beacon-test-actor", new FakeClock(now ?? new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero))))
            .Options;
        return new BeaconDbContext(options);
    }

    private static (
        BeaconConsentService Consent,
        BeaconOfflineReplayService Offline,
        FakeGxPClock Clock,
        IGxPMerkleAuditService<BeaconDbContext> Audit,
        IGxPMerkleAuditService CoreAudit,
        BeaconDbContext Db,
        RecordingSignatureService Signatures) CreateSut()
    {
        var initial = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var clock = new FakeGxPClock(initial);
        var kernelClock = new FakeClock(initial);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        BeaconDbContext db = CreateInMemoryDb(now: initial);
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();
        IGxPMerkleAuditService coreAudit = sp.GetRequiredService<IGxPMerkleAuditService>();
        var signatures = new RecordingSignatureService(sp.GetRequiredService<IGxPESignatureService>());
        var sigTokenUseStore = new ReplayCache(kernelClock);
        var consent = new BeaconConsentService(
            db,
            clock,
            audit,
            signatures,
            new SigTokenUseStoreGxPAdapter(sigTokenUseStore),
            new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions),
            TestComprehensionOptions,
            AlwaysWritableClinicalLock.Instance);
        var offline = new BeaconOfflineReplayService(db, clock, audit, AlwaysWritableClinicalLock.Instance);
        return (consent, offline, clock, audit, coreAudit, db, signatures);
    }

    private static GxPCallerContext StaffCaller(ClinicalTenantId tenantKey, string actorId = "crc-beacon-1") =>
        new(
            actorId,
            tenantKey,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null,
            DisplayName: "CRC Coordinator");

    private static GxPCallerContext ParticipantCaller(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string displayName = "Verified Participant") =>
        new(
            participantKey.ToString(),
            tenantKey,
            new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyKey.ToString()], StringComparer.OrdinalIgnoreCase),
            IsParticipant: true,
            ParticipantSubject: participantKey.ToString(),
            DisplayName: displayName);

    private static string IssueLivenessToken(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        ClinicalParticipantId participantKey,
        DateTimeOffset issuedAt,
        decimal score = 0.96m,
        byte[]? keyBytes = null) =>
        BiometricLivenessTokenService.IssueToken(
            subjectPseudonym: participantKey.ToString(),
            antiSpoofScore: score,
            isLive: true,
            mode: BiometricLivenessTokenService.CameraMode,
            secret: keyBytes ?? TestSecurityContext.BiometricLivenessKeyBytes,
            now: issuedAt,
            tenantId: tenantKey.ToString(),
            issuerId: participantKey.ToString(),
            studyId: studyKey.ToString(),
            siteId: siteKey.ToString());

    private static async Task<string> GradeComprehensionAsync(
        BeaconConsentService consent,
        GxPCallerContext participant,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string templateCode,
        string consentRevision,
        string locale,
        string documentDigest,
        CancellationToken ct)
    {
        ParticipantComprehensionAttemptOutcome outcome = await consent.SubmitComprehensionAttemptAsync(
            participant,
            new ParticipantComprehensionAttemptRequest(
                tenantKey,
                studyKey,
                participantKey,
                templateCode,
                consentRevision,
                locale,
                documentDigest,
                DefaultAnswerKey),
            ct);
        outcome.Passed.Should().BeTrue();
        outcome.AttestationToken.Should().NotBeNullOrWhiteSpace();
        return outcome.AttestationToken!;
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task ConsentCapture_ComprehensionFailThenRecovery_BindsPart11SignatureAndMerkleAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (consent, _, clock, audit, coreAudit, store, signatures) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        await consent.PinTemplateAsync(
            StaffCaller(tenantKey),
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(
                "ICF-MAIN", "v1.0", "es-ES", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow, DefaultAnswerKey),
            ct);

        // Listed templates must never expose the server-held comprehension answer key.
        IReadOnlyList<ConsentTemplateSummary> listed = await consent.ListTemplatesAsync(tenantKey, studyKey, null, ct);
        listed.Should().ContainSingle();
        listed[0].ComprehensionAnswerKey.Should().BeNull();

        GxPCallerContext participant = ParticipantCaller(tenantKey, studyKey, participantKey, "Maria Garcia");

        // Failing server-graded comprehension attempt returns remediation and records audit entry without issuing a token.
        ParticipantComprehensionAttemptOutcome failedAttempt = await consent.SubmitComprehensionAttemptAsync(
            participant,
            new ParticipantComprehensionAttemptRequest(
                tenantKey, studyKey, participantKey,
                "ICF-MAIN", "v1.0", "es-ES", SampleDigestV1,
                new Dictionary<string, string> { ["q1"] = "voluntary", ["q2"] = "wrong-answer" }),
            ct);

        failedAttempt.Passed.Should().BeFalse();
        failedAttempt.Score.Should().Be(50);
        failedAttempt.FailureCode.Should().Be("BEACON.COMPREHENSION_FAILED");
        failedAttempt.RemediationRequired.Should().BeTrue();
        failedAttempt.AttestationToken.Should().BeNull();

        string livenessToken = IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow, score: 0.94m);

        // Passing comprehension attempt issues a signed attestation token.
        ParticipantComprehensionAttemptOutcome passedAttempt = await consent.SubmitComprehensionAttemptAsync(
            participant,
            new ParticipantComprehensionAttemptRequest(
                tenantKey, studyKey, participantKey,
                "ICF-MAIN", "v1.0", "es-ES", SampleDigestV1,
                DefaultAnswerKey),
            ct);

        passedAttempt.Passed.Should().BeTrue();
        passedAttempt.Score.Should().Be(100);
        passedAttempt.AttestationToken.Should().NotBeNullOrWhiteSpace();

        ParticipantConsentCaptureOutcome recovered = await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "es-ES",
                ComprehensionAttestationToken: passedAttempt.AttestationToken!,
                LivenessAttestationToken: livenessToken,
                SigningIntent: "I agree to participate",
                DocumentDigestSha256: SampleDigestV1),
            ct);

        recovered.Succeeded.Should().BeTrue();
        recovered.Confirmation.Should().NotBeNull();
        recovered.Confirmation!.Locale.Should().Be("es-ES");
        recovered.Confirmation.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        recovered.Confirmation.AuditBlockHash.Should().NotBeNullOrWhiteSpace();
        (await audit.VerifyChainAsync(tenantKey, cancellationToken: ct)).IsValid.Should().BeTrue();

        // Verified anti-spoof score from the liveness token and verified display name from the caller identity are persisted.
        BeaconConsentRecord persisted = (await store.ConsentRecords
            .AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey && r.ParticipantKey == participantKey)
            .ToListAsync(ct)).Should().ContainSingle().Subject;
        persisted.LivenessScore.Should().Be(0.94m);
        persisted.ComprehensionScore.Should().Be(100);

        IReadOnlyList<GxPAuditChainEntry> auditEntries = await audit.GetChainAsync(tenantKey, cancellationToken: ct);
        auditEntries.Should().Contain(e => e.Action == "COMPREHENSION_GATE_FAILED");
        IReadOnlyList<GxPAuditChainEntry> coreAuditEntries = await coreAudit.GetChainAsync(tenantKey, cancellationToken: ct);
        coreAuditEntries.Should().Contain(e => e.Action == "ESIGN" && e.ActorId == participantKey.ToString());
        signatures.Requests.Should().ContainSingle();
        signatures.Requests[0].SignerDisplayName.Should().Be("Maria Garcia");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task ConsentCapture_RejectsTamperedExpiredReplayedAndMismatchedComprehensionTokens()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (consent, _, clock, _, _, _, _) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        await consent.PinTemplateAsync(
            StaffCaller(tenantKey),
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(
                "ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow, DefaultAnswerKey),
            ct);

        GxPCallerContext participant = ParticipantCaller(tenantKey, studyKey, participantKey);
        string validComp = await GradeComprehensionAsync(
            consent, participant, tenantKey, studyKey, participantKey,
            "ICF-MAIN", "v1.0", "en-US", SampleDigestV1, ct);

        // Tampered comprehension token fails closed.
        string tamperedComp = validComp[..^2] + (validComp.EndsWith("AA", StringComparison.Ordinal) ? "BB" : "AA");
        ParticipantConsentCaptureOutcome tamperedResult = await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", tamperedComp,
                IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow),
                "I consent", SampleDigestV1),
            ct);
        tamperedResult.Succeeded.Should().BeFalse();
        tamperedResult.FailureCode.Should().Be("BEACON.COMPREHENSION_INVALID");

        // Below-threshold comprehension token (even if cryptographically signed) fails closed.
        (string lowScoreComp, _) = ConsentComprehensionTokenService.IssueToken(
            participantKey.ToString(),
            tenantKey.ToString(),
            studyKey.ToString(),
            "ICF-MAIN",
            "v1.0",
            "en-US",
            SampleDigestV1,
            70,
            Convert.FromBase64String(TestSecurityContext.BeaconComprehensionKeyBase64),
            clock.UtcNow);
        ParticipantConsentCaptureOutcome lowScoreResult = await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", lowScoreComp,
                IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow),
                "I consent", SampleDigestV1),
            ct);
        lowScoreResult.Succeeded.Should().BeFalse();
        lowScoreResult.FailureCode.Should().Be("BEACON.COMPREHENSION_FAILED");

        // Digest/revision mismatch fails closed.
        (string wrongDigestComp, _) = ConsentComprehensionTokenService.IssueToken(
            participantKey.ToString(),
            tenantKey.ToString(),
            studyKey.ToString(),
            "ICF-MAIN",
            "v1.0",
            "en-US",
            SampleDigestV2,
            100,
            Convert.FromBase64String(TestSecurityContext.BeaconComprehensionKeyBase64),
            clock.UtcNow);
        ParticipantConsentCaptureOutcome mismatchResult = await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", wrongDigestComp,
                IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow),
                "I consent", SampleDigestV1),
            ct);
        mismatchResult.Succeeded.Should().BeFalse();
        mismatchResult.FailureCode.Should().Be("BEACON.COMPREHENSION_INVALID");

        // First submission consumes validComp; replaying validComp must fail with BEACON.COMPREHENSION_REPLAYED.
        ParticipantConsentCaptureOutcome firstUse = await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", validComp,
                IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow),
                "I consent", SampleDigestV1),
            ct);
        firstUse.Succeeded.Should().BeTrue();

        ParticipantConsentCaptureOutcome replayResult = await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", validComp,
                IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow),
                "I consent", SampleDigestV1),
            ct);
        replayResult.Succeeded.Should().BeFalse();
        replayResult.FailureCode.Should().Be("BEACON.COMPREHENSION_REPLAYED");

        // Expired comprehension token fails closed.
        string expiredComp = await GradeComprehensionAsync(
            consent, participant, tenantKey, studyKey, participantKey,
            "ICF-MAIN", "v1.0", "en-US", SampleDigestV1, ct);
        clock.Advance(TimeSpan.FromMinutes(16));
        ParticipantConsentCaptureOutcome expiredResult = await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", expiredComp,
                IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow),
                "I consent", SampleDigestV1),
            ct);
        expiredResult.Succeeded.Should().BeFalse();
        expiredResult.FailureCode.Should().Be("BEACON.COMPREHENSION_INVALID");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task ConsentCapture_RejectsUnsignedTamperedExpiredReplayedOutOfScopeAndLowScoreLivenessTokens()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (consent, _, clock, _, _, _, _) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        await consent.PinTemplateAsync(
            StaffCaller(tenantKey),
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(
                "ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow, DefaultAnswerKey),
            ct);

        GxPCallerContext participant = ParticipantCaller(tenantKey, studyKey, participantKey);

        async Task<ParticipantConsentCaptureOutcome> TrySubmitWithLiveness(string livenessToken)
        {
            string compToken = await GradeComprehensionAsync(
                consent, participant, tenantKey, studyKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", SampleDigestV1, ct);
            return await consent.SubmitConsentAsync(
                participant,
                new ParticipantConsentSubmissionRequest(
                    tenantKey, studyKey, siteKey, participantKey,
                    "ICF-MAIN", "v1.0", "en-US", compToken, livenessToken,
                    "I consent", SampleDigestV1),
                ct);
        }

        // Plaintext / unsigned string rejected.
        (await TrySubmitWithLiveness("live-tok-unsigned-string")).FailureCode.Should().Be("BEACON.LIVENESS_FAILED");

        // Wrong signing key rejected.
        byte[] wrongKey = Convert.FromBase64String(TestSecurityContext.BeaconComprehensionKeyBase64);
        string wrongKeyToken = IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow, keyBytes: wrongKey);
        (await TrySubmitWithLiveness(wrongKeyToken)).FailureCode.Should().Be("BEACON.LIVENESS_FAILED");

        // Score below 0.80 cannot even be issued by BiometricLivenessTokenService.
        Action issueLowScore = () => IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow, score: 0.75m);
        issueLowScore.Should().Throw<ArgumentOutOfRangeException>();

        // Wrong study scope rejected.
        string wrongStudyToken = IssueLivenessToken(tenantKey, ClinicalStudyId.New(), siteKey, participantKey, clock.UtcNow);
        (await TrySubmitWithLiveness(wrongStudyToken)).FailureCode.Should().Be("BEACON.LIVENESS_FAILED");

        // Wrong site scope rejected.
        string wrongSiteToken = IssueLivenessToken(tenantKey, studyKey, ClinicalSiteId.New(), participantKey, clock.UtcNow);
        (await TrySubmitWithLiveness(wrongSiteToken)).FailureCode.Should().Be("BEACON.LIVENESS_FAILED");

        // Wrong participant subject rejected.
        string wrongSubjectToken = IssueLivenessToken(tenantKey, studyKey, siteKey, ClinicalParticipantId.New(), clock.UtcNow);
        (await TrySubmitWithLiveness(wrongSubjectToken)).FailureCode.Should().Be("BEACON.LIVENESS_FAILED");

        // Expired liveness token (older than 15-minute max lifetime) rejected.
        string expiredToken = IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow.AddMinutes(-20));
        (await TrySubmitWithLiveness(expiredToken)).FailureCode.Should().Be("BEACON.LIVENESS_FAILED");

        // Valid token succeeds once, and replay is rejected with BEACON.LIVENESS_REPLAYED.
        string validLiveness = IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow);
        (await TrySubmitWithLiveness(validLiveness)).Succeeded.Should().BeTrue();
        (await TrySubmitWithLiveness(validLiveness)).FailureCode.Should().Be("BEACON.LIVENESS_REPLAYED");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task OfflineReplay_DuplicateIdempotencyKey_ProducesSingleAttributableRecordAndOriginalConfirmation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (consent, offline, clock, _, _, _, _) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        await consent.PinTemplateAsync(
            StaffCaller(tenantKey),
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(
                "ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow, DefaultAnswerKey),
            ct);

        GxPCallerContext participant = ParticipantCaller(tenantKey, studyKey, participantKey, "Alex Rivera");
        string compToken = await GradeComprehensionAsync(
            consent, participant, tenantKey, studyKey, participantKey, "ICF-MAIN", "v1.0", "en-US", SampleDigestV1, ct);
        string livenessToken = IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow, score: 0.98m);

        (await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", compToken, livenessToken,
                "I consent", SampleDigestV1),
            ct)).Succeeded.Should().BeTrue();

        var envelope = new OfflineSubmissionEnvelope(
            "idem-ecoa-001",
            "v1.0",
            participantKey,
            clock.UtcNow.AddMinutes(-5),
            "sha256:ecoa-payload-1",
            "en-US");

        OfflineSubmissionResult first = await offline.ProcessOfflineSubmissionAsync(participant, tenantKey, studyKey, envelope, ct);
        clock.Advance(TimeSpan.FromMinutes(2));
        OfflineSubmissionResult replay = await offline.ProcessOfflineSubmissionAsync(participant, tenantKey, studyKey, envelope, ct);

        first.Accepted.Should().BeTrue();
        first.WasDuplicateReplay.Should().BeFalse();
        first.StatusCode.Should().Be(201);

        replay.Accepted.Should().BeTrue();
        replay.WasDuplicateReplay.Should().BeTrue();
        replay.StatusCode.Should().Be(200);
        replay.ReceiptId.Should().Be(first.ReceiptId);
        replay.ConfirmedAtUtc.Should().Be(first.ConfirmedAtUtc);

        OfflineSubmissionResult changed = await offline.ProcessOfflineSubmissionAsync(
            participant, tenantKey, studyKey, envelope with { PayloadHash = "sha256:different-content" }, ct);
        changed.Accepted.Should().BeFalse();
        changed.DenialCode.Should().Be("BEACON.IDEMPOTENCY_CONFLICT");

        OfflineSubmissionResult staleRevision = await offline.ProcessOfflineSubmissionAsync(
            participant, tenantKey, studyKey, envelope with { ConsentRevision = "v0.9" }, ct);
        staleRevision.Accepted.Should().BeFalse();
        staleRevision.DenialCode.Should().Be("BEACON.CONSENT_REVISION_OR_PAYLOAD_INVALID");

        IReadOnlyList<OfflineSubmissionResult> allReceipts = await offline.ListReceiptsAsync(tenantKey, studyKey, participantKey, ct);
        allReceipts.Should().ContainSingle();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task ConsentWithdrawal_AndLostEligibility_RejectReplayedOfflineWritesWhilePreservingHistoricalEvidence()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (consent, offline, clock, _, _, _, _) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantA = ClinicalParticipantId.New();
        ClinicalParticipantId participantB = ClinicalParticipantId.New();

        await consent.PinTemplateAsync(
            StaffCaller(tenantKey),
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(
                "ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow, DefaultAnswerKey),
            ct);

        GxPCallerContext callerA = ParticipantCaller(tenantKey, studyKey, participantA, "Participant A");
        GxPCallerContext callerB = ParticipantCaller(tenantKey, studyKey, participantB, "Participant B");

        string compA = await GradeComprehensionAsync(
            consent, callerA, tenantKey, studyKey, participantA, "ICF-MAIN", "v1.0", "en-US", SampleDigestV1, ct);
        (await consent.SubmitConsentAsync(
            callerA,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantA,
                "ICF-MAIN", "v1.0", "en-US", compA,
                IssueLivenessToken(tenantKey, studyKey, siteKey, participantA, clock.UtcNow, score: 0.95m),
                "I consent", SampleDigestV1),
            ct)).Succeeded.Should().BeTrue();

        string compB = await GradeComprehensionAsync(
            consent, callerB, tenantKey, studyKey, participantB, "ICF-MAIN", "v1.0", "en-US", SampleDigestV1, ct);
        (await consent.SubmitConsentAsync(
            callerB,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantB,
                "ICF-MAIN", "v1.0", "en-US", compB,
                IssueLivenessToken(tenantKey, studyKey, siteKey, participantB, clock.UtcNow, score: 0.95m),
                "I consent", SampleDigestV1),
            ct)).Succeeded.Should().BeTrue();

        // Withdraw participant A's consent; historical evidence must remain intact while new/replayed writes fail with 403.
        ParticipantEligibilityStatus withdrawnStatus = await consent.WithdrawConsentAsync(
            callerA, tenantKey, studyKey, participantA, "Participant requested withdrawal", ct);
        withdrawnStatus.IsWithdrawn.Should().BeTrue();
        withdrawnStatus.HasActiveConsent.Should().BeFalse();
        withdrawnStatus.PriorSignedEvidenceCount.Should().Be(1);

        OfflineSubmissionResult withdrawnReplay = await offline.ProcessOfflineSubmissionAsync(
            callerA,
            tenantKey,
            studyKey,
            new OfflineSubmissionEnvelope("idem-after-withdraw", "v1.0", participantA, clock.UtcNow, "sha256:p1", "en-US"),
            ct);
        withdrawnReplay.Accepted.Should().BeFalse();
        withdrawnReplay.StatusCode.Should().Be(403);
        withdrawnReplay.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");

        // Revoke participant B's eligibility; replayed offline submission fails with 403.
        await consent.RevokeEligibilityAsync(StaffCaller(tenantKey), tenantKey, studyKey, participantB, "Screen failure", ct);
        OfflineSubmissionResult ineligibleReplay = await offline.ProcessOfflineSubmissionAsync(
            callerB,
            tenantKey,
            studyKey,
            new OfflineSubmissionEnvelope("idem-after-ineligible", "v1.0", participantB, clock.UtcNow, "sha256:p2", "en-US"),
            ct);
        ineligibleReplay.Accepted.Should().BeFalse();
        ineligibleReplay.StatusCode.Should().Be(403);
        ineligibleReplay.DenialCode.Should().Be("BEACON.PARTICIPANT_INELIGIBLE");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task AmendmentReconsentGate_BlocksOfflineReplayUntilAmendmentRevisionIsSigned()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (consent, offline, clock, _, _, _, _) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        GxPCallerContext staff = StaffCaller(tenantKey);
        GxPCallerContext participant = ParticipantCaller(tenantKey, studyKey, participantKey, "Jordan Lee");

        await consent.PinTemplateAsync(
            staff, tenantKey, studyKey,
            new ConsentTemplateSummary("ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow, DefaultAnswerKey), ct);
        await consent.PinTemplateAsync(
            staff, tenantKey, studyKey,
            new ConsentTemplateSummary("ICF-MAIN", "v2.0", "en-US", "P-2.0", SampleDigestV2, 80, true, clock.UtcNow, DefaultAnswerKey), ct);

        string compV1 = await GradeComprehensionAsync(
            consent, participant, tenantKey, studyKey, participantKey, "ICF-MAIN", "v1.0", "en-US", SampleDigestV1, ct);
        (await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", compV1,
                IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow, score: 0.97m),
                "I consent v1", SampleDigestV1),
            ct)).Succeeded.Should().BeTrue();

        await consent.RequireReconsentAsync(staff, tenantKey, studyKey, participantKey, "ICF-MAIN", "v2.0", "Protocol amendment 2", ct);

        OfflineSubmissionResult blocked = await offline.ProcessOfflineSubmissionAsync(
            participant,
            tenantKey,
            studyKey,
            new OfflineSubmissionEnvelope("idem-rc-1", "v1.0", participantKey, clock.UtcNow, "sha256:rc1", "en-US"),
            ct);
        blocked.Accepted.Should().BeFalse();
        blocked.StatusCode.Should().Be(409);
        blocked.DenialCode.Should().Be("BEACON.RECONSENT_REQUIRED");

        // Sign the amendment at a later instant so the latest revision is deterministic.
        clock.Advance(TimeSpan.FromMinutes(1));
        string compV2 = await GradeComprehensionAsync(
            consent, participant, tenantKey, studyKey, participantKey, "ICF-MAIN", "v2.0", "en-US", SampleDigestV2, ct);
        (await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v2.0", "en-US", compV2,
                IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey, clock.UtcNow, score: 0.97m),
                "I consent v2", SampleDigestV2),
            ct)).Succeeded.Should().BeTrue();

        OfflineSubmissionResult unblocked = await offline.ProcessOfflineSubmissionAsync(
            participant,
            tenantKey,
            studyKey,
            new OfflineSubmissionEnvelope("idem-rc-2", "v2.0", participantKey, clock.UtcNow, "sha256:rc2", "en-US"),
            ct);
        unblocked.Accepted.Should().BeTrue();
        unblocked.StatusCode.Should().Be(201);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void BeaconDbContext_EnforcesBeaconSchema_TenantRlsMigration_AndGxpAuditConventions()
    {
        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseNpgsql("Host=localhost;Database=cadence_beacon_model_test")
            .Options;

        using var context = new BeaconDbContext(options);
        context.SchemaName.Should().Be("beacon");

        IMigrationsAssembly migrations = context.GetService<IMigrationsAssembly>();
        string provider = context.Database.ProviderName!;
        string sql = string.Join(
            Environment.NewLine,
            migrations.Migrations.Values
                .SelectMany(type => migrations.CreateMigration(type, provider).UpOperations.OfType<SqlOperation>())
                .Select(op => op.Sql));

        foreach (string table in new[]
        {
            "beacon_consent_records",
            "beacon_offline_submission_receipts",
            "beacon_reconsent_requirements",
        })
        {
            sql.Should().Contain(GxPTenantRlsSql.EnableForTenantColumn("beacon", table));
        }

        foreach (Type entityType in new[]
        {
            typeof(BeaconConsentRecord),
            typeof(BeaconOfflineSubmissionReceipt),
            typeof(BeaconReconsentRequirement),
        })
        {
            typeof(IGxPAuditable).IsAssignableFrom(entityType).Should().BeTrue();
            var efEntity = context.Model.FindEntityType(entityType);
            efEntity.Should().NotBeNull();
            efEntity!.GetSchema().Should().Be("beacon");
            efEntity.FindProperty("TenantId")!.GetColumnName().Should().Be("tenant_id");
            efEntity.FindProperty(nameof(IGxPAuditable.VersionIndex))!.IsConcurrencyToken.Should().BeTrue();
        }
    }

    private sealed class StubLivenessEvaluator(Func<BeaconBiometricLivenessCheck, BeaconBiometricLivenessVerdict> evaluate)
        : IBeaconBiometricLivenessEvaluator
    {
        public Task<BeaconBiometricLivenessVerdict> EvaluateAsync(
            BeaconBiometricLivenessCheck check,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(evaluate(check));
    }

    // Minimal valid 1x1 PNG header + bytes for in-memory frame validation tests.
    private static readonly string ValidPngFrameBase64 = Convert.ToBase64String(
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
    ]);

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task ParticipantEdgeTemplateAndComprehensionAudit_ReturnsLocalizedClausesWithoutAnswerKeys_AndAuditsPassAndFail()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (consent, _, clock, audit, _, _, _) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        await consent.PinTemplateAsync(
            StaffCaller(tenantKey),
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(
                "ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow, DefaultAnswerKey,
                TemplateTitle: "Main Informed Consent",
                Clauses: [new ConsentClause("c1", "Voluntary Participation", "Participation is voluntary.")],
                ComprehensionQuestions: [new ConsentComprehensionQuestion("q1", "Is participation voluntary?", ["voluntary", "mandatory"])]),
            ct);

        await consent.PinTemplateAsync(
            StaffCaller(tenantKey),
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(
                "ICF-MAIN", "v1.0", "es-ES", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow, DefaultAnswerKey,
                TemplateTitle: "Consentimiento Informado Principal",
                Clauses: [new ConsentClause("c1", "Participación Voluntaria", "Su participación es voluntaria.")],
                ComprehensionQuestions: [new ConsentComprehensionQuestion("q1", "¿Es voluntaria su participación?", ["voluntary", "mandatory"])]),
            ct);

        GxPCallerContext participant = ParticipantCaller(tenantKey, studyKey, participantKey, "Maria Garcia");
        ParticipantConsentTemplate? spanish = await consent.GetParticipantConsentTemplateAsync(
            participant, tenantKey, studyKey, "es", ct);

        spanish.Should().NotBeNull();
        spanish!.Locale.Should().Be("es-ES");
        spanish.TemplateTitle.Should().Be("Consentimiento Informado Principal");
        spanish.DocumentDigestSha256.Should().Be(SampleDigestV1);
        spanish.SupportedLocales.Should().Contain(["en-US", "es-ES"]);
        spanish.Clauses.Should().ContainSingle(c => c.Title == "Participación Voluntaria");
        spanish.Questions.Should().ContainSingle(q => q.Id == "q1");

        ParticipantComprehensionAttemptOutcome failed = await consent.SubmitComprehensionAttemptAsync(
            participant,
            new ParticipantComprehensionAttemptRequest(
                tenantKey, studyKey, participantKey, "ICF-MAIN", "v1.0", "es-ES", SampleDigestV1,
                new Dictionary<string, string> { ["q1"] = "mandatory", ["q2"] = "wrong" }),
            ct);
        failed.Passed.Should().BeFalse();

        ParticipantComprehensionAttemptOutcome passed = await consent.SubmitComprehensionAttemptAsync(
            participant,
            new ParticipantComprehensionAttemptRequest(
                tenantKey, studyKey, participantKey, "ICF-MAIN", "v1.0", "es-ES", SampleDigestV1,
                DefaultAnswerKey),
            ct);
        passed.Passed.Should().BeTrue();

        IReadOnlyList<GxPAuditChainEntry> entries = await audit.GetChainAsync(tenantKey, cancellationToken: ct);
        entries.Should().Contain(e => e.Action == "COMPREHENSION_GATE_FAILED");
        entries.Should().Contain(e => e.Action == "COMPREHENSION_GATE_PASSED");
        (await audit.VerifyChainAsync(tenantKey, cancellationToken: ct)).IsValid.Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task ParticipantEdgeLivenessProxy_IssuesFifteenMinuteSingleUseToken_AndFailsClosedOnInvalidOrUnavailable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var initial = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var clock = new FakeGxPClock(initial);
        var kernelClock = new FakeClock(initial);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        using BeaconDbContext db = CreateInMemoryDb(now: initial);
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();
        var signatures = new RecordingSignatureService(sp.GetRequiredService<IGxPESignatureService>());
        var sigTokenUseStore = new ReplayCache(kernelClock);
        var livenessIssuer = new BiometricLivenessGxPIssuer(TestSecurityContext.BiometricLivenessOptions);
        var livenessVerifier = new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions);
        var evaluator = new StubLivenessEvaluator(check =>
            check.ChallengeId == "unavailable"
                ? new BeaconBiometricLivenessVerdict(BeaconBiometricLivenessVerdictStatus.Unavailable, 0m, "Upstream offline")
                : new BeaconBiometricLivenessVerdict(BeaconBiometricLivenessVerdictStatus.Verified, 0.95m, null));

        var consent = new BeaconConsentService(
            db, clock, audit, signatures,
            new SigTokenUseStoreGxPAdapter(sigTokenUseStore),
            livenessVerifier,
            TestComprehensionOptions,
            AlwaysWritableClinicalLock.Instance,
            livenessIssuer,
            evaluator);

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        GxPCallerContext participant = ParticipantCaller(tenantKey, studyKey, participantKey, "Elena Vance");

        await consent.PinTemplateAsync(
            StaffCaller(tenantKey), tenantKey, studyKey,
            new ConsentTemplateSummary("ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow, DefaultAnswerKey),
            ct);

        // 1. Invalid frame payload is rejected without invoking evaluator.
        ParticipantLivenessVerificationOutcome invalidFrame = await consent.VerifyParticipantLivenessAsync(
            participant,
            new ParticipantLivenessVerificationRequest(tenantKey, studyKey, siteKey, participantKey, [Convert.ToBase64String(new byte[32])], "blink"),
            ct);
        invalidFrame.IsLive.Should().BeFalse();
        invalidFrame.Status.Should().Be("REJECTED");
        invalidFrame.FailureCode.Should().Be("BEACON.LIVENESS_FRAMES_INVALID");

        // 2. Unavailable evaluator fails closed.
        ParticipantLivenessVerificationOutcome unavailable = await consent.VerifyParticipantLivenessAsync(
            participant,
            new ParticipantLivenessVerificationRequest(tenantKey, studyKey, siteKey, participantKey, [ValidPngFrameBase64], "unavailable"),
            ct);
        unavailable.IsLive.Should().BeFalse();
        unavailable.Status.Should().Be("UNAVAILABLE");
        unavailable.FailureCode.Should().Be("BEACON.LIVENESS_UNAVAILABLE");

        // 3. Valid frame issues a 15-minute single-use participant-bound liveness token.
        ParticipantLivenessVerificationOutcome verified = await consent.VerifyParticipantLivenessAsync(
            participant,
            new ParticipantLivenessVerificationRequest(tenantKey, studyKey, siteKey, participantKey, [ValidPngFrameBase64], "blink"),
            ct);
        verified.IsLive.Should().BeTrue();
        verified.AntiSpoofScore.Should().Be(0.95m);
        verified.LivenessToken.Should().NotBeNullOrWhiteSpace();
        verified.ExpiresAtUtc.Should().Be(clock.UtcNow.AddMinutes(15));
        (await audit.GetChainAsync(tenantKey, cancellationToken: ct)).Should().Contain(e => e.Action == "LIVENESS_CHECK_PASSED");

        // 4. Token succeeds once in SubmitConsentAsync and is rejected on replay.
        string compToken = await GradeComprehensionAsync(
            consent, participant, tenantKey, studyKey, participantKey, "ICF-MAIN", "v1.0", "en-US", SampleDigestV1, ct);

        ParticipantConsentCaptureOutcome firstCapture = await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", compToken, verified.LivenessToken!,
                "I consent to participate", SampleDigestV1),
            ct);
        firstCapture.Succeeded.Should().BeTrue();

        string compToken2 = await GradeComprehensionAsync(
            consent, participant, tenantKey, studyKey, participantKey, "ICF-MAIN", "v1.0", "en-US", SampleDigestV1, ct);
        ParticipantConsentCaptureOutcome replayedCapture = await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", compToken2, verified.LivenessToken!,
                "I consent to participate again", SampleDigestV1),
            ct);
        replayedCapture.Succeeded.Should().BeFalse();
        replayedCapture.FailureCode.Should().Be("BEACON.LIVENESS_REPLAYED");
    }
}
