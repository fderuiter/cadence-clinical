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
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.OfflineSync;
using Cadence.Products.Beacon.Persistence;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Beacon;

public sealed class BeaconConsentAndOfflineReplayTests
{
    private const string SampleDigestV1 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret
    private const string SampleDigestV2 = "a4f89d9e2b10a26d7c71e21b764c63286e9e4f215d2f6381014e7a83d7121289"; // pragma: allowlist secret

    private static (BeaconConsentService Consent, BeaconOfflineReplayService Offline, FakeGxPClock Clock, IGxPMerkleAuditService Audit) CreateSut()
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        var store = new BeaconWorkflowStore();
        IGxPMerkleAuditService audit = sp.GetRequiredService<IGxPMerkleAuditService>();
        IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();
        var consent = new BeaconConsentService(store, clock, audit, signatures);
        var offline = new BeaconOfflineReplayService(store, clock, audit);
        return (consent, offline, clock, audit);
    }

    private static GxPCallerContext StaffCaller(ClinicalTenantId tenantKey, string actorId = "crc-beacon-1") =>
        new(
            actorId,
            tenantKey,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-01"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    private static GxPCallerContext ParticipantCaller(ClinicalTenantId tenantKey, ClinicalParticipantId participantKey) =>
        new(
            participantKey.ToString(),
            tenantKey,
            new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: true,
            ParticipantSubject: participantKey.ToString());

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task ConsentCapture_ComprehensionFailThenRecovery_BindsPart11SignatureAndMerkleAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (consent, _, clock, audit) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        await consent.PinTemplateAsync(
            StaffCaller(tenantKey),
            tenantKey,
            studyKey,
            new ConsentTemplateSummary("ICF-MAIN", "v1.0", "es-ES", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow),
            ct);

        GxPCallerContext participant = ParticipantCaller(tenantKey, participantKey);

        ParticipantConsentCaptureOutcome failed = await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "es-ES",
                ComprehensionScore: 60,
                LivenessAttestationToken: "live-tok-recovery-1",
                LivenessScore: 0.96m,
                SignerDisplayName: "Maria Garcia",
                SigningIntent: "I agree to participate",
                DocumentDigestSha256: SampleDigestV1),
            ct);

        failed.Succeeded.Should().BeFalse();
        failed.FailureCode.Should().Be("BEACON.COMPREHENSION_FAILED");
        failed.RemediationRequired.Should().BeTrue();

        // Retry after comprehension remediation succeeds with the same unused liveness token.
        ParticipantConsentCaptureOutcome recovered = await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "es-ES",
                ComprehensionScore: 95,
                LivenessAttestationToken: "live-tok-recovery-1",
                LivenessScore: 0.96m,
                SignerDisplayName: "Maria Garcia",
                SigningIntent: "I agree to participate",
                DocumentDigestSha256: SampleDigestV1),
            ct);

        recovered.Succeeded.Should().BeTrue();
        recovered.Confirmation.Should().NotBeNull();
        recovered.Confirmation!.Locale.Should().Be("es-ES");
        recovered.Confirmation.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        recovered.Confirmation.AuditBlockHash.Should().NotBeNullOrWhiteSpace();
        audit.VerifyChain(tenantKey).IsValid.Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task OfflineReplay_DuplicateIdempotencyKey_ProducesSingleAttributableRecordAndOriginalConfirmation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (consent, offline, clock, _) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        await consent.PinTemplateAsync(
            StaffCaller(tenantKey),
            tenantKey,
            studyKey,
            new ConsentTemplateSummary("ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow),
            ct);

        GxPCallerContext participant = ParticipantCaller(tenantKey, participantKey);
        (await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", 100, "live-tok-dup-1", 0.98m,
                "Alex Rivera", "I consent", SampleDigestV1),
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
        var (consent, offline, clock, _) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantA = ClinicalParticipantId.New();
        ClinicalParticipantId participantB = ClinicalParticipantId.New();

        await consent.PinTemplateAsync(
            StaffCaller(tenantKey),
            tenantKey,
            studyKey,
            new ConsentTemplateSummary("ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow),
            ct);

        GxPCallerContext callerA = ParticipantCaller(tenantKey, participantA);
        GxPCallerContext callerB = ParticipantCaller(tenantKey, participantB);

        (await consent.SubmitConsentAsync(
            callerA,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantA,
                "ICF-MAIN", "v1.0", "en-US", 90, "live-tok-a-1", 0.95m,
                "Participant A", "I consent", SampleDigestV1),
            ct)).Succeeded.Should().BeTrue();

        (await consent.SubmitConsentAsync(
            callerB,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantB,
                "ICF-MAIN", "v1.0", "en-US", 90, "live-tok-b-1", 0.95m,
                "Participant B", "I consent", SampleDigestV1),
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
        var (consent, offline, clock, _) = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        GxPCallerContext staff = StaffCaller(tenantKey);
        GxPCallerContext participant = ParticipantCaller(tenantKey, participantKey);

        await consent.PinTemplateAsync(
            staff, tenantKey, studyKey,
            new ConsentTemplateSummary("ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigestV1, 80, false, clock.UtcNow), ct);
        await consent.PinTemplateAsync(
            staff, tenantKey, studyKey,
            new ConsentTemplateSummary("ICF-MAIN", "v2.0", "en-US", "P-2.0", SampleDigestV2, 80, true, clock.UtcNow), ct);

        (await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v1.0", "en-US", 90, "live-tok-rc-1", 0.97m,
                "Jordan Lee", "I consent v1", SampleDigestV1),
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
        (await consent.SubmitConsentAsync(
            participant,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-MAIN", "v2.0", "en-US", 92, "live-tok-rc-2", 0.97m,
                "Jordan Lee", "I consent v2", SampleDigestV2),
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
}
