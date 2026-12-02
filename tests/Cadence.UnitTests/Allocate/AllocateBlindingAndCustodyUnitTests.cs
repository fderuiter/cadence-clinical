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
using Cadence.Products.Allocate.SupplyCustody;
using Cadence.Products.Allocate.Unblinding;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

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
        var stateStore = new AllocateStateStore();

        return new Sut(
            new AllocateRandomizationService(clock, audit, stateStore),
            new AllocateUnblindingService(clock, audit, signatures, evaluator, stateStore),
            new AllocateSupplyCustodyService(clock, audit, stateStore),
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

        // Unauthorized caller without allocate.unblind.emergency is rejected.
        Func<Task> unauthorizedAct = () => sut.Unblinding.ExecuteEmergencyUnblindingAsync(
            medicalMonitor,
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.AllocationId, "Dr. Safety Monitor",
                "Acute anaphylaxis SAE requiring immediate treatment identification",
                "MFA-STEPUP-998877", "Emergency SAE unblinding"),
            ct);
        await unauthorizedAct.Should().ThrowAsync<UnauthorizedAccessException>();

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
        unblinded.TreatmentArmCode.Should().Be("ARM-ACTIVE-100");
        unblinded.TreatmentArmLabel.Should().Be("Investigational Drug 100mg");
        unblinded.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        unblinded.SignatureHash.Should().HaveLength(64);
        unblinded.AuditBlockHash.Should().HaveLength(64);

        GxPAuditVerificationResult chain = sut.Audit.VerifyChain(tenantKey);
        chain.IsValid.Should().BeTrue();
        chain.VerifiedCount.Should().BeGreaterThanOrEqualTo(4);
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
        sut.Audit.VerifyChain(tenantKey).IsValid.Should().BeTrue();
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
            "allocate_supply_kits",
        })
        {
            sql.Should().Contain(GxPTenantRlsSql.EnableForTenantColumn("allocate", table));
        }

        sql.Should().Contain(AllocateBlindingIsolationSql.AllocateRoleName);
        sql.Should().Contain("REVOKE ALL ON SCHEMA \"allocate\" FROM PUBLIC;");
        sql.Should().Contain("AS RESTRICTIVE");
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_treatment_arms"));
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_randomization_allocations"));
        sql.Should().Contain(AllocateBlindingIsolationSql.EnableRestrictiveBlindingRlsPolicy("allocate_unblinding_events"));
        sql.Should().Contain("trg_allocate_allocations_immutable");
        sql.Should().Contain("trg_allocate_unblinding_events_immutable");

        foreach (Type entityType in new[]
        {
            typeof(AllocateRandomizationScheme),
            typeof(AllocateTreatmentArm),
            typeof(AllocateRandomizationAllocation),
            typeof(AllocateUnblindingEvent),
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
