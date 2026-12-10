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
        AllocateRandomizationService Randomization,
        AllocateUnblindingService Unblinding,
        AllocateSupplyCustodyService Supply,
        AllocateDbContext Db,
        FakeGxPClock Clock,
        IGxPMerkleAuditService<AllocateDbContext> Audit,
        IGxPAuthorityStore AuthorityStore);

    private static Sut CreateSut()
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        IGxPMerkleAuditService<AllocateDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AllocateDbContext>>();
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

        return new Sut(
            new AllocateRandomizationService(clock, audit, db, protector),
            new AllocateUnblindingService(clock, audit, signatures, evaluator, db, protector),
            new AllocateSupplyCustodyService(clock, audit, db),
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
        Type[] blindedTypes = [typeof(RandomizationReceipt), typeof(BlindedAllocationSummary)];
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
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task RandomizationAndEmergencyUnblinding_EnforcesBlindingAuthorityStepUpSignatureAndMerkleAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        GxPCallerContext randomizationCoordinator = Caller(tenantKey, "irt-coordinator-1", "irt_coordinator");
        GxPCallerContext medicalMonitor = Caller(tenantKey, "med-monitor-1", "medical_monitor");

        RandomizationSchemeSummary scheme = await sut.Randomization.RegisterSchemeAsync(
            randomizationCoordinator,
            new RandomizationSchemeRegistration(
                tenantKey,
                studyKey,
                "SCHEME-PHASE3-01",
                BlockSize: 4,
                Arms:
                [
                    new TreatmentArmDefinition("ARM-ACTIVE-100", "Investigational Drug 100mg", 1),
                    new TreatmentArmDefinition("ARM-PLACEBO", "Matching Placebo", 1),
                ],
                ReasonForChange: "Initial blinded randomization scheme setup"),
            ct);

        RandomizationReceipt receipt = await sut.Randomization.AssignParticipantAsync(
            randomizationCoordinator,
            new RandomizationAssignmentRequest(
                tenantKey,
                studyKey,
                scheme.SchemeId,
                participantKey,
                StratumKey: "STRATUM-ADULT-US",
                KitReference: "KIT-BLIND-0001",
                ReasonForChange: "Baseline randomization visit"),
            ct);

        receipt.AllocationId.Should().NotBeEmpty();
        receipt.KitReference.Should().Be("KIT-BLIND-0001");
        receipt.SequenceNumber.Should().Be(1);
        receipt.AuditBlockHash.Should().HaveLength(64);

        // Persisted treatment arms and allocation store AES-256-GCM ciphertext with zero plaintext treatment arm strings.
        List<AllocateTreatmentArm> storedArms = await sut.Db.TreatmentArms
            .AsNoTracking()
            .Where(a => a.SchemeId == scheme.SchemeId)
            .ToListAsync(ct);
        storedArms.Should().HaveCount(2);
        storedArms.Should().OnlyContain(a =>
            a.ArmCode.StartsWith("enc:v1:", StringComparison.Ordinal)
            && a.ArmLabel.StartsWith("enc:v1:", StringComparison.Ordinal)
            && !a.ArmCode.Contains("ARM-ACTIVE-100", StringComparison.Ordinal)
            && !a.ArmCode.Contains("ARM-PLACEBO", StringComparison.Ordinal)
            && !a.ArmLabel.Contains("Investigational Drug", StringComparison.Ordinal));

        AllocateRandomizationAllocation storedAllocation = await sut.Db.RandomizationAllocations
            .AsNoTracking()
            .SingleAsync(a => a.Id == receipt.AllocationId, ct);
        storedAllocation.ArmCiphertext.Should().StartWith("enc:v1:");
        storedAllocation.ArmCiphertext.Should().NotContain("ARM-ACTIVE-100");
        storedAllocation.ArmCiphertext.Should().NotContain("Investigational Drug 100mg");
        storedAllocation.ArmCiphertext.Should().NotContain("ARM-PLACEBO");

        IReadOnlyList<BlindedAllocationSummary> blindedList = await sut.Randomization.ListBlindedAllocationsAsync(tenantKey, studyKey, ct);
        blindedList.Should().ContainSingle(b => b.AllocationId == receipt.AllocationId && b.KitReference == "KIT-BLIND-0001");

        // Unauthorized caller without allocate.unblind.emergency is rejected and recorded in restricted attempts evidence.
        Func<Task> unauthorizedAct = () => sut.Unblinding.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.AllocationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE requiring immediate treatment identification",
                "MFA-STEPUP-998877", "Emergency SAE unblinding"),
            ct);
        await unauthorizedAct.Should().ThrowAsync<UnauthorizedAccessException>();

        AllocateUnblindingAttempt unauthorizedAttempt = await sut.Db.UnblindingAttempts
            .AsNoTracking()
            .SingleAsync(a => a.TenantId == tenantKey && a.StudyKey == studyKey, ct);
        unauthorizedAttempt.Outcome.Should().Be("UNAUTHORIZED");
        unauthorizedAttempt.ActorId.Should().Be(medicalMonitor.ActorId);
        unauthorizedAttempt.FailureDetail.Should().NotContain("ARM-ACTIVE-100").And.NotContain("ARM-PLACEBO");

        // Grant explicit emergency unblinding authority to medical monitor.
        sut.AuthorityStore.Grant(tenantKey, medicalMonitor.ActorId, AllocateUnblindingService.EmergencyUnblindCapability, studyKey.ToString());

        // Missing step-up token, justification, or reason must fail.
        Func<Task> missingStepUp = () => sut.Unblinding.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.AllocationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE", "   ", "Emergency SAE unblinding"),
            ct);
        await missingStepUp.Should().ThrowAsync<ArgumentException>();

        Func<Task> missingJustification = () => sut.Unblinding.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.AllocationId, "Dr. Safety Monitor",
                "", "MFA-STEPUP-998877", "Emergency SAE unblinding"),
            ct);
        await missingJustification.Should().ThrowAsync<ArgumentException>();

        Func<Task> missingReason = () => sut.Unblinding.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.AllocationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE", "MFA-STEPUP-998877", ""),
            ct);
        await missingReason.Should().ThrowAsync<ArgumentException>();

        // Valid authorized emergency unblinding succeeds with Part 11 signature + Merkle chain.
        sut.Clock.Advance(TimeSpan.FromMinutes(15));
        EmergencyUnblindingReceipt unblinded = await sut.Unblinding.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.AllocationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE requiring immediate treatment identification",
                "MFA-STEPUP-998877", "Emergency SAE unblinding"),
            ct);

        unblinded.AllocationId.Should().Be(receipt.AllocationId);
        unblinded.ParticipantKey.Should().Be(participantKey);
        unblinded.TreatmentArmCode.Should().BeOneOf("ARM-ACTIVE-100", "ARM-PLACEBO");
        unblinded.TreatmentArmLabel.Should().Be(
            unblinded.TreatmentArmCode == "ARM-ACTIVE-100" ? "Investigational Drug 100mg" : "Matching Placebo");
        unblinded.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        unblinded.SignatureHash.Should().HaveLength(64);
        unblinded.AuditBlockHash.Should().HaveLength(64);

        // Oversight recipient must re-establish current authority before opening restricted evidence via opaque reference.
        GxPCallerContext oversight = Caller(tenantKey, "safety-oversight-1", "medical_monitor");
        Func<Task> unauthEvidence = () => sut.Unblinding.GetRestrictedUnblindingEvidenceAsync(
            oversight, studyKey, unblinded.UnblindingEventId, ct);
        await unauthEvidence.Should().ThrowAsync<UnauthorizedAccessException>();

        sut.AuthorityStore.Grant(tenantKey, oversight.ActorId, AllocateUnblindingService.EvidenceReadCapability, studyKey.ToString());
        RestrictedUnblindingEvidenceSummary evidence = await sut.Unblinding.GetRestrictedUnblindingEvidenceAsync(
            oversight, studyKey, unblinded.UnblindingEventId, ct);
        evidence.UnblindingEventId.Should().Be(unblinded.UnblindingEventId);
        evidence.SignerDisplayName.Should().Be("Dr. Safety Monitor");

        sut.AuthorityStore.Revoke(tenantKey, oversight.ActorId, AllocateUnblindingService.EvidenceReadCapability, studyKey.ToString());
        Func<Task> revokedEvidence = () => sut.Unblinding.GetRestrictedUnblindingEvidenceAsync(
            oversight, studyKey, unblinded.UnblindingEventId, ct);
        await revokedEvidence.Should().ThrowAsync<UnauthorizedAccessException>();

        // Verify immutable unblinding event and durable opaque notification were atomically committed before disclosure.
        AllocateUnblindingEvent persistedEvent = await sut.Db.UnblindingEvents
            .AsNoTracking()
            .SingleAsync(e => e.Id == unblinded.UnblindingEventId, ct);
        persistedEvent.AllocationId.Should().Be(receipt.AllocationId);
        persistedEvent.SignerDisplayName.Should().Be("Dr. Safety Monitor");

        AllocateUnblindingNotification persistedNotification = await sut.Db.UnblindingNotifications
            .AsNoTracking()
            .SingleAsync(n => n.UnblindingEventId == unblinded.UnblindingEventId, ct);
        persistedNotification.Status.Should().Be(AllocateUnblindingNotification.StatusPending);
        persistedNotification.OpaqueReference.Should().Be($"unblinding-event:{unblinded.UnblindingEventId:D}");
        persistedNotification.OpaqueReference.Should().NotContain("ARM-ACTIVE-100");
        persistedNotification.OpaqueReference.Should().NotContain("Investigational Drug");
        persistedNotification.DueByUtc.Should().Be(persistedNotification.CommittedAtUtc.AddSeconds(60));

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

        GxPAuditVerificationResult chain = await sut.Audit.VerifyChainAsync(tenantKey, cancellationToken: ct);
        chain.IsValid.Should().BeTrue();
        chain.VerifiedCount.Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    public async Task AssignParticipantAsync_UsesCsprngPermutedBlockWithExactBalanceAndNonModuloDistribution()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext coordinator = Caller(tenantKey, "irt-coord-csprng", "irt_coordinator");

        RandomizationSchemeSummary scheme = await sut.Randomization.RegisterSchemeAsync(
            coordinator,
            new RandomizationSchemeRegistration(
                tenantKey,
                studyKey,
                "SCHEME-CSPRNG-01",
                BlockSize: 4,
                Arms:
                [
                    new TreatmentArmDefinition("ARM-A", "Active", 1),
                    new TreatmentArmDefinition("ARM-B", "Placebo", 1),
                ],
                ReasonForChange: "CSPRNG permuted block balance test"),
            ct);

        var assignedArmIds = new List<Guid>(40);
        for (int i = 1; i <= 40; i++)
        {
            RandomizationReceipt receipt = await sut.Randomization.AssignParticipantAsync(
                coordinator,
                new RandomizationAssignmentRequest(
                    tenantKey,
                    studyKey,
                    scheme.SchemeId,
                    ClinicalParticipantId.New(),
                    StratumKey: "STRATUM-1",
                    KitReference: $"KIT-CSPRNG-{i:D3}",
                    ReasonForChange: "Randomize participant"),
                ct);
            AllocateRandomizationAllocation stored = await sut.Db.RandomizationAllocations
                .AsNoTracking()
                .SingleAsync(a => a.Id == receipt.AllocationId, ct);
            assignedArmIds.Add(stored.TreatmentArmId);
        }

        // Every block of 4 must have exact 2:2 balance.
        for (int block = 0; block < 10; block++)
        {
            List<Guid> slice = assignedArmIds.Skip(block * 4).Take(4).ToList();
            slice.GroupBy(id => id).Should().HaveCount(2);
            slice.GroupBy(id => id).Should().OnlyContain(g => g.Count() == 2);
        }

        // Must not be deterministic strict alternating modulo-2 across all 40 assignments (probability 2 / 6^10 < 1e-7).
        bool strictlyAlternating = true;
        for (int i = 1; i < assignedArmIds.Count; i++)
        {
            if (assignedArmIds[i] == assignedArmIds[i - 1])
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
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        GxPCallerContext coordinator = Caller(tenantKey, "irt-coordinator-2", "irt_coordinator");
        GxPCallerContext monitor = Caller(tenantKey, "med-monitor-2", "medical_monitor");
        sut.AuthorityStore.Grant(tenantKey, monitor.ActorId, AllocateUnblindingService.EmergencyUnblindCapability, studyKey.ToString());

        RandomizationSchemeSummary scheme = await sut.Randomization.RegisterSchemeAsync(
            coordinator,
            new RandomizationSchemeRegistration(
                tenantKey, studyKey, "SCHEME-SLA-01", 2,
                [new TreatmentArmDefinition("ARM-A", "Drug A", 1), new TreatmentArmDefinition("ARM-B", "Placebo", 1)],
                "Setup"),
            ct);
        RandomizationReceipt allocation = await sut.Randomization.AssignParticipantAsync(
            coordinator,
            new RandomizationAssignmentRequest(tenantKey, studyKey, scheme.SchemeId, participantKey, "S1", "KIT-SLA-1", "Randomize"),
            ct);
        EmergencyUnblindingReceipt unblinded = await sut.Unblinding.ExecuteEmergencyUnblindingAsync(
            monitor,
            new EmergencyUnblindingRequest(tenantKey, studyKey, allocation.AllocationId, "Dr. Monitor", "SAE", "TOKEN-1", "Unblind"),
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
        (await sut.Audit.GetChainAsync(tenantKey, "AllocateUnblindingNotification", ct))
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
    public async Task SupplyCustodyLifecycle_ReceiveDispenseReconcile_PreservesMerkleAuditTrail()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        GxPCallerContext pharmacist = Caller(tenantKey, "site-pharmacist-1", "site_pharmacist");

        SupplyKitCustodySummary received = await sut.Supply.ReceiveKitAsync(
            pharmacist,
            new SupplyKitReceiptRequest(
                tenantKey, studyKey, siteKey, "KIT-SUPPLY-101", "LOT-2026-A",
                sut.Clock.UtcNow.AddDays(180), "Site depot receipt verified"),
            ct);
        received.Status.Should().Be("Received");
        received.DispensedToParticipantKey.Should().BeNull();

        sut.Clock.Advance(TimeSpan.FromHours(2));
        SupplyKitCustodySummary dispensed = await sut.Supply.DispenseKitAsync(
            pharmacist,
            new SupplyKitDispenseRequest(tenantKey, studyKey, received.KitId, participantKey, "Dispensed at Week 1 visit"),
            ct);
        dispensed.Status.Should().Be("Dispensed");
        dispensed.DispensedToParticipantKey.Should().Be(participantKey);

        sut.Clock.Advance(TimeSpan.FromDays(14));
        SupplyKitCustodySummary reconciled = await sut.Supply.ReconcileKitAsync(
            pharmacist, tenantKey, studyKey, received.KitId, "Returned empty blister pack reconciled", ct);
        reconciled.Status.Should().Be("Reconciled");

        IReadOnlyList<SupplyKitCustodySummary> kits = await sut.Supply.ListKitsAsync(tenantKey, studyKey, ct);
        kits.Should().ContainSingle(k => k.KitId == received.KitId && k.Status == "Reconciled");
        (await sut.Audit.VerifyChainAsync(tenantKey, cancellationToken: ct)).IsValid.Should().BeTrue();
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
