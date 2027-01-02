using System;
using System.Collections.Generic;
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
using Cadence.Products.Beacon.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

public sealed class BeaconEproIngestionServiceTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task IngestSubmission_AcceptsValidSubmission_AndDeduplicatesExactReplay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateHarnessAsync(ct);

        var request = new BeaconEproSubmissionRequest(
            harness.ParticipantId,
            "DIARY-DAILY-01",
            "idem-epro-001",
            "v1.0",
            FixedNow.AddMinutes(-5),
            "{\"pain_score\":3}");

        BeaconEproIngestionResult first = await harness.EproService
            .IngestSubmissionAsync(harness.ParticipantCaller, harness.TenantId, harness.StudyId, request, ct);

        first.Accepted.Should().BeTrue();
        first.WasDuplicateReplay.Should().BeFalse();
        first.Outcome.Should().Be("ACCEPTED");
        first.StatusCode.Should().Be(201);
        first.RecordId.Should().NotBeNull();

        BeaconEproIngestionResult replay = await harness.EproService
            .IngestSubmissionAsync(harness.ParticipantCaller, harness.TenantId, harness.StudyId, request, ct);

        replay.Accepted.Should().BeTrue();
        replay.WasDuplicateReplay.Should().BeTrue();
        replay.Outcome.Should().Be("DUPLICATE_REPLAY");
        replay.StatusCode.Should().Be(200);
        replay.RecordId.Should().Be(first.RecordId);

        IReadOnlyList<BeaconEproSubmissionSummary> listed = await harness.EproService
            .ListSubmissionsAsync(harness.TenantId, harness.StudyId, harness.ParticipantId, ct);
        listed.Should().ContainSingle();
    }

    [Fact]
    public async Task IngestSubmission_QuarantinesSubmissionWithValidationErrorsOrMalformedJson()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateHarnessAsync(ct);

        var request = new BeaconEproSubmissionRequest(
            harness.ParticipantId,
            "DIARY-DAILY-02",
            "idem-epro-quarantine-001",
            "v1.0",
            FixedNow.AddMinutes(-3),
            "{bad-json",
            ValidationErrors: ["pain_score out of range"]);

        BeaconEproIngestionResult result = await harness.EproService
            .IngestSubmissionAsync(harness.ParticipantCaller, harness.TenantId, harness.StudyId, request, ct);

        result.Accepted.Should().BeFalse();
        result.Outcome.Should().Be("QUARANTINED");
        result.StatusCode.Should().Be(202);
        result.DenialCode.Should().Be("BEACON.EPRO_QUARANTINED");

        IReadOnlyList<BeaconEproQuarantineSummary> quarantined = await harness.EproService
            .ListQuarantinedAsync(harness.TenantId, harness.StudyId, harness.ParticipantId, ct);
        quarantined.Should().ContainSingle();
        quarantined[0].Status.Should().Be("QUARANTINED");
    }

    [Fact]
    public async Task IngestSubmission_RecordsDefeatedSubmission_OnIdempotencyConflictOrStaleTimestamp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateHarnessAsync(ct);

        var winning = new BeaconEproSubmissionRequest(
            harness.ParticipantId,
            "DIARY-DAILY-03",
            "idem-epro-win-001",
            "v1.0",
            FixedNow.AddMinutes(-2),
            "{\"pain_score\":2}");

        BeaconEproIngestionResult winResult = await harness.EproService
            .IngestSubmissionAsync(harness.ParticipantCaller, harness.TenantId, harness.StudyId, winning, ct);
        winResult.Accepted.Should().BeTrue();

        var stale = new BeaconEproSubmissionRequest(
            harness.ParticipantId,
            "DIARY-DAILY-03",
            "idem-epro-stale-002",
            "v1.0",
            FixedNow.AddMinutes(-10),
            "{\"pain_score\":8}");

        BeaconEproIngestionResult staleResult = await harness.EproService
            .IngestSubmissionAsync(harness.ParticipantCaller, harness.TenantId, harness.StudyId, stale, ct);

        staleResult.Accepted.Should().BeFalse();
        staleResult.Outcome.Should().Be("DEFEATED");
        staleResult.StatusCode.Should().Be(409);
        staleResult.DenialCode.Should().Be("BEACON.EPRO_CONFLICT_DEFEATED");

        IReadOnlyList<BeaconEproDefeatedSummary> defeated = await harness.EproService
            .ListDefeatedAsync(harness.TenantId, harness.StudyId, harness.ParticipantId, ct);
        defeated.Should().ContainSingle();
        defeated[0].WinningSubmissionId.Should().Be(winResult.RecordId!.Value);
    }

    [Fact]
    public async Task IngestSubmission_DeniesPendingReconsent_AndWithdrawnConsent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateHarnessAsync(ct);

        await harness.ConsentService.RequireReconsentAsync(
            harness.StaffCaller, harness.TenantId, harness.StudyId, harness.ParticipantId,
            "ICF-MAIN", "v2.0", "Protocol amendment 2", ct);

        var request = new BeaconEproSubmissionRequest(
            harness.ParticipantId,
            "DIARY-DAILY-04",
            "idem-epro-reconsent-001",
            "v1.0",
            FixedNow,
            "{\"pain_score\":1}");

        BeaconEproIngestionResult reconsentDenied = await harness.EproService
            .IngestSubmissionAsync(harness.ParticipantCaller, harness.TenantId, harness.StudyId, request, ct);
        reconsentDenied.Accepted.Should().BeFalse();
        reconsentDenied.StatusCode.Should().Be(409);
        reconsentDenied.DenialCode.Should().Be("BEACON.RECONSENT_REQUIRED");

        await harness.ConsentService.WithdrawConsentAsync(
            harness.ParticipantCaller, harness.TenantId, harness.StudyId, harness.ParticipantId, "Participant withdrew", ct);

        BeaconEproIngestionResult withdrawnDenied = await harness.EproService
            .IngestSubmissionAsync(harness.ParticipantCaller, harness.TenantId, harness.StudyId, request, ct);
        withdrawnDenied.Accepted.Should().BeFalse();
        withdrawnDenied.StatusCode.Should().Be(403);
        withdrawnDenied.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");
    }

    private static async Task<TestHarness> CreateHarnessAsync(CancellationToken ct)
    {
        var clock = new FakeGxPClock(FixedNow);
        ServiceProvider sp = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();
        var innerAudit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();
        var audit = new CapturingAuditService(innerAudit);
        IGxPESignatureService signatureService = sp.GetRequiredService<IGxPESignatureService>();

        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseInMemoryDatabase($"BeaconEpro_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => "participant-01", new FakeClock(FixedNow)))
            .Options;
        var db = new BeaconDbContext(options);

        var sigTokenUseStore = new ReplayCache(new FakeClock(FixedNow));
        var comprehensionOptions = Options.Create(new BeaconComprehensionOptions
        {
            KeyBase64 = TestSecurityContext.BeaconComprehensionKeyBase64,
        });
        var consentService = new BeaconConsentService(
            db,
            clock,
            audit,
            signatureService,
            new SigTokenUseStoreGxPAdapter(sigTokenUseStore),
            new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions),
            comprehensionOptions,
            AlwaysWritableClinicalLock.Instance);

        var tenantId = new ClinicalTenantId(Guid.CreateVersion7());
        var studyId = new ClinicalStudyId(Guid.CreateVersion7());
        var siteId = new ClinicalSiteId(Guid.CreateVersion7());
        var participantId = new ClinicalParticipantId(Guid.CreateVersion7());

        var staffCaller = new GxPCallerContext(
            "crc-01",
            tenantId,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteId.ToString()], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);
        var participantCaller = new GxPCallerContext(
            "participant-01",
            tenantId,
            new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.ToString()], StringComparer.OrdinalIgnoreCase),
            IsParticipant: true,
            ParticipantSubject: participantId.ToString(),
            DisplayName: "Participant One");

        const string digestV1 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // # pragma: allowlist secret
        var answerKey = new Dictionary<string, string>(StringComparer.Ordinal) { ["q1"] = "yes" };
        await consentService.PinTemplateAsync(
            staffCaller, tenantId, studyId,
            new ConsentTemplateSummary("ICF-MAIN", "v1.0", "en-US", "P-1.0", digestV1, 80, false, FixedNow, answerKey), ct);

        ParticipantComprehensionAttemptOutcome comprehension = await consentService.SubmitComprehensionAttemptAsync(
            participantCaller,
            new ParticipantComprehensionAttemptRequest(tenantId, studyId, participantId, "ICF-MAIN", "v1.0", "en-US", digestV1, answerKey),
            ct);
        comprehension.Passed.Should().BeTrue();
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

        ParticipantConsentCaptureOutcome consentOutcome = await consentService.SubmitConsentAsync(
            participantCaller,
            new ParticipantConsentSubmissionRequest(
                tenantId, studyId, siteId, participantId,
                "ICF-MAIN", "v1.0", "en-US", comprehension.AttestationToken!, livenessToken, "Signed electronically", digestV1),
            ct);
        consentOutcome.Succeeded.Should().BeTrue();

        var eproService = new BeaconEproIngestionService(db, clock, audit, AlwaysWritableClinicalLock.Instance);
        return new TestHarness(db, sp, tenantId, studyId, participantId, staffCaller, participantCaller, consentService, eproService, audit);
    }

    [Fact]
    public async Task IngestSubmission_WithVerifiedSigTokenId_RecordsSigTokenIdAndSignerDisplayNameInMerkleAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestHarness harness = await CreateHarnessAsync(ct);

        const string expectedTokenId = "sig-jti-epro-audit-001";
        var request = new BeaconEproSubmissionRequest(
            harness.ParticipantId,
            "DIARY-DAILY-SIGNED",
            "idem-epro-signed-001",
            "v1.0",
            FixedNow.AddMinutes(-2),
            "{\"pain_score\":2}");

        BeaconEproIngestionResult result = await harness.EproService.IngestSubmissionAsync(
            harness.ParticipantCaller,
            harness.TenantId,
            harness.StudyId,
            request,
            expectedTokenId,
            ct);

        result.Accepted.Should().BeTrue();
        result.StatusCode.Should().Be(201);

        GxPAuditEntryInput acceptedEntry = harness.AuditLog.Inputs.Should()
            .ContainSingle(e => e.Action == "EPRO_SUBMISSION_ACCEPTED")
            .Subject;
        acceptedEntry.PayloadJson.Should().Contain(expectedTokenId);
        acceptedEntry.PayloadJson.Should().Contain("Participant One");
    }

    private sealed class CapturingAuditService(IGxPMerkleAuditService<BeaconDbContext> inner)
        : IGxPMerkleAuditService<BeaconDbContext>
    {
        public List<GxPAuditEntryInput> Inputs { get; } = [];

        public Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default)
        {
            Inputs.Add(input);
            return inner.AppendAsync(input, cancellationToken);
        }

        public Task<GxPAuditChainEntry> StageAppendAsync(
            BeaconDbContext db,
            GxPAuditEntryInput input,
            CancellationToken cancellationToken = default)
        {
            Inputs.Add(input);
            return inner.StageAppendAsync(db, input, cancellationToken);
        }

        public Task<GxPAuditVerificationResult> VerifyChainAsync(
            ClinicalTenantId tenantId,
            string? entityName = null,
            CancellationToken cancellationToken = default) =>
            inner.VerifyChainAsync(tenantId, entityName, cancellationToken);

        public Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(
            ClinicalTenantId tenantId,
            string? entityName = null,
            CancellationToken cancellationToken = default) =>
            inner.GetChainAsync(tenantId, entityName, cancellationToken);
    }

    private sealed class TestHarness(
        BeaconDbContext db,
        ServiceProvider sp,
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        ClinicalParticipantId participantId,
        GxPCallerContext staffCaller,
        GxPCallerContext participantCaller,
        IBeaconConsentService consentService,
        IBeaconEproIngestionService eproService,
        CapturingAuditService auditLog) : IAsyncDisposable
    {
        public ClinicalTenantId TenantId { get; } = tenantId;
        public ClinicalStudyId StudyId { get; } = studyId;
        public ClinicalParticipantId ParticipantId { get; } = participantId;
        public GxPCallerContext StaffCaller { get; } = staffCaller;
        public GxPCallerContext ParticipantCaller { get; } = participantCaller;
        public IBeaconConsentService ConsentService { get; } = consentService;
        public IBeaconEproIngestionService EproService { get; } = eproService;
        public CapturingAuditService AuditLog { get; } = auditLog;

        public async ValueTask DisposeAsync()
        {
            await db.DisposeAsync();
            await sp.DisposeAsync();
        }
    }
}
