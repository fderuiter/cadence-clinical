using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Database.Signatures;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Security;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Database;

/// <summary>
/// Live PostgreSQL integration tests verifying atomic transaction-enlisted <c>X-Sig-Token</c> consumption,
/// concurrent replay serialization, and durable keyed HMAC-SHA256 receipt persistence across restarts.
/// Needs <c>CADENCE_TEST_POSTGRES</c> or <c>CADENCE_TEST_DOCKER=1</c>.
/// </summary>
public sealed class AtomicSignatureConsumptionPostgresTests(ThrowawayPostgresDatabase database) : IClassFixture<ThrowawayPostgresDatabase>
{
    private static readonly byte[] SigSecretBytes = Encoding.UTF8.GetBytes("atomic-sig-token-postgres-test-secret-0123456789abcdef");
    private const string HmacKey = "gxp-esign-postgres-hmac-key-v1-0123456789abcdef0123456789"; // pragma: allowlist secret

    private static readonly FakeClock Clock = new(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
    private static readonly FakeGxPClock GxPClock = new(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task RolledBackWrite_DoesNotConsumeTokenOrPersistReceipt_AndRetrySucceeds()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connection = database.ConnectionString!;
        await EnsureCoreSchemaMigratedAsync(connection, ct);

        await using ServiceProvider provider = BuildProvider(connection);
        var verifier = provider.GetRequiredService<SigTokenVerifier>();

        string token = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: "pi-rollback-1",
                Username: "Dr. Rollback Test",
                Roles: ["principal_investigator"],
                Action: "/api/v1/atlas/delegation/grant",
                SemanticAction: "atlas.delegation.grant",
                Meaning: "DELEGATE_SITE_DUTY",
                Reason: "Atomic rollback verification"),
            Clock.UtcNow,
            SigSecretBytes);

        var binding = new SigTokenBinding(
            Action: "/api/v1/atlas/delegation/grant",
            SemanticAction: "atlas.delegation.grant",
            Meaning: "DELEGATE_SITE_DUTY",
            Reason: "Atomic rollback verification");

        JwtSecurityToken verified = verifier.VerifyBound(token, "pi-rollback-1", binding, SigSecretBytes);
        var tenantId = ClinicalTenantId.New();
        using IDisposable tenantScope = provider.GetRequiredService<ITenantScope>().Bind(tenantId.Value);
        Guid rolledBackSignatureId = Guid.Empty;

        // 1. Execute write transaction that signs a receipt and then throws before commit.
        Func<Task> failedWrite = async () =>
        {
            using IServiceScope scope = provider.CreateScope();
            CoreSignatureTokenDbContext db = scope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
            IGxPESignatureService signer = scope.ServiceProvider.GetRequiredService<IGxPESignatureService>();
            var participant = new TestTokenParticipant(verifier, verified);
            using IDisposable ambient = SigTokenTransactionAmbient.Push(participant);

            await db.PersistAuditedChangesAsync<Guid>(async _ =>
            {
                GxPSignatureReceipt receipt = signer.Sign(new GxPSignatureRequest(
                    tenantId,
                    "pi-rollback-1",
                    "Dr. Rollback Test",
                    "DELEGATE_SITE_DUTY",
                    "AtlasDoaAssignment",
                    "doa-rollback-1",
                    1,
                    "sha256:rollback-payload",
                    "Simulated mid-transaction failure",
                    SignatureTokenId: verified.Id));
                rolledBackSignatureId = receipt.SignatureId;
                await Task.Yield();
                throw new InvalidOperationException("Simulated domain write failure before commit");
            }, ct);
        };

        await failedWrite.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Simulated domain write failure before commit");

