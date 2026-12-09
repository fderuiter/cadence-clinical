using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Randomization;
using Cadence.Products.Allocate.Security;
using Cadence.Products.Allocate.SupplyCustody;
using Cadence.Products.Allocate.Unblinding;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Allocate;

public sealed class AllocateBlindingAndCustodyUnitTests
{
    private static readonly string[] ForbiddenBlindedTokens =
    [
        "Arm",
        "Treatment",
        "Drug",
        "Placebo",
        "Active",
        "Unblind",
        "Dose",
    ];

    private sealed record Sut(
        AllocateSchemeGovernanceService Governance,
        AllocateUnblindingVault Vault,
        AllocateIpKitService IpKits,
        AllocateDbContext Db,
        FakeGxPClock Clock,
        IGxPMerkleAuditService Audit,
        IGxPAuthorityStore AuthorityStore);

    private static Sut CreateSut()
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        IGxPMerkleAuditService audit = sp.GetRequiredService<IGxPMerkleAuditService>();
        IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();
        IGxPAuthorityEvaluator evaluator = sp.GetRequiredService<IGxPAuthorityEvaluator>();
        IGxPAuthorityStore authorityStore = sp.GetRequiredService<IGxPAuthorityStore>();

        DbContextOptions<AllocateDbContext> dbOptions = new DbContextOptionsBuilder<AllocateDbContext>()
            .UseInMemoryDatabase($"allocate-unit-{Guid.NewGuid():N}")
            .Options;
        var db = new AllocateDbContext(dbOptions);

        byte[] testKey = new byte[32];
        for (int i = 0; i < testKey.Length; i++)
        {
            testKey[i] = (byte)(i + 17);
        }

        IAllocationProtector protector = new AesGcmAllocationProtector(
            Options.Create(new AllocationProtectionOptions { KeyBase64 = Convert.ToBase64String(testKey) }));

        var scope = new PermissiveScopeGuard();
        var writeLock = new AllowAllWriteLock();

