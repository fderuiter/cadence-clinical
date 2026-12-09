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
        "Dose",
    ];

    private sealed record Sut(
        AllocateSchemeGovernanceService Randomization,
        AllocateUnblindingVault Vault,
        AllocateIpKitService IpKits,
        AllocateDbContext Db,
        FakeGxPClock Clock,
        IGxPMerkleAuditService Audit,
        IGxPAuthorityEvaluator Evaluator,
        IGxPAuthorityStore AuthorityStore,
        IAllocationProtector Protector);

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

        AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(new FakeClock(clock.UtcNow));

        byte[] testKey = new byte[32];
        for (int i = 0; i < testKey.Length; i++)
        {
            testKey[i] = (byte)(i + 17);
        }

        IAllocationProtector protector = new AesGcmAllocationProtector(
            Options.Create(new AllocationProtectionOptions { KeyBase64 = Convert.ToBase64String(testKey) }));
        var scopeGuard = new PermissiveScopeGuard();
        var writeLock = new AllowAllWriteLock();

        return new Sut(
            new AllocateSchemeGovernanceService(db, protector, scopeGuard, clock, writeLock),
            new AllocateUnblindingVault(clock, audit, signatures, evaluator, scopeGuard, db, protector),
            new AllocateIpKitService(db, protector, scopeGuard, clock, writeLock),
            db,
            clock,
            audit,
            evaluator,
            authorityStore,
            protector);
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
            typeof(RandomizationSchemeResponse),
            typeof(IpKitInventoryResponse),
            typeof(RestrictedUnblindingEvidence),
        ];

        foreach (Type contractType in blindedTypes)
        {
            PropertyInfo[] properties = contractType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            properties.Should().NotBeEmpty();
            foreach (PropertyInfo property in properties)
            {
                if (contractType == typeof(RandomizationSchemeResponse)
                    && property.Name == nameof(RandomizationSchemeResponse.PreferredArmProbability))
                {
                    continue;
                }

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
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    public async Task OrdinaryProductServiceIdentitiesAndParticipants_AreDeniedUnblindingAndTreatmentArmCapabilities()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();

        string[] blockedActors = ["svc-folio-1", "svc-atlas-1", "svc-workspace-1", "svc-beacon-1", "system:vigil"];
        foreach (string actor in blockedActors)
        {
            // Even if someone mistakenly grants the capability in the store, ordinary service identities are hard-blocked.
            sut.AuthorityStore.Grant(tenantKey, actor, AllocateUnblindingVault.EmergencyUnblindCapability, "STUDY-01");
            sut.AuthorityStore.Grant(tenantKey, actor, "allocate.treatment_arm.read", "STUDY-01");

            GxPCallerContext serviceCaller = Caller(tenantKey, actor, "service_account");
            (await sut.Evaluator.IsAuthorizedAsync(serviceCaller, AllocateUnblindingVault.EmergencyUnblindCapability, "STUDY-01", ct))
                .Should().BeFalse("service identity {0} must never be authorized for emergency unblinding", actor);
            (await sut.Evaluator.IsAuthorizedAsync(serviceCaller, "allocate.treatment_arm.read", "STUDY-01", ct))
                .Should().BeFalse("service identity {0} must never read treatment arms", actor);
        }

        // Participants are also hard-blocked from emergency unblinding.
        sut.AuthorityStore.Grant(tenantKey, "participant-01", AllocateUnblindingVault.EmergencyUnblindCapability, "STUDY-01");
        var participantCaller = new GxPCallerContext(
            "participant-01",
            tenantKey,
            new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: true,
            ParticipantSubject: "SUBJ-001");
        (await sut.Evaluator.IsAuthorizedAsync(participantCaller, AllocateUnblindingVault.EmergencyUnblindCapability, "STUDY-01", ct))
            .Should().BeFalse();

        // Blanket admins without explicit DoA grant are denied.
        GxPCallerContext sysadmin = Caller(tenantKey, "admin-01", "sysadmin", "sponsor_admin");
        (await sut.Evaluator.IsAuthorizedAsync(sysadmin, AllocateUnblindingVault.EmergencyUnblindCapability, "STUDY-01", ct))
            .Should().BeFalse();
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task GovernedRandomizationAndEmergencyUnblindingVault_EnforcesPostCommitDecryptionReplayProtectionAndOversight()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Sut sut = CreateSut();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        const string studyCode = "STUDY-PHASE3-01";
        const string subjectCode = "SUBJ-0001";

        GxPCallerContext drafter = Caller(tenantKey, "biostat-01", "biostatistician");
        GxPCallerContext approver = Caller(tenantKey, "med-lead-02", "clinical_lead");
        GxPCallerContext coordinator = Caller(tenantKey, "crc-01", "site_crc");
        GxPCallerContext medicalMonitor = Caller(tenantKey, "med-monitor-1", "medical_monitor");
        GxPCallerContext safetyOfficer = Caller(tenantKey, "safety-oversight-1", "safety_officer");

        // 1. Draft and dual-control approve a governed randomization scheme.
        Result<RandomizationSchemeResponse> draft = await sut.Randomization.DraftSchemeAsync(
            drafter,
            new RandomizationSchemeDraftRequest(
                StudyCode: studyCode,
                Method: "permuted_block",
                Arms: new Dictionary<string, int> { ["ARM-ACTIVE-100"] = 1, ["ARM-PLACEBO"] = 1 },
                BlockSizes: [2],
                SlotsPerStratum: 4,
                RequiresKit: true),
            "Initial blinded protocol scheme",
            ct);
        draft.IsSuccess.Should().BeTrue();
        draft.Value!.CohortCount.Should().Be(2);

        Result<RandomizationSchemeResponse> approved = await sut.Randomization.ApproveSchemeAsync(
            approver, draft.Value.Id, "QA approved scheme v1", ct);
        approved.IsSuccess.Should().BeTrue();

        // 2. Seed encrypted IP kit inventory for both arms so dispensation is arm-matched.
        await sut.IpKits.SeedSiteInventoryAsync(
            coordinator,
            studyCode,
            "SITE-01",
            [
                new IpKitSeedItem("KIT-ACTIVE-01", "LOT-A1", sut.Clock.UtcNow.AddDays(120), "AVAILABLE", null, null, "ARM-ACTIVE-100"),
                new IpKitSeedItem("KIT-PLACEBO-01", "LOT-P1", sut.Clock.UtcNow.AddDays(120), "AVAILABLE", null, null, "ARM-PLACEBO"),
            ],
            "Seed blinded arm kits",
            ct);

        // Verify persisted kit treatment arms are encrypted at rest.
        List<AllocateIpKitItem> persistedKits = await sut.Db.IpKitInventoryItems.AsNoTracking().ToListAsync(ct);
        persistedKits.Should().HaveCount(2);
        persistedKits.Should().OnlyContain(k => k.TreatmentArm != null && k.TreatmentArm.StartsWith("enc:v1:", StringComparison.Ordinal));
        persistedKits.Should().NotContain(k => k.TreatmentArm!.Contains("ARM-ACTIVE-100", StringComparison.Ordinal));

        // 3. Randomize subject via unified governed engine; receipt exposes zero arm details.
        Result<RandomizationResponse> randResult = await sut.Randomization.RandomizeAsync(
            coordinator,
            subjectCode,
            new RandomizeSubjectRequest(SiteCode: "SITE-01", StudyCode: studyCode),
            "Baseline randomization visit",
            ct);
        randResult.IsSuccess.Should().BeTrue();
        Guid allocationId = randResult.Value!.RandomizationId;
        randResult.Value.KitNumber.Should().BeOneOf("KIT-ACTIVE-01", "KIT-PLACEBO-01");

        AllocateSubjectAllocation storedAllocation = await sut.Db.SubjectAllocations
            .AsNoTracking()
            .SingleAsync(a => a.Id == allocationId, ct);
        storedAllocation.ArmCiphertext.Should().StartWith("enc:v1:");
        storedAllocation.ArmCiphertext.Should().NotContain("ARM-ACTIVE-100");
        storedAllocation.ArmCiphertext.Should().NotContain("ARM-PLACEBO");

        // 4. Unauthorized caller without explicit grant is rejected and DENIED_AUTHORITY attempt is logged.
        Func<Task> unauthorizedAct = () => sut.Vault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyCode, allocationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE", "MFA-STEPUP-0001", "Emergency SAE unblinding"),
            ct);
        await unauthorizedAct.Should().ThrowAsync<UnauthorizedAccessException>();
        (await sut.Db.UnblindingAttempts.AsNoTracking()
            .CountAsync(a => a.Decision == AllocateUnblindingAttempt.DecisionDeniedAuthority, ct))
            .Should().Be(1);

        // 5. Grant explicit emergency unblinding authority; invalid fields fail and log DENIED_INVALID_REQUEST.
        sut.AuthorityStore.Grant(tenantKey, medicalMonitor.ActorId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);

        Func<Task> missingStepUp = () => sut.Vault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(tenantKey, studyCode, allocationId, "Dr. Safety Monitor", "Acute SAE", "   ", "Reason"),
            ct);
        await missingStepUp.Should().ThrowAsync<ArgumentException>();

        Func<Task> missingJustification = () => sut.Vault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(tenantKey, studyCode, allocationId, "Dr. Safety Monitor", "", "MFA-STEPUP-0002", "Reason"),
            ct);
        await missingJustification.Should().ThrowAsync<ArgumentException>();

        Func<Task> missingReason = () => sut.Vault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(tenantKey, studyCode, allocationId, "Dr. Safety Monitor", "Acute SAE", "MFA-STEPUP-0003", ""),
            ct);
        await missingReason.Should().ThrowAsync<ArgumentException>();

        // 6. Valid authorized emergency unblinding succeeds with post-commit decryption, Part 11 signature, Merkle audit,
        //    GRANTED attempt record, and 60-second opaque safety notification.
        sut.Clock.Advance(TimeSpan.FromMinutes(15));
        EmergencyUnblindingReceipt unblinded = await sut.Vault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyCode, allocationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE requiring immediate treatment identification",
                "MFA-STEPUP-998877", "Emergency SAE unblinding", "policy-v2"),
            ct);

        unblinded.AllocationId.Should().Be(allocationId);
        unblinded.StudyCode.Should().Be(studyCode);
        unblinded.SubjectCode.Should().Be(subjectCode);
        unblinded.TreatmentArm.Should().BeOneOf("ARM-ACTIVE-100", "ARM-PLACEBO");
        unblinded.KitNumber.Should().Be(randResult.Value.KitNumber);
        unblinded.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        unblinded.SignatureHash.Should().HaveLength(64);
        unblinded.AuditBlockHash.Should().HaveLength(64);

        AllocateUnblindingEvent persistedEvent = await sut.Db.UnblindingEvents
            .AsNoTracking()
            .SingleAsync(e => e.Id == unblinded.UnblindingEventId, ct);
        persistedEvent.AllocationId.Should().Be(allocationId);
        persistedEvent.StudyCode.Should().Be(studyCode);
        persistedEvent.SubjectCode.Should().Be(subjectCode);
        persistedEvent.PolicyVersion.Should().Be("policy-v2");

        AllocateUnblindingNotification persistedNotification = await sut.Db.UnblindingNotifications
            .AsNoTracking()
            .SingleAsync(n => n.UnblindingEventId == unblinded.UnblindingEventId, ct);
        persistedNotification.Status.Should().Be(AllocateUnblindingNotification.StatusPending);
        persistedNotification.OpaqueReference.Should().Be($"unblinding-event:{unblinded.UnblindingEventId:D}");
        persistedNotification.OpaqueReference.Should().NotContain("ARM-ACTIVE-100");
        persistedNotification.OpaqueReference.Should().NotContain("ARM-PLACEBO");
        persistedNotification.DueByUtc.Should().Be(persistedNotification.CommittedAtUtc.AddSeconds(60));

        // 7. Replaying the same single-use attestation token is rejected with zero disclosure and DENIED_REPLAY logged.
        Func<Task> replayAct = () => sut.Vault.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyCode, allocationId, "Dr. Safety Monitor",
                "Replay attempt", "MFA-STEPUP-998877", "Replay attempt"),
            ct);
        await replayAct.Should().ThrowAsync<UnauthorizedAccessException>();
        (await sut.Db.UnblindingAttempts.AsNoTracking()
            .CountAsync(a => a.Decision == AllocateUnblindingAttempt.DecisionDeniedReplay, ct))
            .Should().Be(1);

        // 8. Oversight evidence inspection re-evaluates current study & oversight authority and exposes zero arm data.
        Func<Task> ungrantedOversight = () => sut.Vault.GetRestrictedEvidenceAsync(safetyOfficer, unblinded.UnblindingEventId, ct);
        await ungrantedOversight.Should().ThrowAsync<UnauthorizedAccessException>();

        sut.AuthorityStore.Grant(tenantKey, safetyOfficer.ActorId, AllocateUnblindingVault.OversightEvidenceCapability, studyCode);
        RestrictedUnblindingEvidence? evidence = await sut.Vault.GetRestrictedEvidenceAsync(safetyOfficer, unblinded.UnblindingEventId, ct);
        evidence.Should().NotBeNull();
        evidence!.UnblindingEventId.Should().Be(unblinded.UnblindingEventId);
        evidence.StudyCode.Should().Be(studyCode);
        evidence.SubjectCode.Should().Be(subjectCode);
        evidence.PolicyVersion.Should().Be("policy-v2");

        // Revoking oversight authority immediately blocks subsequent inspection.
        sut.AuthorityStore.Revoke(tenantKey, safetyOfficer.ActorId, AllocateUnblindingVault.OversightEvidenceCapability, studyCode);
        Func<Task> revokedOversight = () => sut.Vault.GetRestrictedEvidenceAsync(safetyOfficer, unblinded.UnblindingEventId, ct);
        await revokedOversight.Should().ThrowAsync<UnauthorizedAccessException>();

        // 9. Dispatcher retries with distinct DeliveryOperationId and delivers opaque payload.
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
        chain.VerifiedCount.Should().BeGreaterThanOrEqualTo(2);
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
        GxPCallerContext drafter = Caller(tenantKey, "biostat-2", "biostatistician");
        GxPCallerContext approver = Caller(tenantKey, "lead-2", "clinical_lead");
        GxPCallerContext coordinator = Caller(tenantKey, "crc-2", "site_crc");
        GxPCallerContext monitor = Caller(tenantKey, "med-monitor-2", "medical_monitor");
        sut.AuthorityStore.Grant(tenantKey, monitor.ActorId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);

        Result<RandomizationSchemeResponse> scheme = await sut.Randomization.DraftSchemeAsync(
            drafter,
            new RandomizationSchemeDraftRequest(
                studyCode, "permuted_block",
                new Dictionary<string, int> { ["ARM-A"] = 1, ["ARM-B"] = 1 },
                BlockSizes: [2], SlotsPerStratum: 4),
            "Setup",
            ct);
        await sut.Randomization.ApproveSchemeAsync(approver, scheme.Value!.Id, "Approve", ct);

        Result<RandomizationResponse> allocation = await sut.Randomization.RandomizeAsync(
            coordinator, "SUBJ-SLA-1", new RandomizeSubjectRequest(SiteCode: "SITE-01", StudyCode: studyCode), "Randomize", ct);

        EmergencyUnblindingReceipt unblinded = await sut.Vault.ExecuteEmergencyUnblindingAsync(
            monitor,
            new EmergencyUnblindingRequest(tenantKey, studyCode, allocation.Value!.RandomizationId, "Dr. Monitor", "SAE", "TOKEN-SLA-1", "Unblind"),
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