        // Assert neither consumed_signature_tokens nor electronic_signature_receipts retained rows.
        using (IServiceScope checkScope = provider.CreateScope())
        {
            CoreSignatureTokenDbContext db = checkScope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
            bool tokenExists = await db.ConsumedSignatureTokens.AnyAsync(t => t.TokenId == verified.Id, ct);
            bool receiptExists = await db.ElectronicSignatureReceipts.AnyAsync(r => r.SignatureId == rolledBackSignatureId, ct);
            tokenExists.Should().BeFalse("rolled-back transaction must not burn the X-Sig-Token");
            receiptExists.Should().BeFalse("rolled-back transaction must not leave an orphaned e-signature receipt");
            (await ReadSignatureAuditEntriesAsync(checkScope.ServiceProvider, tenantId, ct))
                .Should().BeEmpty("rolled-back transaction must not leave an audit entry for a signature that was never stored");
        }

        // 2. Retrying with the exact same X-Sig-Token now succeeds atomically.
        Guid committedSignatureId = Guid.Empty;
        var writeReceipts = new CapturingProductWriteReceiptWriter();
        using (ProductWriteReceiptWriterAmbient.Push(writeReceipts))
        using (IServiceScope retryScope = provider.CreateScope())
        {
            CoreSignatureTokenDbContext db = retryScope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
            IGxPESignatureService signer = retryScope.ServiceProvider.GetRequiredService<IGxPESignatureService>();
            var participant = new TestTokenParticipant(verifier, verified);
            using IDisposable ambient = SigTokenTransactionAmbient.Push(participant);

            await db.PersistAuditedChangesAsync(async _ =>
            {
                GxPSignatureReceipt receipt = signer.Sign(new GxPSignatureRequest(
                    tenantId,
                    "pi-rollback-1",
                    "Dr. Rollback Test",
                    "DELEGATE_SITE_DUTY",
                    "AtlasDoaAssignment",
                    "doa-rollback-1",
                    1,
                    "sha256:rollback-payload",
                    "Successful retry after rollback",
                    SignatureTokenId: verified.Id));
                committedSignatureId = receipt.SignatureId;
                await Task.CompletedTask;
                return committedSignatureId;
            }, ct);

            participant.IsCommitted.Should().BeTrue();
        }

        using (IServiceScope verifyScope = provider.CreateScope())
        {
            CoreSignatureTokenDbContext db = verifyScope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
            (await db.ConsumedSignatureTokens.CountAsync(t => t.TokenId == verified.Id, ct)).Should().Be(1);
            (await db.ElectronicSignatureReceipts.CountAsync(r => r.SignatureId == committedSignatureId, ct)).Should().Be(1);

            AuditLogEntry entry = (await ReadSignatureAuditEntriesAsync(verifyScope.ServiceProvider, tenantId, ct))
                .Should().ContainSingle().Which;
            entry.ChangesJson.Should().Contain(committedSignatureId.ToString("D"));
            writeReceipts.Receipts.Should().ContainSingle()
                .Which.Should().Be(
                    new ProductWriteReceipt(
                        new TenantId(tenantId.Value), CoreAuditDbContext.CoreSchemaName, entry.EntityName, entry.EntityId,
                        entry.VersionIndex, "ESIGN", entry.BlockHash),
                    "the recovery gate compares committed audit entries with their write receipts");
        }
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task SignaturesInOneWriteAndStandalone_ShareOneValidAuditChain()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connection = database.ConnectionString!;
        await EnsureCoreSchemaMigratedAsync(connection, ct);

        await using ServiceProvider provider = BuildProvider(connection);
        var tenantId = ClinicalTenantId.New();
        using IDisposable tenantScope = provider.GetRequiredService<ITenantScope>().Bind(tenantId.Value);
        using IServiceScope scope = provider.CreateScope();
        CoreSignatureTokenDbContext db = scope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
        IGxPESignatureService signer = scope.ServiceProvider.GetRequiredService<IGxPESignatureService>();

        void Sign(string key) => signer.Sign(new GxPSignatureRequest(
            tenantId, "pi-chain-1", "Dr. Chain Test", "APPROVE", "CasebookForm", key, 1, $"sha256:{key}", "Chain verification"));

