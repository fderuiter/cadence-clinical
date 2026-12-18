using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Recovery;
using Cadence.Products.Beacon.Audit;
using Cadence.Products.Beacon.Persistence;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// Live PostgreSQL durability, process-restart survival, Merkle chain verification, and forced tenant RLS
/// tests for <see cref="PostgresBeaconConsentDisclosureAuditService"/> under a <c>NOSUPERUSER NOBYPASSRLS</c>
/// role (CORE-FEAT-785, CORE-AMB-731).
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconDisclosureAuditPostgresTests(BeaconPostgresFixture fixture) : IClassFixture<BeaconPostgresFixture>
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 17, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BeaconDbContext_HasNoPendingModelChanges()
    {
        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=cadence_model_check;Username=postgres;Password=postgres",
                npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName))
            .Options;

        using var ctx = new BeaconDbContext(options);
        ctx.Database.HasPendingModelChanges().Should().BeFalse(
            "BeaconDbContext model snapshot must stay in sync with AddBeaconConsentDisclosureAuditRecords migration");
    }

    [Fact]
    public async Task ConsentDisclosureAuditRecords_SurviveRestartAndVerifyMerkleChain_UnderForcedTenantRls()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string roleConn = fixture.RlsConnectionString!;

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        Guid studyId = Guid.CreateVersion7();
        Guid siteId = Guid.CreateVersion7();
        Guid participantId = Guid.CreateVersion7();

        ConsentDisclosureAuditRecord permitted;
        ConsentDisclosureAuditRecord denied;

        // 1. First service instance writes both Permitted and Denied decisions under NOSUPERUSER NOBYPASSRLS role.
        using (ServiceProvider sp1 = CreatePostgresAuditProvider(roleConn, tenantA, out FakeGxPClock clock1))
        {
            var audit1 = sp1.GetRequiredService<PostgresBeaconConsentDisclosureAuditService>();

            permitted = await audit1.RecordDecisionAsync(
                new ConsentDisclosureEvaluationRequest(
                    TenantId: tenantA,
                    StudyKey: studyId,
                    SiteKey: siteId,
                    ParticipantKey: participantId,
                    ActorId: "user:crc-pg-1",
                    RecipientId: "org:central-lab",
                    Outcome: ConsentDisclosureOutcome.Permitted,
                    PolicyContext: new ConsentDisclosurePolicyContext(
                        PolicyId: "POL-CONSENT-01",
                        PolicyVersion: "2.0",
                        PurposeOfUse: "ClinicalTrialSafetyMonitoring",
                        ConsentDirectiveId: "DIR-PG-1",
                        DataCategories: ["LabResults", "Demographics"]),
                    ReasonForChange: "Permitted disclosure persisted to Postgres",
                    DelegatedClientId: "client:beacon-staff"),
                ct);

            clock1.Advance(TimeSpan.FromMinutes(3));

            denied = await audit1.RecordDecisionAsync(
                new ConsentDisclosureEvaluationRequest(
                    TenantId: tenantA,
                    StudyKey: studyId,
                    SiteKey: siteId,
                    ParticipantKey: participantId,
                    ActorId: "user:crc-pg-1",
                    RecipientId: "org:biobank",
                    Outcome: ConsentDisclosureOutcome.Denied,
                    PolicyContext: new ConsentDisclosurePolicyContext(
                        PolicyId: "POL-CONSENT-01",
                        PolicyVersion: "2.0",
                        PurposeOfUse: "SecondaryResearch",
                        DenialCode: BeaconConsentDisclosureEvaluator.ConsentWithdrawnCode),
                    ReasonForChange: "Denied disclosure persisted to Postgres"),
                ct);
        }

        denied.PredecessorHash.Should().Be(permitted.BlockHash);

        // 2. Fresh ServiceProvider + BeaconDbContext simulates process restart; records and Merkle chain must survive.
        using ServiceProvider sp2 = CreatePostgresAuditProvider(roleConn, tenantA, out _);
        var audit2 = sp2.GetRequiredService<PostgresBeaconConsentDisclosureAuditService>();

        ConsentDisclosureAuditQueryResult queried = await audit2.QueryDecisionsAsync(
            new ConsentDisclosureAuditQuery(
                TenantId: tenantA,
                CallerActorId: "user:crc-pg-1",
                HasGovernanceAuditPrivilege: false,
                StudyKey: studyId,
                AuthorizedStudyKeys: new HashSet<Guid> { studyId },
                AuthorizedSiteKeys: new HashSet<Guid> { siteId }),
            ct);

        queried.Masked.Should().BeFalse();
        queried.Items.Should().HaveCount(2);
        queried.Items[0].DecisionId.Should().Be(denied.DecisionId);
        queried.Items[0].PolicyContext.DenialCode.Should().Be(BeaconConsentDisclosureEvaluator.ConsentWithdrawnCode);
        queried.Items[1].DecisionId.Should().Be(permitted.DecisionId);
        queried.Items[1].PolicyContext.DataCategories.Should().BeEquivalentTo("Demographics", "LabResults");

        GxPAuditVerificationResult integrity = await audit2.VerifyIntegrityAsync(tenantA, ct);
        integrity.IsValid.Should().BeTrue();
        integrity.VerifiedCount.Should().Be(2);
    }

    [Fact]
    public async Task ConsentDisclosureAuditRecords_EnforceForcedTenantRls_AcrossTenantsEvenWithGovernancePrivilege()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string roleConn = fixture.RlsConnectionString!;

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();
        Guid studyId = Guid.CreateVersion7();
        Guid siteId = Guid.CreateVersion7();
        Guid participantId = Guid.CreateVersion7();

        foreach (ClinicalTenantId tenant in new[] { tenantA, tenantB })
        {
            using ServiceProvider seedSp = CreatePostgresAuditProvider(roleConn, tenant, out _);
            var seedAudit = seedSp.GetRequiredService<PostgresBeaconConsentDisclosureAuditService>();
            await seedAudit.RecordDecisionAsync(
                new ConsentDisclosureEvaluationRequest(
                    TenantId: tenant,
                    StudyKey: studyId,
                    SiteKey: siteId,
                    ParticipantKey: participantId,
                    ActorId: "user:rls-seed",
                    RecipientId: "org:central-lab",
                    Outcome: ConsentDisclosureOutcome.Permitted,
                    PolicyContext: new ConsentDisclosurePolicyContext("POL-RLS", "1.0", "Safety", "DIR-RLS"),
                    ReasonForChange: "Seed tenant disclosure decision"),
                ct);
        }

        // 1. Direct SQL under NOSUPERUSER NOBYPASSRLS role bound to tenantA sees strictly 1 row.
        await using (var rlsConn = new NpgsqlConnection(roleConn))
        {
            await rlsConn.OpenAsync(ct);
            await using (var setTenant = new NpgsqlCommand("SELECT set_config('cadence.current_tenant_id', @tid, false);", rlsConn))
            {
                setTenant.Parameters.AddWithValue("tid", tenantA.Value.ToString("D"));
                await setTenant.ExecuteNonQueryAsync(ct);
            }

            await using var countCmd = new NpgsqlCommand(
                "SELECT COUNT(*) FROM \"beacon\".\"consent_disclosure_audit_records\";",
                rlsConn);
            long visible = Convert.ToInt64(await countCmd.ExecuteScalarAsync(ct));
            visible.Should().Be(1, "forced RLS must isolate beacon.consent_disclosure_audit_records per tenant");
        }

        // 2. Service query under tenantA RLS session asking for tenantB even with HasGovernanceAuditPrivilege=true sees 0 rows.
        using ServiceProvider tenantASp = CreatePostgresAuditProvider(roleConn, tenantA, out _);
        var tenantAAudit = tenantASp.GetRequiredService<PostgresBeaconConsentDisclosureAuditService>();
        ConsentDisclosureAuditQueryResult crossTenant = await tenantAAudit.QueryDecisionsAsync(
            new ConsentDisclosureAuditQuery(
                TenantId: tenantB,
                CallerActorId: "user:gov-auditor",
                HasGovernanceAuditPrivilege: true,
                StudyKey: studyId,
                SiteScopeUnrestricted: true),
            ct);

        crossTenant.Items.Should().BeEmpty();
    }

    [Theory]
    [InlineData(GxPProductTransactionStage.AfterSaveBeforeSigEnlist)]
    [InlineData(GxPProductTransactionStage.AfterSigEnlistBeforeCommit)]
    public async Task RecordDecision_RollsBackMerkleAuditAndDecisionRow_WhenCommitStageFails(
        GxPProductTransactionStage failStage)
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string roleConn = fixture.RlsConnectionString!;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        Guid studyId = Guid.CreateVersion7();
        Guid siteId = Guid.CreateVersion7();
        Guid participantId = Guid.CreateVersion7();

        using ServiceProvider sp = CreatePostgresAuditProvider(roleConn, tenant, out _);
        var audit = sp.GetRequiredService<PostgresBeaconConsentDisclosureAuditService>();
        var merkle = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();

        var injector = new FailingStageFaultInjector(failStage);
        using IDisposable faultLease = GxPProductTransactionFaultInjectorAmbient.Push(injector);

        Func<Task> act = () => audit.RecordDecisionAsync(
            new ConsentDisclosureEvaluationRequest(
                TenantId: tenant,
                StudyKey: studyId,
                SiteKey: siteId,
                ParticipantKey: participantId,
                ActorId: "user:fault-test",
                RecipientId: "org:central-lab",
                Outcome: ConsentDisclosureOutcome.Permitted,
                PolicyContext: new ConsentDisclosurePolicyContext("POL-FAULT", "1.0", "Safety", "DIR-FAULT"),
                ReasonForChange: "Fault injection rollback verification"),
            ct);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*Simulated fault at {failStage}*");

        IReadOnlyList<GxPAuditChainEntry> chain = await merkle.GetChainAsync(
            tenant,
            PostgresBeaconConsentDisclosureAuditService.AuditEntityName,
            ct);
        chain.Should().BeEmpty("Merkle audit entry must roll back atomically with the failed disclosure decision transaction");

        ConsentDisclosureAuditQueryResult queried = await audit.QueryDecisionsAsync(
            new ConsentDisclosureAuditQuery(
                TenantId: tenant,
                CallerActorId: "user:gov-auditor",
                HasGovernanceAuditPrivilege: true,
                StudyKey: studyId,
                SiteScopeUnrestricted: true),
            ct);
        queried.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task RecordDecision_ProducesSingleChainEntryAndWriteReceipts_WhenTransactionRetries()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string roleConn = fixture.RlsConnectionString!;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        Guid studyId = Guid.CreateVersion7();
        Guid siteId = Guid.CreateVersion7();
        Guid participantId = Guid.CreateVersion7();

        using ServiceProvider sp = CreatePostgresAuditProvider(roleConn, tenant, out _, enableRetryOnFailure: true);
        var audit = sp.GetRequiredService<PostgresBeaconConsentDisclosureAuditService>();
        var merkle = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();

        var retryInjector = new FailOnceTransientFaultInjector(GxPProductTransactionStage.AfterSaveBeforeSigEnlist);
        var receiptCapturer = new CapturingProductWriteReceiptWriter();
        using IDisposable faultLease = GxPProductTransactionFaultInjectorAmbient.Push(retryInjector);
        using IDisposable receiptLease = ProductWriteReceiptWriterAmbient.Push(receiptCapturer);

        ConsentDisclosureAuditRecord record = await audit.RecordDecisionAsync(
            new ConsentDisclosureEvaluationRequest(
                TenantId: tenant,
                StudyKey: studyId,
                SiteKey: siteId,
                ParticipantKey: participantId,
                ActorId: "user:retry-test",
                RecipientId: "org:central-lab",
                Outcome: ConsentDisclosureOutcome.Permitted,
                PolicyContext: new ConsentDisclosurePolicyContext("POL-RETRY", "1.0", "Safety", "DIR-RETRY"),
                ReasonForChange: "Retry idempotency and write receipt verification"),
            ct);

        retryInjector.ObservedCount.Should().Be(2, "transient failure at AfterSaveBeforeSigEnlist must trigger an execution-strategy retry");

        IReadOnlyList<GxPAuditChainEntry> chain = await merkle.GetChainAsync(
            tenant,
            PostgresBeaconConsentDisclosureAuditService.AuditEntityName,
            ct);
        chain.Should().ContainSingle("a retried transaction must append exactly one Merkle chain entry per disclosure decision");
        chain[0].EntryId.Should().Be(record.AuditEntryId);
        chain[0].BlockHash.Should().Be(record.BlockHash);

        GxPAuditVerificationResult integrity = await audit.VerifyIntegrityAsync(tenant, ct);
        integrity.IsValid.Should().BeTrue();
        integrity.VerifiedCount.Should().Be(1);

        // Both the BeaconConsentDisclosureAuditRecord row and the ConsentDisclosureDecision Merkle chain entry must emit receipts.
        receiptCapturer.LastBatch.Should().Contain(r =>
            r.TenantId.Value == tenant.Value
            && r.SchemaName == BeaconDbContext.BeaconSchemaName
            && r.EntityName == PostgresBeaconConsentDisclosureAuditService.AuditEntityName
            && r.Action == "DISCLOSURE_PERMITTED"
            && r.BlockHash == record.BlockHash);

        receiptCapturer.LastBatch.Should().Contain(r =>
            r.TenantId.Value == tenant.Value
            && r.SchemaName == BeaconDbContext.BeaconSchemaName
            && r.EntityName == nameof(BeaconConsentDisclosureAuditRecord));

        // Standalone direct Merkle append must also emit a product write receipt.
        GxPAuditChainEntry standalone = await merkle.AppendAsync(
            new GxPAuditEntryInput(
                TenantId: tenant,
                ActorId: "user:standalone-merkle",
                Action: "DISCLOSURE_DENIED",
                EntityName: PostgresBeaconConsentDisclosureAuditService.AuditEntityName,
                EntityKey: $"{studyId:D}:{participantId:D}:{Guid.CreateVersion7():D}",
                ReasonForChange: "Standalone Merkle append receipt verification",
                PayloadJson: "{}",
                OccurredAtUtc: FixedNow.AddMinutes(1)),
            ct);

        receiptCapturer.LastBatch.Should().ContainSingle(r =>
            r.TenantId.Value == tenant.Value
            && r.SchemaName == BeaconDbContext.BeaconSchemaName
            && r.EntityName == PostgresBeaconConsentDisclosureAuditService.AuditEntityName
            && r.BlockHash == standalone.BlockHash);
    }

    private static ServiceProvider CreatePostgresAuditProvider(
        string connectionString,
        ClinicalTenantId rlsTenantId,
        out FakeGxPClock clock,
        bool enableRetryOnFailure = false)
    {
        clock = new FakeGxPClock(FixedNow);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        services.AddDbContext<BeaconDbContext>(options =>
        {
            options.UseNpgsql(
                connectionString,
                npgsql =>
                {
                    npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName);
                    if (enableRetryOnFailure)
                    {
                        npgsql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromMilliseconds(50), errorCodesToAdd: null);
                    }
                });
            options.AddInterceptors(
                new GxPAuditInterceptor(() => "beacon-disclosure-pg-test", new FakeClock(FixedNow)),
                new BeaconIntegrationHostSupport.TenantRlsConnectionInterceptor(rlsTenantId));
            options.UseCadenceStandaloneTenancy(new BeaconIntegrationHostSupport.FixedTenantAccessor(rlsTenantId), isRelational: true);
        });
        services.AddSingleton<IGxPMerkleAuditService<BeaconDbContext>, PostgresGxPMerkleAuditService<BeaconDbContext>>();
        services.AddSingleton<PostgresBeaconConsentDisclosureAuditService>();
        return services.BuildServiceProvider();
    }

    private sealed class FailingStageFaultInjector(GxPProductTransactionStage targetStage) : IGxPProductTransactionFaultInjector
    {
        public ValueTask OnStageAsync(GxPProductTransactionStage stage, CancellationToken cancellationToken = default)
        {
            if (stage == targetStage)
            {
                throw new InvalidOperationException($"Simulated fault at {stage}.");
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class FailOnceTransientFaultInjector(GxPProductTransactionStage targetStage) : IGxPProductTransactionFaultInjector
    {
        public int ObservedCount { get; private set; }

        public ValueTask OnStageAsync(GxPProductTransactionStage stage, CancellationToken cancellationToken = default)
        {
            if (stage == targetStage)
            {
                ObservedCount++;
                if (ObservedCount == 1)
                {
                    throw new PostgresException(
                        messageText: "Simulated serialization failure for retry test",
                        severity: "ERROR",
                        invariantSeverity: "ERROR",
                        sqlState: PostgresErrorCodes.SerializationFailure);
                }
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class CapturingProductWriteReceiptWriter : IProductWriteReceiptWriter
    {
        public IReadOnlyList<ProductWriteReceipt> LastBatch { get; private set; } = [];

        public Task RecordReceiptsAsync(
            DbConnection connection,
            DbTransaction transaction,
            IReadOnlyList<ProductWriteReceipt> receipts,
            CancellationToken cancellationToken = default)
        {
            connection.Should().NotBeNull();
            transaction.Should().NotBeNull();
            LastBatch = receipts.ToArray();
            return Task.CompletedTask;
        }
    }
}