        return new Sut(
            new AllocateSchemeGovernanceService(db, protector, scope, clock, writeLock),
            new AllocateUnblindingVault(clock, audit, signatures, evaluator, scope, db, protector),
            new AllocateIpKitService(db, protector, scope, clock, writeLock),
            db,
            clock,
            audit,
            authorityStore);
    }

    private static GxPCallerContext Caller(ClinicalTenantId tenantKey, string actorId, params string[] roles) =>
        new(
            actorId,
            tenantKey,
            new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-TRUTH-1")]
    public void BlindedContracts_ExposeZeroTreatmentArmOrDrugProperties()
    {
        Type[] blindedTypes = [typeof(RandomizationReceipt), typeof(BlindedAllocationSummary), typeof(RandomizationResponse)];
        foreach (Type contractType in blindedTypes)
        {
            PropertyInfo[] properties = contractType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            properties.Should().NotBeEmpty();
            foreach (PropertyInfo property in properties)
            {
                foreach (string forbidden in ForbiddenBlindedTokens)
                {
                    property.Name.Contains(forbidden, StringComparison.OrdinalIgnoreCase)
                        .Should().BeFalse(
                            "{0}.{1} must never expose treatment arm, drug, or unblinding fields on blinded contracts",
                            contractType.Name,
                            property.Name);
                }
            }
        }

        // RandomizationSchemeResponse exposes ArmCount for blinded callers while Arms is redacted to empty
        // for blinded callers (verified by AllocateSchemeGovernanceTests.ListSchemesAsync_RedactsArmsForBlindedCallers_AndRevealsForUnblindedStatistician).
        typeof(RandomizationSchemeResponse).GetProperty(nameof(RandomizationSchemeResponse.ArmCount)).Should().NotBeNull();
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task RandomizationAndEmergencyUnblinding_EnforcesBlindingAuthorityServiceDenialStepUpSignatureAndMerkleAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        string studyCode = studyKey.ToString();

        GxPCallerContext biostat = Caller(tenantKey, "biostat-1", "unblinded_statistician");
        GxPCallerContext approver = Caller(tenantKey, "lead-2", "unblinded_statistician");
        GxPCallerContext coordinator = Caller(tenantKey, "irt-coordinator-1", "irt_coordinator");
        GxPCallerContext medicalMonitor = Caller(tenantKey, "med-monitor-1", "medical_monitor");
        GxPCallerContext oversightReviewer = Caller(tenantKey, "oversight-1", "idmc");
        GxPCallerContext productService = Caller(tenantKey, "svc:beacon", "beacon_service");

        Result<RandomizationSchemeResponse> drafted = await sut.Governance.DraftSchemeAsync(
            biostat,
            new RandomizationSchemeDraftRequest(
                StudyCode: studyCode,
                Method: "permuted_block",
                Arms: new Dictionary<string, int>
                {
                    ["ARM-ACTIVE-100"] = 1,
                    ["ARM-PLACEBO"] = 1,
                },
                BlockSizes: [2],
                SlotsPerStratum: 4),
            "Initial blinded randomization scheme setup",
            ct);
        drafted.IsSuccess.Should().BeTrue();
        drafted.Value!.ArmCount.Should().Be(2);

        Result<RandomizationSchemeResponse> approved = await sut.Governance.ApproveSchemeAsync(
            approver,
            drafted.Value.Id,
            "Second-person scheme approval",
            ct);
        approved.IsSuccess.Should().BeTrue();

        Result<RandomizationResponse> receipt = await sut.Governance.RandomizeAsync(
            coordinator,
            "SUBJ-0001",
            new RandomizeSubjectRequest(
                StratificationFactors: null,
                SiteCode: "SITE-01",
                StudyCode: studyCode,
                ReasonForChange: "Baseline randomization visit"),
            "Baseline randomization visit",
            ct);

        receipt.IsSuccess.Should().BeTrue();
        receipt.Value!.RandomizationId.Should().NotBeEmpty();
        receipt.Value.Status.Should().Be("RANDOMIZED");

        // Persisted allocation stores AES-256-GCM ciphertext with zero plaintext treatment arm strings.
        AllocateSubjectAllocation storedAllocation = await sut.Db.SubjectAllocations
            .AsNoTracking()
            .SingleAsync(a => a.Id == receipt.Value.RandomizationId, ct);
        storedAllocation.ArmCiphertext.Should().StartWith("enc:v1:");
        storedAllocation.ArmCiphertext.Should().NotContain("ARM-ACTIVE-100");
        storedAllocation.ArmCiphertext.Should().NotContain("ARM-PLACEBO");

        Result<IReadOnlyList<RandomizationResponse>> blindedList = await sut.Governance.ListBlindedAllocationsAsync(coordinator, studyCode, ct);
        blindedList.IsSuccess.Should().BeTrue();
        blindedList.Value!.Should().ContainSingle(b => b.RandomizationId == receipt.Value.RandomizationId && b.SubjectCode == "SUBJ-0001");

        // Ordinary product service identity is denied EVEN IF granted the capability (bc-04 Scenario 1).
        sut.AuthorityStore.Grant(tenantKey, productService.ActorId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);
        Func<Task> serviceIdentityAct = () => sut.Vault.ExecuteEmergencyUnblindingAsync(
            productService,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.Value.RandomizationId, "svc:beacon",
                "Service identity attempting unblinding",
                "MFA-SVC-001", "Service attempt"),
            ct);
        await serviceIdentityAct.Should().ThrowAsync<UnauthorizedAccessException>();

        // Unauthorized human caller without allocate.unblind.emergency is rejected and recorded in append-only attempt evidence.
        Func<Task> unauthorizedAct = () => sut.Vault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.Value.RandomizationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE requiring immediate treatment identification",
                "MFA-STEPUP-998877", "Emergency SAE unblinding"),
            ct);
        await unauthorizedAct.Should().ThrowAsync<UnauthorizedAccessException>();

        List<AllocateUnblindingAttempt> deniedAttempts = await sut.Db.UnblindingAttempts
            .AsNoTracking()
            .Where(a => a.AllocationId == receipt.Value.RandomizationId && a.Outcome == AllocateUnblindingAttempt.OutcomeUnauthorized)
            .ToListAsync(ct);
        deniedAttempts.Should().HaveCount(2);
        deniedAttempts.Select(a => a.ActorId).Should().Contain(["svc:beacon", "med-monitor-1"]);
        deniedAttempts.Should().OnlyContain(a =>
            !a.FailureCode.Contains("ARM-ACTIVE-100", StringComparison.Ordinal)
            && !a.FailureCode.Contains("ARM-PLACEBO", StringComparison.Ordinal)
            && !a.FailureDetail.Contains("ARM-ACTIVE-100", StringComparison.Ordinal)
            && !a.FailureDetail.Contains("ARM-PLACEBO", StringComparison.Ordinal));

        // Grant explicit emergency unblinding authority to medical monitor.
        sut.AuthorityStore.Grant(tenantKey, medicalMonitor.ActorId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);

        // Missing step-up token, justification, or reason must fail.
        Func<Task> missingStepUp = () => sut.Vault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.Value.RandomizationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE", "   ", "Emergency SAE unblinding"),
            ct);
        await missingStepUp.Should().ThrowAsync<ArgumentException>();

        Func<Task> missingJustification = () => sut.Vault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.Value.RandomizationId, "Dr. Safety Monitor",
                "", "MFA-STEPUP-998877", "Emergency SAE unblinding"),
            ct);
        await missingJustification.Should().ThrowAsync<ArgumentException>();

        Func<Task> missingReason = () => sut.Vault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.Value.RandomizationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE", "MFA-STEPUP-998877", ""),
            ct);
        await missingReason.Should().ThrowAsync<ArgumentException>();

        // Valid authorized emergency unblinding succeeds with Part 11 signature + Merkle chain.
        sut.Clock.Advance(TimeSpan.FromMinutes(15));
        EmergencyUnblindingReceipt unblinded = await sut.Vault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.Value.RandomizationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE requiring immediate treatment identification",
                "MFA-STEPUP-998877", "Emergency SAE unblinding",
                PolicyVersion: "policy-v2.1",
                ApprovalsSummary: "Medical Monitor + PI Dual Approval"),
            ct);

        unblinded.AllocationId.Should().Be(receipt.Value.RandomizationId);
        unblinded.SubjectCode.Should().Be("SUBJ-0001");
        unblinded.TreatmentArmCode.Should().BeOneOf("ARM-ACTIVE-100", "ARM-PLACEBO");
        unblinded.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        unblinded.SignatureHash.Should().HaveLength(64);
        unblinded.AuditBlockHash.Should().HaveLength(64);

        // Verify immutable unblinding event, granted attempt, and durable opaque notification were atomically committed before disclosure.
        AllocateUnblindingEvent persistedEvent = await sut.Db.UnblindingEvents
            .AsNoTracking()
            .SingleAsync(e => e.Id == unblinded.UnblindingEventId, ct);
        persistedEvent.AllocationId.Should().Be(receipt.Value.RandomizationId);
        persistedEvent.SignerDisplayName.Should().Be("Dr. Safety Monitor");
        persistedEvent.SubjectCode.Should().Be("SUBJ-0001");
        persistedEvent.PolicyVersion.Should().Be("policy-v2.1");

        AllocateUnblindingAttempt grantedAttempt = await sut.Db.UnblindingAttempts
            .AsNoTracking()
            .SingleAsync(a => a.AllocationId == receipt.Value.RandomizationId && a.Outcome == AllocateUnblindingAttempt.OutcomeGranted, ct);
        grantedAttempt.ActorId.Should().Be(medicalMonitor.ActorId);

        AllocateUnblindingNotification persistedNotification = await sut.Db.UnblindingNotifications
            .AsNoTracking()
            .SingleAsync(n => n.UnblindingEventId == unblinded.UnblindingEventId, ct);
        persistedNotification.Status.Should().Be(AllocateUnblindingNotification.StatusPending);
        persistedNotification.OpaqueReference.Should().Be($"unblinding-event:{unblinded.UnblindingEventId:D}");
        persistedNotification.OpaqueReference.Should().NotContain("ARM-ACTIVE-100");
        persistedNotification.OpaqueReference.Should().NotContain("ARM-PLACEBO");
        persistedNotification.DueByUtc.Should().Be(persistedNotification.CommittedAtUtc.AddSeconds(60));

        // Restricted evidence retrieval re-evaluates current oversight authority (bc-04 Scenario 5).
        Func<Task> ungrantedOversight = () => sut.Vault.GetRestrictedEvidenceAsync(oversightReviewer, unblinded.UnblindingEventId, ct);
        await ungrantedOversight.Should().ThrowAsync<UnauthorizedAccessException>();

        sut.AuthorityStore.Grant(tenantKey, oversightReviewer.ActorId, AllocateUnblindingVault.UnblindingOversightReadCapability, studyCode);
        RestrictedUnblindingEvidence? evidence = await sut.Vault.GetRestrictedEvidenceAsync(oversightReviewer, unblinded.UnblindingEventId, ct);
        evidence.Should().NotBeNull();
        evidence!.UnblindingEventId.Should().Be(unblinded.UnblindingEventId);
        evidence.SubjectCode.Should().Be("SUBJ-0001");
        evidence.PolicyVersion.Should().Be("policy-v2.1");
        evidence.ApprovalsSummary.Should().Be("Medical Monitor + PI Dual Approval");

        sut.AuthorityStore.Revoke(tenantKey, oversightReviewer.ActorId, AllocateUnblindingVault.UnblindingOversightReadCapability, studyCode);
        Func<Task> revokedOversight = () => sut.Vault.GetRestrictedEvidenceAsync(oversightReviewer, unblinded.UnblindingEventId, ct);
        await revokedOversight.Should().ThrowAsync<UnauthorizedAccessException>();

        // Verify dispatcher retries with distinct DeliveryOperationId and delivers opaque payload.
        var sink = new RecordingNotificationSink(failFirstAttempt: true);
        var dispatcher = new AllocateUnblindingNotificationDispatcher(
            sut.Db,
            sink,
            sut.Clock,
            sut.Audit,
            NullLogger<AllocateUnblindingNotificationDispatcher>.Instance);

        (await dispatcher.DispatchPendingAsync(ct)).Should().Be(0);
        sink.DeliveredMessages.Should().HaveCount(1);
        Guid firstOpId = sink.DeliveredMessages[0].DeliveryOperationId;

        sut.Clock.Advance(TimeSpan.FromSeconds(5));
        (await dispatcher.DispatchPendingAsync(ct)).Should().Be(1);
        sink.DeliveredMessages.Should().HaveCount(2);
        Guid secondOpId = sink.DeliveredMessages[1].DeliveryOperationId;
        secondOpId.Should().NotBe(firstOpId, "each notification retry must carry a distinct DeliveryOperationId");

        AllocateUnblindingNotification dispatched = await sut.Db.UnblindingNotifications
            .AsNoTracking()
            .SingleAsync(n => n.Id == persistedNotification.Id, ct);
        dispatched.Status.Should().Be(AllocateUnblindingNotification.StatusDispatched);
        dispatched.AttemptCount.Should().Be(2);
        dispatched.LastDeliveryAttemptId.Should().Be(secondOpId);
        dispatched.DispatchedAtUtc.Should().NotBeNull();

        GxPAuditVerificationResult chain = sut.Audit.VerifyChain(tenantKey);
        chain.IsValid.Should().BeTrue();
        chain.VerifiedCount.Should().BeGreaterThanOrEqualTo(3);
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    public async Task RandomizeAsync_UsesCsprngPermutedBlockWithExactBalanceAndNonModuloDistribution()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        const string studyCode = "STUDY-CSPRNG-01";
        GxPCallerContext drafter = Caller(tenantKey, "biostat-drafter", "unblinded_statistician");
        GxPCallerContext approver = Caller(tenantKey, "biostat-approver", "unblinded_statistician");
        GxPCallerContext coordinator = Caller(tenantKey, "irt-coord-csprng", "investigator");

        Result<RandomizationSchemeResponse> drafted = await sut.Governance.DraftSchemeAsync(
            drafter,
            new RandomizationSchemeDraftRequest(
                studyCode,
                "permuted_block",
                new Dictionary<string, int>(StringComparer.Ordinal) { ["ARM-A"] = 1, ["ARM-B"] = 1 },
                BlockSizes: [4],
                SlotsPerStratum: 40),
            "CSPRNG permuted block balance test",
            ct);
        drafted.IsSuccess.Should().BeTrue();

        Result<RandomizationSchemeResponse> approved = await sut.Governance.ApproveSchemeAsync(
            approver,
            drafted.Value!.Id,
            "Approve CSPRNG scheme",
            ct);
        approved.IsSuccess.Should().BeTrue();

        var assignedArms = new List<string>(40);
        for (int i = 1; i <= 40; i++)
        {
            string subjectCode = $"SUBJ-CSPRNG-{i:D3}";
            Result<RandomizationResponse> receipt = await sut.Governance.RandomizeAsync(
                coordinator,
                subjectCode,
                new RandomizeSubjectRequest(StudyCode: studyCode),
                "Randomize participant",
                ct);
            receipt.IsSuccess.Should().BeTrue();

            RevealedAllocation? revealed = await sut.Governance.RevealAsync(approver, subjectCode, ct);
            revealed.Should().NotBeNull();
            assignedArms.Add(revealed!.Arm);
        }

        // Every block of 4 must have exact 2:2 balance.
        for (int block = 0; block < 10; block++)
        {
            List<string> slice = assignedArms.Skip(block * 4).Take(4).ToList();
            slice.GroupBy(arm => arm).Should().HaveCount(2);
            slice.GroupBy(arm => arm).Should().OnlyContain(g => g.Count() == 2);
        }

        // Must not be deterministic strict alternating modulo-2 across all 40 assignments (probability 2 / 6^10 < 1e-7).
        bool strictlyAlternating = true;
        for (int i = 1; i < assignedArms.Count; i++)
        {
            if (string.Equals(assignedArms[i], assignedArms[i - 1], StringComparison.Ordinal))
            {
                strictlyAlternating = false;
                break;
            }
        }

        strictlyAlternating.Should().BeFalse("CSPRNG permuted-block randomization must not collapse to deterministic modulo alternation");
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    public async Task UnblindingNotificationDispatcher_MarksFailedAndAuditsOversightWhenSlaBreached()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        string studyCode = studyKey.ToString();

        GxPCallerContext biostat = Caller(tenantKey, "biostat-2", "unblinded_statistician");
        GxPCallerContext approver = Caller(tenantKey, "lead-3", "unblinded_statistician");
        GxPCallerContext coordinator = Caller(tenantKey, "irt-coordinator-2", "irt_coordinator");
        GxPCallerContext monitor = Caller(tenantKey, "med-monitor-2", "medical_monitor");
        sut.AuthorityStore.Grant(tenantKey, monitor.ActorId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);

        Result<RandomizationSchemeResponse> scheme = await sut.Governance.DraftSchemeAsync(
            biostat,
            new RandomizationSchemeDraftRequest(
                studyCode, "permuted_block",
                new Dictionary<string, int> { ["ARM-A"] = 1, ["ARM-B"] = 1 },
                BlockSizes: [2], SlotsPerStratum: 4),
            "Setup",
            ct);
        await sut.Governance.ApproveSchemeAsync(approver, scheme.Value!.Id, "Approve", ct);
        Result<RandomizationResponse> allocation = await sut.Governance.RandomizeAsync(
            coordinator,
            "SUBJ-SLA-01",
            new RandomizeSubjectRequest(
                StratificationFactors: null,
                SiteCode: "SITE-01",
                StudyCode: studyCode,
                ReasonForChange: "Randomize"),
            "Randomize",
            ct);
        allocation.IsSuccess.Should().BeTrue();

        EmergencyUnblindingReceipt unblinded = await sut.Vault.ExecuteEmergencyUnblindingAsync(
            monitor,
            new EmergencyUnblindingRequest(tenantKey, studyKey, allocation.Value!.RandomizationId, "Dr. Monitor", "SAE", "TOKEN-1", "Unblind"),
            ct);

        // Advance past the 60-second SLA and simulate sink outage.
        sut.Clock.Advance(TimeSpan.FromSeconds(65));
        var failingSink = new RecordingNotificationSink(failAlways: true);
        var dispatcher = new AllocateUnblindingNotificationDispatcher(
            sut.Db,
            failingSink,
            sut.Clock,
            sut.Audit,
            NullLogger<AllocateUnblindingNotificationDispatcher>.Instance);

        (await dispatcher.DispatchPendingAsync(ct)).Should().Be(0);

        AllocateUnblindingNotification failed = await sut.Db.UnblindingNotifications
            .AsNoTracking()
            .SingleAsync(n => n.UnblindingEventId == unblinded.UnblindingEventId, ct);
        failed.Status.Should().Be(AllocateUnblindingNotification.StatusFailed);
        failed.FailedAtUtc.Should().NotBeNull();
        failed.LastError.Should().Contain("Simulated sink outage");
        sut.Audit.GetChain(tenantKey, "AllocateUnblindingNotification")
            .Should().ContainSingle(e => e.Action == "UNBLINDING_NOTIFICATION_FAILED");
    }

    private sealed class RecordingNotificationSink(bool failFirstAttempt = false, bool failAlways = false) : IAllocateUnblindingNotificationSink
    {
        public List<OpaqueUnblindingNotificationMessage> DeliveredMessages { get; } = [];

        public Task DeliverAsync(OpaqueUnblindingNotificationMessage message, CancellationToken cancellationToken = default)
        {
            DeliveredMessages.Add(message);
            if (failAlways || (failFirstAttempt && DeliveredMessages.Count == 1))
            {
                throw new InvalidOperationException("Simulated sink outage.");
            }

            return Task.CompletedTask;
        }
    }

    [Fact]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task SupplyCustodyLifecycle_SeedEncryptedArmValidateAndReconcile_ProtectsTreatmentArmAtRest()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        GxPCallerContext pharmacist = Caller(tenantKey, "site-pharmacist-1", "site_pharmacist");

        IReadOnlyList<IpKitInventoryResponse> seeded = await sut.IpKits.SeedSiteInventoryAsync(
            pharmacist,
            "STUDY-CUSTODY-01",
            "SITE-01",
            [new IpKitSeedItem("KIT-SUPPLY-101", "LOT-2026-A", sut.Clock.UtcNow.AddDays(180), "AVAILABLE", null, null, "ARM-SECRET-100")],
            "Site depot receipt verified",
            ct);
        seeded.Should().ContainSingle(k => k.KitNumber == "KIT-SUPPLY-101" && k.Status == "AVAILABLE");

        AllocateIpKitItem storedKit = await sut.Db.IpKitInventoryItems.AsNoTracking()
            .SingleAsync(k => k.KitNumber == "KIT-SUPPLY-101", ct);
        storedKit.TreatmentArm.Should().NotBeNull();
        storedKit.TreatmentArm!.Should().StartWith("enc:v1:");
        storedKit.TreatmentArm.Should().NotContain("ARM-SECRET-100");

        IpKitScanValidateResponse scan = await sut.IpKits.ValidateScannedBarcodeAsync(
            pharmacist,
            new IpKitScanValidateRequest("KIT-SUPPLY-101", "STUDY-CUSTODY-01", "SITE-01", "LOT-2026-A"),
            ct);
        scan.IsValid.Should().BeTrue();

        IpKitReconciliationBatchResponse reconciled = await sut.IpKits.ProcessBatchReconciliationAsync(
            pharmacist,
            new IpKitBatchReconciliationRequest(
                "STUDY-CUSTODY-01",
                "SITE-01",
                [new IpKitItemReconcileRequest("KIT-SUPPLY-101", "LOT-2026-A", "LOT-2026-A", 0.0, 0.0, "RETURNED_USED", "Returned empty blister pack reconciled")]),
            ct);
        reconciled.TotalKits.Should().Be(1);
        reconciled.Certificate.DigitalSignature.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-4")]
    public void AllocateDbContextAndMigration_EnforceForcedTenantRlsBlindingRoleBarrierAndImmutabilityTriggers()
    {
        DbContextOptions<AllocateDbContext> options = new DbContextOptionsBuilder<AllocateDbContext>()
            .UseNpgsql("Host=localhost;Database=cadence_allocate_model_test")
            .Options;

        using var context = new AllocateDbContext(options);
        context.SchemaName.Should().Be("allocate");

        IMigrationsAssembly migrations = context.GetService<IMigrationsAssembly>();
        string provider = context.Database.ProviderName!;
        string sql = string.Join(
            Environment.NewLine,
            migrations.Migrations.Values
                .SelectMany(type => migrations.CreateMigration(type, provider).UpOperations.OfType<SqlOperation>())
                .Select(op => op.Sql));

        foreach (string table in new[]
        {
            "audit_log_entries",
            "allocate_randomization_schemes",
            "allocate_treatment_arms",
            "allocate_randomization_allocations",
            "allocate_unblinding_events",
            "allocate_unblinding_attempts",
            "allocate_unblinding_notifications",
            "allocate_supply_kits",
            "randomization_schemes",
            "randomization_list_slots",
            "randomization_allocations",
            "ip_kit_inventory_items",
        })
        {
            sql.Should().Contain(GxPTenantRlsSql.EnableForTenantColumn("allocate", table));
        }

        sql.Should().Contain(AllocateBlindingIsolationSql.AllocateRoleName);
        sql.Should().Contain("REVOKE ALL ON SCHEMA \"allocate\" FROM PUBLIC;");
        sql.Should().Contain("cadence_blueprint_role");
        sql.Should().Contain("cadence_vigil_role");
        sql.Should().Contain("cadence_lens_role");
        sql.Should().Contain("AS RESTRICTIVE");
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_treatment_arms"));
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_randomization_allocations"));
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_unblinding_events"));
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_unblinding_attempts"));
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_unblinding_notifications"));
        sql.Should().Contain("trg_allocate_allocations_immutable");
        sql.Should().Contain("trg_allocate_unblinding_events_immutable");
        sql.Should().Contain("trg_allocate_unblinding_attempts_immutable");

        foreach (Type entityType in new[]
        {
            typeof(AllocateRandomizationScheme),
            typeof(AllocateTreatmentArm),
            typeof(AllocateRandomizationAllocation),
            typeof(AllocateUnblindingEvent),
            typeof(AllocateUnblindingAttempt),
            typeof(AllocateUnblindingNotification),
            typeof(AllocateSupplyKit),
        })
        {
            typeof(IGxPAuditable).IsAssignableFrom(entityType).Should().BeTrue();
            var efEntity = context.Model.FindEntityType(entityType);
            efEntity.Should().NotBeNull();
            efEntity!.GetSchema().Should().Be("allocate");
            efEntity.FindProperty("TenantId")!.GetColumnName().Should().Be("tenant_id");
            efEntity.FindProperty(nameof(IGxPAuditable.VersionIndex))!.IsConcurrencyToken.Should().BeTrue();
            efEntity.GetForeignKeys().Should().OnlyContain(fk => fk.DeleteBehavior == DeleteBehavior.Restrict);
        }
    }
}