        Sign("form-standalone-before");
        await db.PersistAuditedChangesAsync(
            _ =>
            {
                Sign("form-in-write-1");
                Sign("form-in-write-2");
                return Task.FromResult(true);
            },
            ct);
        Sign("form-standalone-after");

        GxPAuditVerificationResult chain = await scope.ServiceProvider.GetRequiredService<IGxPMerkleAuditService>()
            .VerifyChainAsync(tenantId, "CasebookForm", ct);
        chain.Should().Be(new GxPAuditVerificationResult(true, 4, null));
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task ConcurrentReplayRace_CommitsExactlyOnce_AndRejectsDuplicateWithZeroOrphans()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connection = database.ConnectionString!;
        await EnsureCoreSchemaMigratedAsync(connection, ct);

        await using ServiceProvider provider = BuildProvider(connection);
        var verifier = provider.GetRequiredService<SigTokenVerifier>();

        string token = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: "pi-race-1",
                Username: "Dr. Race Condition",
                Roles: ["principal_investigator"],
                Action: "/api/v1/atlas/delegation/grant",
                SemanticAction: "atlas.delegation.grant"),
            Clock.UtcNow,
            SigSecretBytes);

        JwtSecurityToken verified = verifier.VerifyBound(
            token,
            "pi-race-1",
            new SigTokenBinding(
                Action: "/api/v1/atlas/delegation/grant",
                SemanticAction: "atlas.delegation.grant"),
            SigSecretBytes);

        var bothEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int enteredCount = 0;
        var tenantId = ClinicalTenantId.New();
        using IDisposable tenantScope = provider.GetRequiredService<ITenantScope>().Bind(tenantId.Value);

        async Task<Guid> RunCompetingWriteAsync(string entityId)
        {
            using IServiceScope scope = provider.CreateScope();
            CoreSignatureTokenDbContext db = scope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
            IGxPESignatureService signer = scope.ServiceProvider.GetRequiredService<IGxPESignatureService>();
            var participant = new TestTokenParticipant(verifier, verified);
            using IDisposable ambient = SigTokenTransactionAmbient.Push(participant);

            Guid signatureId = await db.PersistAuditedChangesAsync(async tokenCt =>
            {
                if (Interlocked.Increment(ref enteredCount) == 2)
                {
                    bothEntered.TrySetResult();
                }

                await bothEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), tokenCt);

                GxPSignatureReceipt receipt = signer.Sign(new GxPSignatureRequest(
                    tenantId,
                    "pi-race-1",
                    "Dr. Race Condition",
                    "DELEGATE_SITE_DUTY",
                    "AtlasDoaAssignment",
                    entityId,
                    1,
                    $"sha256:race-{entityId}",
                    "Concurrent replay test",
                    SignatureTokenId: verified.Id));
                return receipt.SignatureId;
            }, ct);

            return signatureId;
        }

        Task<Guid> task1 = Task.Run(() => RunCompetingWriteAsync("race-entity-1"), ct);
        Task<Guid> task2 = Task.Run(() => RunCompetingWriteAsync("race-entity-2"), ct);

        int succeeded = 0;
        int rejected = 0;
        foreach (Task<Guid> task in new[] { task1, task2 })
        {
            try
            {
                await task;
                succeeded++;
            }
            catch (UnauthorizedAccessException ex) when (ex.Message == SigTokenVerifier.ReauthenticationRequired)
            {
                rejected++;
            }
        }

        succeeded.Should().Be(1, "exactly one concurrent request may commit the single-use X-Sig-Token");
        rejected.Should().Be(1, "the losing concurrent replay must fail with REAUTHENTICATION_REQUIRED");

        using IServiceScope verifyScope = provider.CreateScope();
        CoreSignatureTokenDbContext verifyDb = verifyScope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
        (await verifyDb.ConsumedSignatureTokens.CountAsync(t => t.TokenId == verified.Id, ct)).Should().Be(1);
        (await verifyDb.ElectronicSignatureReceipts.CountAsync(r => r.SignatureTokenId == verified.Id, ct))
            .Should().Be(1, "rolled-back losing transaction must not leave an orphaned receipt");
        (await ReadSignatureAuditEntriesAsync(verifyScope.ServiceProvider, tenantId, ct))
            .Should().ContainSingle("rolled-back losing transaction must not leave an orphaned audit entry");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task DurableHmacReceipt_PersistsInPostgres_AndVerifiesAcrossFreshServiceProviderRestart()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connection = database.ConnectionString!;
        await EnsureCoreSchemaMigratedAsync(connection, ct);

        var tenantId = ClinicalTenantId.New();
        Guid signatureId;
        await using (ServiceProvider writerProvider = BuildProvider(connection))
        {
            using IDisposable writerTenant = writerProvider.GetRequiredService<ITenantScope>().Bind(tenantId.Value);
            using IServiceScope scope = writerProvider.CreateScope();
            IGxPESignatureService signer = scope.ServiceProvider.GetRequiredService<IGxPESignatureService>();
            GxPSignatureReceipt receipt = signer.Sign(new GxPSignatureRequest(
                tenantId,
                "pi-durable-1",
                "Dr. Durable Receipt, MD",
                "APPROVE",
                "CasebookForm",
                "form-durable-99",
                7,
                "sha256:durable-payload-99",
                "Durable PostgreSQL HMAC receipt verification",
                SignatureTokenId: $"jti-durable-{Guid.NewGuid():N}"));

            receipt.KeyId.Should().Be("pg-v1");
            signatureId = receipt.SignatureId;
        }

        // Fresh ServiceProvider with zero shared in-memory state (simulates host restart).
        await using ServiceProvider readerProvider = BuildProvider(connection);
        using (readerProvider.GetRequiredService<ITenantScope>().Bind(tenantId.Value))
        {
            using IServiceScope scope = readerProvider.CreateScope();
            IGxPESignatureService verifier = scope.ServiceProvider.GetRequiredService<IGxPESignatureService>();

            (await verifier.VerifyPersistedAsync(signatureId, "sha256:durable-payload-99", 7, ct))
                .Should().BeTrue("persisted HMAC receipt must verify after restart");
            (await verifier.VerifyPersistedAsync(signatureId, "sha256:tampered-payload", 7, ct))
                .Should().BeFalse("tampered digest must fail verification against persisted HMAC receipt");
            (await verifier.VerifyPersistedAsync(signatureId, "sha256:durable-payload-99", 8, ct))
                .Should().BeFalse("tampered revision must fail verification against persisted HMAC receipt");
        }

        // Different tenant cannot read the receipt under forced PostgreSQL RLS.
        using IDisposable otherTenant = readerProvider.GetRequiredService<ITenantScope>().Bind(ClinicalTenantId.New().Value);
        using IServiceScope otherScope = readerProvider.CreateScope();
        IGxPESignatureService otherVerifier = otherScope.ServiceProvider.GetRequiredService<IGxPESignatureService>();
        (await otherVerifier.VerifyPersistedAsync(signatureId, "sha256:durable-payload-99", 7, ct))
            .Should().BeFalse("forced PostgreSQL tenant RLS must hide receipts from other tenants");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task BackgroundPruningWithoutAmbientTenantScope_PreservesReceiptReferencedTokensUnderForcedRls()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connection = database.ConnectionString!;
        await EnsureCoreSchemaMigratedAsync(connection, ct);

        // Verify the test connection runs as a NOSUPERUSER NOBYPASSRLS role so PostgreSQL FORCE ROW LEVEL SECURITY is strictly enforced.
        await using (var checkConn = new NpgsqlConnection(connection))
        {
            await checkConn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                "SELECT rolsuper, rolbypassrls FROM pg_roles WHERE rolname = current_user;",
                checkConn);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            (await reader.ReadAsync(ct)).Should().BeTrue();
            reader.GetBoolean(0).Should().BeFalse("test role must be NOSUPERUSER so Forced RLS is enforced");
            reader.GetBoolean(1).Should().BeFalse("test role must be NOBYPASSRLS so Forced RLS is enforced");
        }

        var tenantA = TenantId.FromGuid(Guid.CreateVersion7());
        var tenantB = TenantId.FromGuid(Guid.CreateVersion7());
        var testClock = new FakeClock(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        var testGxPClock = new FakeGxPClock(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = connection,
                ["GXP_ESIGN_HMAC_KEY_ID"] = "pg-v1",
                ["GXP_ESIGN_HMAC_KEY"] = HmacKey,
                [SigTokenRetentionOptions.AuditRetentionFloorDaysEnvironmentVariable] = "30",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IClock>(testClock);
        services.AddSingleton<IGxPClock>(testGxPClock);
        services.AddSingleton<ILegalHoldGuard>(new AlwaysClearLegalHoldGuard());
        services.AddSingleton<ITenantDirectory>(new StaticTenantDirectory([tenantA, tenantB]));
        services.AddCadenceCoreGxP();
        services.AddCoreGxPDurableSignatureTokens(config);
        await using ServiceProvider provider = services.BuildServiceProvider();

        string tokA = $"jti-rls-a-{Guid.NewGuid():N}";
        string tokB = $"jti-rls-b-{Guid.NewGuid():N}";
        string tokUnreferenced = $"jti-rls-orphan-{Guid.NewGuid():N}";

        var store = (PostgresSigTokenUseStore<CoreSignatureTokenDbContext>)provider.GetRequiredService<ISigTokenUseStore>();
        (await store.TryRecordFirstUseAsync(tokA, testClock.UtcNow.AddMinutes(5), ct)).Should().BeTrue();
        (await store.TryRecordFirstUseAsync(tokB, testClock.UtcNow.AddMinutes(5), ct)).Should().BeTrue();
        (await store.TryRecordFirstUseAsync(tokUnreferenced, testClock.UtcNow.AddMinutes(5), ct)).Should().BeTrue();

        // Persist receipts under tenantA and tenantB respectively.
        using (provider.GetRequiredService<ITenantScope>().Bind(tenantA.Value))
        {
            using IServiceScope scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<IGxPESignatureService>().Sign(new GxPSignatureRequest(
                new ClinicalTenantId(tenantA.Value),
                "pi-a", "Dr. Tenant A", "APPROVE", "CrfRecord", "crf-a", 1,
                "sha256:a", "Tenant A sign-off", SignatureTokenId: tokA));
        }

        using (provider.GetRequiredService<ITenantScope>().Bind(tenantB.Value))
        {
            using IServiceScope scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<IGxPESignatureService>().Sign(new GxPSignatureRequest(
                new ClinicalTenantId(tenantB.Value),
                "pi-b", "Dr. Tenant B", "APPROVE", "CrfRecord", "crf-b", 1,
                "sha256:b", "Tenant B sign-off", SignatureTokenId: tokB));
        }

        // Advance past the 30-day audit retention floor and prune with NO ambient HTTP tenant scope.
        testClock.Advance(TimeSpan.FromDays(45));
        int pruned = await store.PruneExpiredTokensAsync(ct);
        pruned.Should().BeGreaterThanOrEqualTo(
            1,
            "the unreferenced expired token must be pruned while Forced RLS receipts protect tokA and tokB");

        using IServiceScope verifyScope = provider.CreateScope();
        CoreSignatureTokenDbContext verifyDb = verifyScope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
        List<string> remaining = await verifyDb.ConsumedSignatureTokens
            .AsNoTracking()
            .Where(t => t.TokenId == tokA || t.TokenId == tokB || t.TokenId == tokUnreferenced)
            .Select(t => t.TokenId)
            .ToListAsync(ct);
        remaining.Should().BeEquivalentTo(tokA, tokB);
    }

    private static async Task EnsureCoreSchemaMigratedAsync(string connection, CancellationToken ct)
    {
        var options = new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
            .UseNpgsql(connection)
            .Options;

        await using var migrating = new CoreSignatureTokenDbContext(options);
#pragma warning disable EF1002 // Schema name is a compile-time constant; DDL cannot take parameters.
        await migrating.Database.ExecuteSqlRawAsync($"CREATE SCHEMA IF NOT EXISTS \"{CoreSignatureTokenDbContext.CoreSchemaName}\"", ct);
#pragma warning restore EF1002
        await migrating.Database.MigrateAsync(ct);

        await using var migratingAudit = new CoreAuditDbContext(
            new DbContextOptionsBuilder<CoreAuditDbContext>()
                .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName))
                .Options);
        await migratingAudit.Database.MigrateAsync(ct);
    }

    private static Task<List<AuditLogEntry>> ReadSignatureAuditEntriesAsync(
        IServiceProvider services,
        ClinicalTenantId tenantId,
        CancellationToken ct) =>
        services.GetRequiredService<CoreAuditDbContext>().AuditLogEntries.AsNoTracking()
            .Where(e => EF.Property<ClinicalTenantId>(e, StandaloneTenantModelExtensions.TenantPropertyName) == tenantId
                && e.Action == "ESIGN")
            .ToListAsync(ct);

    private static ServiceProvider BuildProvider(string connection)
    {
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = connection,
                ["GXP_ESIGN_HMAC_KEY_ID"] = "pg-v1",
                ["GXP_ESIGN_HMAC_KEY"] = HmacKey,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IClock>(Clock);
        services.AddSingleton<IGxPClock>(GxPClock);
        services.AddCadenceCoreGxP();
        services.AddCoreGxPDurableSignatureTokens(config);
        services.AddCoreGxPDurableAudit(config);
        services.AddSingleton(sp => new SigTokenVerifier(sp.GetRequiredService<ISigTokenUseStore>(), Clock));
        return services.BuildServiceProvider();
    }

    private sealed class TestTokenParticipant(SigTokenVerifier verifier, JwtSecurityToken verified) : ISigTokenTransactionParticipant
    {
        public string TokenId => verified.Id;

        public bool IsCommitted { get; private set; }

        public Task EnlistBeforeCommitAsync(
            System.Data.Common.DbConnection connection,
            System.Data.Common.DbTransaction transaction,
            CancellationToken cancellationToken) =>
            verifier.ConsumeInTransactionAsync(verified, connection, transaction, cancellationToken);

        public void MarkCommitted() => IsCommitted = true;
    }

    private sealed class CapturingProductWriteReceiptWriter : IProductWriteReceiptWriter
    {
        public List<ProductWriteReceipt> Receipts { get; } = [];

        public Task RecordReceiptsAsync(
            System.Data.Common.DbConnection connection,
            System.Data.Common.DbTransaction transaction,
            IReadOnlyList<ProductWriteReceipt> receipts,
            CancellationToken cancellationToken = default)
        {
            Receipts.AddRange(receipts);
            return Task.CompletedTask;
        }
    }

    private sealed class AlwaysClearLegalHoldGuard : ILegalHoldGuard
    {
        public Task<LegalHoldEvaluation> EvaluateAsync(LegalHoldCheckRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LegalHoldEvaluation(LegalHoldDecision.Clear, "clear", [], [], HoldStateConfirmed: true));

        public Task<DispositionDecisionRecord> RecordDispositionDecisionAsync(DispositionDecisionRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult(record);
    }

    private sealed class StaticTenantDirectory(IReadOnlyList<TenantId> tenants) : ITenantDirectory
    {
        public Task<IReadOnlyList<TenantId>> ListActiveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(tenants);

        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult<TenantId?>(tenants.FirstOrDefault());
    }
}
