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
        "Dose",
    ];

    private sealed record Sut(
        AllocateSchemeGovernanceService Randomization,
        AllocateUnblindingVault UnblindingVault,
        AllocateIpKitService Supply,
        AllocateDbContext Db,
        FakeGxPClock Clock,
        IGxPMerkleAuditService Audit,
        IGxPAuthorityEvaluator AuthorityEvaluator,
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
        IAllocationProtector protector = AllocateTestHelper.CreateProtector();
        var scopeGuard = new PermissiveScopeGuard();
        var writeLock = new AllowAllWriteLock();

        return new Sut(
            new AllocateSchemeGovernanceService(db, protector, scopeGuard, clock, writeLock),
            new AllocateUnblindingVault(clock, audit, signatures, evaluator, scopeGuard, db, protector),
            new AllocateIpKitService(db, scopeGuard, clock, writeLock, protector),
            db,
            clock,
            audit,
            evaluator,
            authorityStore);
    }

    private static GxPCallerContext Caller(
        ClinicalTenantId tenantKey,
        string actorId,
        params string[] roles) =>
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
        Type[] blindedTypes =
        [
            typeof(RandomizationResponse),
            typeof(RestrictedUnblindingEvidence),
            typeof(IpKitInventoryResponse),
        ];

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
                            "{0}.{1} must never expose treatment arm or drug fields on blinded contracts",
                            contractType.Name,
                            property.Name);
                }
            }
        }

        // RandomizationSchemeResponse exposes only ArmCount (int), never plaintext Arms ratios.
        PropertyInfo[] schemeProps = typeof(RandomizationSchemeResponse).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        schemeProps.Should().NotContain(p => string.Equals(p.Name, "Arms", StringComparison.OrdinalIgnoreCase));
        schemeProps.Should().ContainSingle(p => p.Name == nameof(RandomizationSchemeResponse.ArmCount) && p.PropertyType == typeof(int));
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task RandomizationAndEmergencyUnblindingVault_EnforcesAuthorityServiceDenialAttemptsAndAtomicNotification()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        const string studyCode = "STUDY-PHASE3-01";
        const string subjectCode = "SUBJ-0001";

        GxPCallerContext biostat = Caller(tenantKey, "biostat-1", "biostatistician");
        GxPCallerContext approver = Caller(tenantKey, "med-lead-1", "medical_monitor");
        GxPCallerContext coordinator = Caller(tenantKey, "irt-coordinator-1", "irt_coordinator");
        GxPCallerContext medicalMonitor = Caller(tenantKey, "med-monitor-1", "medical_monitor");
        GxPCallerContext oversightReviewer = Caller(tenantKey, "safety-oversight-1", "safety_officer");

        // 1. Draft and second-person approve randomization scheme.
        Result<RandomizationSchemeResponse> draft = await sut.Randomization.DraftSchemeAsync(
            biostat,
            new RandomizationSchemeDraftRequest(
                StudyCode: studyCode,
                Method: "permuted_block",
                Arms: new Dictionary<string, int> { ["ARM-ACTIVE-100"] = 1, ["ARM-PLACEBO"] = 1 },
                BlockSizes: [4],
                SlotsPerStratum: 8,
                RequiresKit: true),
            "Initial blinded randomization scheme setup",
            ct);
        draft.IsSuccess.Should().BeTrue();
        draft.Value!.ArmCount.Should().Be(2);

        Result<RandomizationSchemeResponse> approved = await sut.Randomization.ApproveSchemeAsync(
            approver, draft.Value.Id, "Second-person scheme approval", ct);
        approved.IsSuccess.Should().BeTrue();

        // 2. Seed encrypted IP kits for both arms so arm-matched dispensing works.
        await sut.Supply.SeedSiteInventoryAsync(
            coordinator,
            studyCode,
            "SITE-01",
            [
                new IpKitSeedItem("KIT-BLIND-0001", "LOT-A1", sut.Clock.UtcNow.AddDays(180), "AVAILABLE", null, null, "ARM-ACTIVE-100"),
                new IpKitSeedItem("KIT-BLIND-0002", "LOT-P1", sut.Clock.UtcNow.AddDays(180), "AVAILABLE", null, null, "ARM-PLACEBO"),
            ],
            "Seed initial blinded kit inventory",
            ct);

        // 3. Randomize subject and verify encrypted storage at rest.
        Result<RandomizationResponse> randomized = await sut.Randomization.RandomizeAsync(
            coordinator,
            subjectCode,
            new RandomizeSubjectRequest(SiteCode: "SITE-01", StudyCode: studyCode),
            "Baseline randomization visit",
            ct);
        randomized.IsSuccess.Should().BeTrue();
        Guid allocationId = randomized.Value!.RandomizationId;

        AllocateSubjectAllocation storedAllocation = await sut.Db.SubjectAllocations
            .AsNoTracking()
            .SingleAsync(a => a.Id == allocationId, ct);
        storedAllocation.ArmCiphertext.Should().StartWith("enc:v1:");
        storedAllocation.ArmCiphertext.Should().NotContain("ARM-ACTIVE-100");
        storedAllocation.ArmCiphertext.Should().NotContain("ARM-PLACEBO");

        // 4. Ordinary product service identity and participant must be denied even if wildcard or explicit grant exists.
        GxPCallerContext serviceIdentity = Caller(tenantKey, "service:folio-worker", "service");
        sut.AuthorityStore.Grant(tenantKey, serviceIdentity.ActorId, "*", "*");
        sut.AuthorityStore.Grant(tenantKey, serviceIdentity.ActorId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);
        (await sut.AuthorityEvaluator.IsAuthorizedAsync(serviceIdentity, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode, ct))
            .Should().BeFalse("ordinary product service identities must never receive blinding/unblinding authority");
        (await sut.AuthorityEvaluator.IsAuthorizedAsync(serviceIdentity, "allocate.treatment_arm.read", studyCode, ct))
            .Should().BeFalse();

        Func<Task> serviceUnblindAct = () => sut.UnblindingVault.ExecuteEmergencyUnblindingAsync(
            serviceIdentity,
            new EmergencyUnblindingRequest(
                tenantKey, studyCode, allocationId, "service:folio-worker",
                "Service attempt", "SIG-SVC-1", "Unauthorized service attempt"),
            ct);
        await serviceUnblindAct.Should().ThrowAsync<UnauthorizedAccessException>();

        // 5. Wildcard capability grant '*' must never satisfy allocate.unblind.* for human users either.
        sut.AuthorityStore.Grant(tenantKey, medicalMonitor.ActorId, "*", studyCode);
        (await sut.AuthorityEvaluator.IsAuthorizedAsync(medicalMonitor, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode, ct))
            .Should().BeFalse("wildcard '*' grants must not satisfy restricted unblinding capabilities");

        Func<Task> unauthorizedAct = () => sut.UnblindingVault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyCode, allocationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE requiring immediate treatment identification",
                "MFA-STEPUP-998877", "Emergency SAE unblinding"),
            ct);
        await unauthorizedAct.Should().ThrowAsync<UnauthorizedAccessException>();

        // Failed attempts were recorded in append-only allocate_unblinding_attempts.
        List<AllocateUnblindingAttempt> failedAttempts = await sut.Db.UnblindingAttempts
            .AsNoTracking()
            .ToListAsync(ct);
        failedAttempts.Should().HaveCountGreaterThanOrEqualTo(2);
        failedAttempts.Should().Contain(a => a.ActorId == "service:folio-worker" && a.Outcome == AllocateUnblindingAttempt.OutcomeDenied);
        failedAttempts.Should().Contain(a => a.ActorId == "med-monitor-1" && a.Outcome == AllocateUnblindingAttempt.OutcomeDenied);

        // 6. Grant explicit emergency unblinding authority to medical monitor.
        sut.AuthorityStore.Grant(tenantKey, medicalMonitor.ActorId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);

        // Missing step-up token, justification, or reason must fail and record attempt.
        Func<Task> missingStepUp = () => sut.UnblindingVault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(tenantKey, studyCode, allocationId, "Dr. Safety Monitor", "Acute SAE", "   ", "Emergency SAE"),
            ct);
        await missingStepUp.Should().ThrowAsync<ArgumentException>();

        Func<Task> missingJustification = () => sut.UnblindingVault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(tenantKey, studyCode, allocationId, "Dr. Safety Monitor", "", "MFA-STEPUP-998877", "Emergency SAE"),
            ct);
        await missingJustification.Should().ThrowAsync<ArgumentException>();

        Func<Task> missingReason = () => sut.UnblindingVault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(tenantKey, studyCode, allocationId, "Dr. Safety Monitor", "Acute SAE", "MFA-STEPUP-998877", ""),
            ct);
        await missingReason.Should().ThrowAsync<ArgumentException>();

        // 7. Valid authorized emergency unblinding succeeds with Part 11 signature + atomic 60s opaque notification.
        sut.Clock.Advance(TimeSpan.FromMinutes(15));
        EmergencyUnblindingReceipt unblinded = await sut.UnblindingVault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey,
                studyCode,
                allocationId,
                "Dr. Safety Monitor",
                "Acute anaphylaxis SAE requiring immediate treatment identification",
                "MFA-STEPUP-998877",
                "Emergency SAE unblinding",
                Approvals: ["safety-lead-approval-01"]),
            ct);

        unblinded.AllocationId.Should().Be(allocationId);
        unblinded.StudyCode.Should().Be(studyCode);
        unblinded.SubjectCode.Should().Be(subjectCode);
        unblinded.TreatmentArmCode.Should().BeOneOf("ARM-ACTIVE-100", "ARM-PLACEBO");
        unblinded.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        unblinded.SignatureHash.Should().HaveLength(64);
        unblinded.AuditBlockHash.Should().HaveLength(64);
        unblinded.DisclosureExpiresAtUtc.Should().BeAfter(unblinded.UnblindedAtUtc);

        AllocateUnblindingEvent persistedEvent = await sut.Db.UnblindingEvents
            .AsNoTracking()
            .SingleAsync(e => e.Id == unblinded.UnblindingEventId, ct);
        persistedEvent.AllocationId.Should().Be(allocationId);
        persistedEvent.SignerDisplayName.Should().Be("Dr. Safety Monitor");
        persistedEvent.Decision.Should().Be("GRANTED");

        AllocateUnblindingNotification persistedNotification = await sut.Db.UnblindingNotifications
            .AsNoTracking()
            .SingleAsync(n => n.UnblindingEventId == unblinded.UnblindingEventId, ct);
        persistedNotification.Status.Should().Be(AllocateUnblindingNotification.StatusPending);
        persistedNotification.OpaqueReference.Should().Be($"unblinding-event:{unblinded.UnblindingEventId:D}");
        persistedNotification.OpaqueReference.Should().NotContain("ARM-ACTIVE-100");
        persistedNotification.OpaqueReference.Should().NotContain("ARM-PLACEBO");
        persistedNotification.DueByUtc.Should().Be(persistedNotification.CommittedAtUtc.AddSeconds(60));

        // 8. Verify dispatcher retries with distinct DeliveryOperationId and delivers opaque payload.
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

        // 9. Restricted oversight evidence re-evaluates current study & oversight authority.
        Func<Task> ungrantedOversight = () => sut.UnblindingVault.GetRestrictedEvidenceAsync(
            oversightReviewer, unblinded.UnblindingEventId, ct);
        await ungrantedOversight.Should().ThrowAsync<UnauthorizedAccessException>();

        sut.AuthorityStore.Grant(tenantKey, oversightReviewer.ActorId, AllocateUnblindingVault.OversightReadCapability, studyCode);
        RestrictedUnblindingEvidence? evidence = await sut.UnblindingVault.GetRestrictedEvidenceAsync(
            oversightReviewer, unblinded.UnblindingEventId, ct);
        evidence.Should().NotBeNull();
        evidence!.UnblindingEventId.Should().Be(unblinded.UnblindingEventId);
        evidence.Approvals.Should().Contain("safety-lead-approval-01");
        evidence.NotificationStatus.Should().Be(AllocateUnblindingNotification.StatusDispatched);

        // Revoking oversight authority immediately blocks subsequent retrieval.
        sut.AuthorityStore.Revoke(tenantKey, oversightReviewer.ActorId, AllocateUnblindingVault.OversightReadCapability, studyCode);
        Func<Task> revokedOversight = () => sut.UnblindingVault.GetRestrictedEvidenceAsync(
            oversightReviewer, unblinded.UnblindingEventId, ct);
        await revokedOversight.Should().ThrowAsync<UnauthorizedAccessException>();

        GxPAuditVerificationResult chain = sut.Audit.VerifyChain(tenantKey);
        chain.IsValid.Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    public async Task UnblindingNotificationDispatcher_MarksFailedAndAuditsOversightWhenSlaBreached()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        const string studyCode = "STUDY-SLA-01";
        GxPCallerContext biostat = Caller(tenantKey, "biostat-2", "biostatistician");
        GxPCallerContext approver = Caller(tenantKey, "approver-2", "medical_monitor");
        GxPCallerContext coordinator = Caller(tenantKey, "irt-coordinator-2", "irt_coordinator");
        GxPCallerContext monitor = Caller(tenantKey, "med-monitor-2", "medical_monitor");
        sut.AuthorityStore.Grant(tenantKey, monitor.ActorId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);

        Result<RandomizationSchemeResponse> scheme = await sut.Randomization.DraftSchemeAsync(
            biostat,
            new RandomizationSchemeDraftRequest(
                studyCode, "permuted_block",
                new Dictionary<string, int> { ["ARM-A"] = 1, ["ARM-B"] = 1 },
                BlockSizes: [2], SlotsPerStratum: 4, RequiresKit: false),
            "Setup",
            ct);
        await sut.Randomization.ApproveSchemeAsync(approver, scheme.Value!.Id, "Approve", ct);

        Result<RandomizationResponse> allocation = await sut.Randomization.RandomizeAsync(
            coordinator, "SUBJ-SLA-01", new RandomizeSubjectRequest(SiteCode: "SITE-1", StudyCode: studyCode), "Randomize", ct);

        EmergencyUnblindingReceipt unblinded = await sut.UnblindingVault.ExecuteEmergencyUnblindingAsync(
            monitor,
            new EmergencyUnblindingRequest(tenantKey, studyCode, allocation.Value!.RandomizationId, "Dr. Monitor", "SAE", "TOKEN-1", "Unblind"),
            ct);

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
    public async Task SupplyCustodyLifecycle_SeedValidateReconcile_PreservesEncryptedArmAndSignedCertificate()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        GxPCallerContext pharmacist = Caller(tenantKey, "site-pharmacist-1", "site_pharmacist");

        IReadOnlyList<IpKitInventoryResponse> seeded = await sut.Supply.SeedSiteInventoryAsync(
            pharmacist,
            "STUDY-SUPPLY-01",
            "SITE-01",
            [new IpKitSeedItem("KIT-SUPPLY-101", "LOT-2026-A", sut.Clock.UtcNow.AddDays(180), "AVAILABLE", null, null, "Active")],
            "Site depot receipt verified",
            ct);
        seeded.Should().ContainSingle(k => k.KitNumber == "KIT-SUPPLY-101" && k.Status == "AVAILABLE");

        AllocateIpKitItem persistedKit = await sut.Db.IpKitInventoryItems.AsNoTracking().SingleAsync(k => k.KitNumber == "KIT-SUPPLY-101", ct);
        persistedKit.TreatmentArm.Should().StartWith("enc:v1:");
        persistedKit.TreatmentArm.Should().NotContain("Active");

        IpKitScanValidateResponse scan = await sut.Supply.ValidateScannedBarcodeAsync(
            pharmacist, new IpKitScanValidateRequest("KIT-SUPPLY-101", "STUDY-SUPPLY-01", "SITE-01", "LOT-2026-A"), ct);
        scan.IsValid.Should().BeTrue();

        sut.Clock.Advance(TimeSpan.FromDays(14));
        IpKitReconciliationBatchResponse reconciled = await sut.Supply.ProcessBatchReconciliationAsync(
            pharmacist,
            new IpKitBatchReconciliationRequest(
                "STUDY-SUPPLY-01",
                "SITE-01",
                [new IpKitItemReconcileRequest("KIT-SUPPLY-101", "LOT-2026-A", "LOT-2026-A", 0.0, 0.0, "RETURNED_USED", "Reconciled")]),
            ct);
        reconciled.TotalKits.Should().Be(1);
        reconciled.QuarantinedKits.Should().Be(0);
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
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("randomization_schemes"));
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("randomization_list_slots"));
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("randomization_allocations"));
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("ip_kit_inventory_items"));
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
