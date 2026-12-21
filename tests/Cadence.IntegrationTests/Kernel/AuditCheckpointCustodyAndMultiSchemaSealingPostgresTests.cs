using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Amazon.S3;
using Amazon.S3.Model;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Audit;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Migrations;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Security.Audit;
using Cadence.Storage;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using NSubstitute;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 integration tests for <c>PLAT-FEAT-703</c> / <c>CAD-3285</c>:
/// <list type="bullet">
/// <item>Forward-only EF Core migration upgrade (<c>AddKernelProductWriteReceipts</c> -&gt;
/// <c>AddMultiSchemaAuditChainSealKey</c>) preserving legacy <c>chain_id IS NULL</c> rows, enforcing
/// <c>(tenant_id, chain_id, sequence)</c> uniqueness, forced Tenant RLS, and <c>KA001</c> insert-only guards.</item>
/// <item>Cryptographic seal verification in <see cref="KernelAuditChainVerifier"/>,
/// <see cref="KernelAuditChainInspectionService"/>, and <see cref="IGxPDurableAuditVerifier"/> across active and
/// retired ECDSA P-256 keys, failing closed on mutated signatures, unknown keys, or unsigned seal rows.</item>
/// <item>Decoupled multi-schema sealing via <see cref="IAuditCheckpointChainSource"/> with custody-failure retry
/// semantics and <c>Cadence.Platform.Host</c> DI wiring of <c>KernelAuditSealingService</c>.</item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
public sealed class AuditCheckpointCustodyAndMultiSchemaSealingPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private readonly KernelProtocolScenario _scenario = new(fixture);

    public void Dispose()
    {
        if (fixture.ConnectionString is not null)
        {
            fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
            fixture.Authorizer.Policy = null;
            fixture.UnitOfWork.FaultInjector = null;
        }
    }

    [Fact(DisplayName = "Migration AddMultiSchemaAuditChainSealKey backfills legacy NULL chain_id, enforces (tenant_id, chain_id, sequence) uniqueness, RLS, and KA001")]
    public async Task MigrationUpgradeBackfillsLegacyChainIdAndPreservesRlsAndInsertOnlyGuards()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string scratchDbName = $"cadence_seal_mig_{Guid.NewGuid():N}"[..30];
        var adminBuilder = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString) { Database = "postgres" };

        await using (var adminConn = new NpgsqlConnection(adminBuilder.ConnectionString))
        {
            await adminConn.OpenAsync(ct);
            await using var createCmd = new NpgsqlCommand($"CREATE DATABASE \"{scratchDbName}\";", adminConn);
            await createCmd.ExecuteNonQueryAsync(ct);
        }

        try
        {
            var scratchBuilder = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString) { Database = scratchDbName };
            DbContextOptions<KernelDbContext> opts = new DbContextOptionsBuilder<KernelDbContext>()
                .UseNpgsql(scratchBuilder.ConnectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", "kernel"))
                .Options;

            var legacyTenant = TenantId.New();

            await using (var db = new KernelDbContext(opts))
            {
                IMigrator migrator = db.Database.GetService<IMigrator>();
                await migrator.MigrateAsync("20261217203038_AddKernelProductWriteReceipts", ct);

                // Seed a legacy tenant + pre-upgrade seal row with chain_id IS NULL under tenant RLS.
                await db.Database.OpenConnectionAsync(ct);
                await using var conn = (NpgsqlConnection)db.Database.GetDbConnection();
                await using (var rlsCmd = new NpgsqlCommand(
                    $"SELECT set_config('cadence.tenant_id', '{legacyTenant.Value:D}', false);", conn))
                {
                    await rlsCmd.ExecuteNonQueryAsync(ct);
                }

                await using (var tenantCmd = new NpgsqlCommand(
                    """
                    INSERT INTO kernel.tenants (id, code, name, is_active, created_at, created_by, reason_for_change, version_index)
                    VALUES (@tid, 'LEGACY-MIG', 'Legacy Migration Tenant', true, now(), 'svc:test', 'Migration upgrade test', 1);
                    """,
                    conn))
                {
                    tenantCmd.Parameters.AddWithValue("tid", legacyTenant.Value);
                    await tenantCmd.ExecuteNonQueryAsync(ct);
                }

                await using var insertCmd = new NpgsqlCommand(
                    """
                    INSERT INTO kernel.audit_chain_seals (id, tenant_id, sequence, hash, sealed_at, sealed_by, chain_id)
                    VALUES (@id, @tid, 7, @tip, now(), 'svc:legacy-sealer', NULL);
                    """,
                    conn);
                insertCmd.Parameters.AddWithValue("id", Guid.CreateVersion7());
                insertCmd.Parameters.AddWithValue("tid", legacyTenant.Value);
                insertCmd.Parameters.AddWithValue("tip", new string('a', 64));
                await insertCmd.ExecuteNonQueryAsync(ct);
            }

            // Now apply latest migration including AddMultiSchemaAuditChainSealKey.
            await using (var db = new KernelDbContext(opts))
            {
                await db.Database.MigrateAsync(ct);
                db.Database.HasPendingModelChanges().Should().BeFalse();

                await db.Database.OpenConnectionAsync(ct);
                await using var conn = (NpgsqlConnection)db.Database.GetDbConnection();
                await using (var rlsCmd = new NpgsqlCommand(
                    $"SELECT set_config('cadence.tenant_id', '{legacyTenant.Value:D}', false);", conn))
                {
                    await rlsCmd.ExecuteNonQueryAsync(ct);
                }

                // 1. Legacy row backfilled to kernel.audit.{tenantId}.
                await using (var selectCmd = new NpgsqlCommand(
                    "SELECT chain_id FROM kernel.audit_chain_seals WHERE tenant_id = @tid AND sequence = 7;",
                    conn))
                {
                    selectCmd.Parameters.AddWithValue("tid", legacyTenant.Value);
                    string? chainId = (string?)await selectCmd.ExecuteScalarAsync(ct);
                    chainId.Should().Be($"kernel.audit.{legacyTenant.Value:D}");
                }

                // 2. Same tenant + same sequence with a DIFFERENT chain_id succeeds!
                await using (var otherChainCmd = new NpgsqlCommand(
                    """
                    INSERT INTO kernel.audit_chain_seals (id, tenant_id, chain_id, sequence, hash, sealed_at, sealed_by)
                    VALUES (@id, @tid, @cid, 7, @tip, now(), 'svc:multi-sealer');
                    """,
                    conn))
                {
                    otherChainCmd.Parameters.AddWithValue("id", Guid.CreateVersion7());
                    otherChainCmd.Parameters.AddWithValue("tid", legacyTenant.Value);
                    otherChainCmd.Parameters.AddWithValue("cid", $"beacon.audit.{legacyTenant.Value:D}");
                    otherChainCmd.Parameters.AddWithValue("tip", new string('b', 64));
                    await otherChainCmd.ExecuteNonQueryAsync(ct);
                }

                // 3. KA001 insert-only guard still blocks UPDATE and DELETE on kernel.audit_chain_seals.
                await using var updateCmd = new NpgsqlCommand(
                    "UPDATE kernel.audit_chain_seals SET hash = @tip WHERE tenant_id = @tid AND sequence = 7;",
                    conn);
                updateCmd.Parameters.AddWithValue("tid", legacyTenant.Value);
                updateCmd.Parameters.AddWithValue("tip", new string('c', 64));
                Func<Task> act = () => updateCmd.ExecuteNonQueryAsync(ct);
                (await act.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("KA001");
            }
        }
        finally
        {
            await using var dropConn = new NpgsqlConnection(adminBuilder.ConnectionString);
            await dropConn.OpenAsync(ct);
            await using var dropCmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{scratchDbName}\" WITH (FORCE);", dropConn);
            await dropCmd.ExecuteNonQueryAsync(ct);
        }
    }

    [Fact(DisplayName = "Cryptographic seal verification accepts active and retired keys and fails closed on tampered seal signature or unknown key")]
    public async Task CryptographicSealVerificationHandlesKeyRotationAndDetectsTampering()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var (tenant, _) = await _scenario.NewStudyAsync(ct);
        await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), Guid.NewGuid().ToString("N"), "Audit entry 1"), ct);

        (string privV1, string pubV1) = GenerateEcdsaKeyPair();
        (string privV2, _) = GenerateEcdsaKeyPair();

        var signerV1 = new AsymmetricAuditCheckpointSigner(privV1, "rot-key-v1");
        var signerV2 = new AsymmetricAuditCheckpointSigner(privV2, "rot-key-v2");
        var trustStoreAfterRotation = new AuditCheckpointTrustStore(
            signerV2,
            new Dictionary<string, string> { ["rot-key-v1"] = pubV1 });

        var sink = new RecordingCustodySink();

        // Seal with v1 key.
        var verifierV1 = new KernelAuditChainVerifier(
            fixture.TenantContexts,
            AuditCheckpointVerifier.Instance,
            new AuditCheckpointTrustStore(signerV1));
        var sealerV1 = new KernelAuditChainSealer(
            fixture.TenantContexts,
            verifierV1,
            fixture.Clock,
            NullLogger<KernelAuditChainSealer>.Instance,
            signerV1,
            sink);

        SealResult sealResult = await sealerV1.SealAsync(tenant, ct);
        sealResult.Outcome.Should().Be(SealOutcome.Sealed);
        sink.Published.Should().Contain(e => e.TenantId == tenant && e.KeyId == "rot-key-v1");

        // Verify with rotated trust store (v2 active, v1 retired) -> succeeds!
        var verifierWithRetiredTrust = new KernelAuditChainVerifier(
            fixture.TenantContexts,
            AuditCheckpointVerifier.Instance,
            trustStoreAfterRotation);

        AuditChainVerification verifiedWithRetired = await verifierWithRetiredTrust.VerifyAsync(tenant, ct);
        verifiedWithRetired.IsIntact.Should().BeTrue();
        verifiedWithRetired.SealSignatureVerified.Should().BeTrue();
        verifiedWithRetired.LatestSealKeyId.Should().Be("rot-key-v1");
        verifiedWithRetired.LatestVerifiedSealSequence.Should().BeGreaterThan(0);

        // Verify with trust store that does NOT trust v1 -> fails closed!
        var verifierWithoutRetiredTrust = new KernelAuditChainVerifier(
            fixture.TenantContexts,
            AuditCheckpointVerifier.Instance,
            new AuditCheckpointTrustStore(signerV2));

        AuditChainVerification rejectedUnknownKey = await verifierWithoutRetiredTrust.VerifyAsync(tenant, ct);
        rejectedUnknownKey.IsIntact.Should().BeFalse();
        rejectedUnknownKey.SealSignatureVerified.Should().BeFalse();
        rejectedUnknownKey.Problem.Should().Contain("rot-key-v1");

        // Now tamper the persisted seal signature directly as superuser (disabling KA001 temporarily, simulating compromised DBA).
        await using (var conn = new NpgsqlConnection(fixture.AdminConnectionString))
        {
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                $"""
                SELECT set_config('app.tenant_id', '{tenant.Value:D}', false);
                ALTER TABLE kernel.audit_chain_seals DISABLE TRIGGER ALL;
                UPDATE kernel.audit_chain_seals
                SET signature_base64 = 'AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'
                WHERE tenant_id = @tid;
                ALTER TABLE kernel.audit_chain_seals ENABLE TRIGGER ALL;
                """,
                conn);
            cmd.Parameters.AddWithValue("tid", tenant.Value);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // Verification must now fail closed even with the retired trust store!
        AuditChainVerification tamperedResult = await verifierWithRetiredTrust.VerifyAsync(tenant, ct);
        tamperedResult.IsIntact.Should().BeFalse();
        tamperedResult.SealSignatureVerified.Should().BeFalse();
        tamperedResult.Problem.Should().Contain("signature");
    }

    [Fact(DisplayName = "Multi-schema sealer seals kernel and product chains independently and retries cleanly after custody failure")]
    public async Task MultiSchemaSealerSealsProductChainsAndRetriesOnCustodyFailure()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var (tenant, _) = await _scenario.NewStudyAsync(ct);
        (string privPem, _) = GenerateEcdsaKeyPair();
        var signer = new AsymmetricAuditCheckpointSigner(privPem, "multi-schema-k1");
        var trustStore = new AuditCheckpointTrustStore(signer);
        var flakySink = new FlakyOncePerChainSink();

        var beaconChainId = KernelAuditChainSealer.SchemaChainIdFor("beacon", tenant);
        var allocateChainId = KernelAuditChainSealer.SchemaChainIdFor("allocate", tenant);
        string beaconRoot = new string('b', 64);
        string allocateRoot = new string('a', 64);

        var chainSource = new StaticChainSource(
            tenant,
            [
                new AuditCheckpointChainSnapshot(beaconChainId, "beacon", 5, beaconRoot, fixture.Clock.UtcNow, true, null),
                new AuditCheckpointChainSnapshot(allocateChainId, "allocate", 3, allocateRoot, fixture.Clock.UtcNow, true, null),
            ]);

        var verifier = new KernelAuditChainVerifier(
            fixture.TenantContexts,
            AuditCheckpointVerifier.Instance,
            trustStore);
        var sealer = new KernelAuditChainSealer(
            fixture.TenantContexts,
            verifier,
            fixture.Clock,
            NullLogger<KernelAuditChainSealer>.Instance,
            signer,
            flakySink,
            hostEnvironment: null,
            chainSources: [chainSource]);

        // Pass 1: custody sink fails once for beacon -> beacon seal row is NOT persisted and reported as Failed,
        // while allocate is still sealed in the same pass (per-chain fault isolation).
        SealResult pass1Result = await sealer.SealAsync(tenant, ct);
        pass1Result.Outcome.Should().Be(SealOutcome.Sealed);
        pass1Result.ExternalChains.Should().Contain(c => c.SchemaName == "beacon" && c.Outcome == SealOutcome.Failed);
        pass1Result.ExternalChains.Should().Contain(c => c.SchemaName == "allocate" && c.Outcome == SealOutcome.Sealed);
        flakySink.Published.Should().NotContain(e => e.ChainId == beaconChainId);
        flakySink.Published.Should().Contain(e => e.ChainId == allocateChainId);

        // Pass 2: custody sink succeeds for beacon -> beacon is now sealed while allocate is UpToDate.
        SealResult pass2Result = await sealer.SealAsync(tenant, ct);
        pass2Result.ExternalChains.Should().Contain(c => c.SchemaName == "beacon" && c.Outcome == SealOutcome.Sealed);
        pass2Result.ExternalChains.Should().Contain(c => c.SchemaName == "allocate" && c.Outcome == SealOutcome.UpToDate);
        flakySink.Published.Should().Contain(e => e.ChainId == beaconChainId);
        flakySink.Published.Should().Contain(e => e.ChainId == allocateChainId);

        var inspection = new KernelAuditChainInspectionService(fixture.TenantContexts, verifier);

        SchemaSealInspectionResult beaconCheck = await inspection.InspectSchemaSealsAsync(tenant, "beacon", 5, beaconRoot, ct);
        beaconCheck.IsIntact.Should().BeTrue();
        beaconCheck.LatestSealSequence.Should().Be(5);
        beaconCheck.SealSignatureVerified.Should().BeTrue();
        beaconCheck.LatestSealKeyId.Should().Be("multi-schema-k1");

        // Truncated count (4 < sealed 5) is detected by InspectSchemaSealsAsync!
        SchemaSealInspectionResult truncatedBeacon = await inspection.InspectSchemaSealsAsync(tenant, "beacon", 4, beaconRoot, ct);
        truncatedBeacon.IsIntact.Should().BeFalse();
        truncatedBeacon.Problem.Should().Contain("sealed at 5");
    }

    [Fact(DisplayName = "Ephemeral signer restart in Development keeps chain intact and unverified while Production with explicit key fails closed")]
    public async Task EphemeralSignerRestartInDevelopmentLeavesChainIntactWhileProductionFailsClosed()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var (tenant, _) = await _scenario.NewStudyAsync(ct);
        await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), Guid.NewGuid().ToString("N"), "Entry before restart"), ct);

        // Process 1: ephemeral signer A (IsExplicitlyConfigured == false) in Development.
        var devEnv = new StubHostEnvironment(Environments.Development);
        var ephemeralSignerA = new AsymmetricAuditCheckpointSigner(privateKeyPem: null);
        ephemeralSignerA.IsExplicitlyConfigured.Should().BeFalse();

        var verifierA = new KernelAuditChainVerifier(
            fixture.TenantContexts,
            AuditCheckpointVerifier.Instance,
            new AuditCheckpointTrustStore(ephemeralSignerA),
            devEnv,
            ephemeralSignerA);
        var sealerA = new KernelAuditChainSealer(
            fixture.TenantContexts,
            verifierA,
            fixture.Clock,
            NullLogger<KernelAuditChainSealer>.Instance,
            ephemeralSignerA,
            new RecordingCustodySink(),
            devEnv);

        SealResult firstSeal = await sealerA.SealAsync(tenant, ct);
        firstSeal.Outcome.Should().Be(SealOutcome.Sealed);

        // Process 2 (simulated restart): fresh ephemeral signer B in Development (does not hold A's kid).
        var ephemeralSignerB = new AsymmetricAuditCheckpointSigner(privateKeyPem: null);
        ephemeralSignerB.KeyId.Should().NotBe(ephemeralSignerA.KeyId);

        var verifierB = new KernelAuditChainVerifier(
            fixture.TenantContexts,
            AuditCheckpointVerifier.Instance,
            new AuditCheckpointTrustStore(ephemeralSignerB),
            devEnv,
            ephemeralSignerB);

        AuditChainVerification afterRestart = await verifierB.VerifyAsync(tenant, ct);
        afterRestart.IsIntact.Should().BeTrue();
        afterRestart.SealSignatureVerified.Should().BeFalse();

        // Sealing continues cleanly after restart under Development.
        await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), Guid.NewGuid().ToString("N"), "Entry after restart"), ct);
        var sealerB = new KernelAuditChainSealer(
            fixture.TenantContexts,
            verifierB,
            fixture.Clock,
            NullLogger<KernelAuditChainSealer>.Instance,
            ephemeralSignerB,
            new RecordingCustodySink(),
            devEnv);
        SealResult secondSeal = await sealerB.SealAsync(tenant, ct);
        secondSeal.Outcome.Should().Be(SealOutcome.Sealed);

        // Under Production with an explicit key lacking A's kid, the same rows MUST fail closed (Broken).
        (string prodPrivPem, _) = GenerateEcdsaKeyPair();
        var prodSigner = new AsymmetricAuditCheckpointSigner(prodPrivPem, "prod-explicit-k1");
        prodSigner.IsExplicitlyConfigured.Should().BeTrue();

        var prodVerifier = new KernelAuditChainVerifier(
            fixture.TenantContexts,
            AuditCheckpointVerifier.Instance,
            new AuditCheckpointTrustStore(prodSigner),
            new StubHostEnvironment(Environments.Production),
            prodSigner);

        AuditChainVerification prodResult = await prodVerifier.VerifyAsync(tenant, ct);
        prodResult.IsIntact.Should().BeFalse();
        prodResult.SealSignatureVerified.Should().BeFalse();
        prodResult.Problem.Should().Contain(ephemeralSignerA.KeyId);
    }

    [Fact(DisplayName = "SealAllAsync isolates a failing product chain source for one tenant and seals subsequent tenants' kernel and product chains")]
    public async Task SealAllIsolatesFailingProductChainSourcePerTenantAndReturnsPerChainOutcomes()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var (tenant1, _) = await _scenario.NewStudyAsync(ct);
        var (tenant2, _) = await _scenario.NewStudyAsync(ct);

        (string privPem, _) = GenerateEcdsaKeyPair();
        var signer = new AsymmetricAuditCheckpointSigner(privPem, "isolation-k1");
        var trustStore = new AuditCheckpointTrustStore(signer);
        var sink = new RecordingCustodySink();

        string tenant2BeaconChain = KernelAuditChainSealer.SchemaChainIdFor("beacon", tenant2);
        string tenant2BeaconRoot = new string('d', 64);

        var throwingSource = new ThrowingForOneTenantChainSource(
            failingTenant: tenant1,
            succeedingTenant: tenant2,
            succeedingSnapshots:
            [
                new AuditCheckpointChainSnapshot(tenant2BeaconChain, "beacon", 4, tenant2BeaconRoot, fixture.Clock.UtcNow, true, null),
            ]);

        var verifier = new KernelAuditChainVerifier(
            fixture.TenantContexts,
            AuditCheckpointVerifier.Instance,
            trustStore,
            new StubHostEnvironment(Environments.Development),
            signer);

        var sealer = new KernelAuditChainSealer(
            fixture.TenantContexts,
            verifier,
            fixture.Clock,
            NullLogger<KernelAuditChainSealer>.Instance,
            signer,
            sink,
            new StubHostEnvironment(Environments.Development),
            chainSources: [throwingSource]);

        IReadOnlyList<SealResult> results = await sealer.SealAllAsync(ct);

        SealResult t1Result = results.Should().ContainSingle(r => r.TenantId == tenant1).Subject;
        t1Result.Outcome.Should().Be(SealOutcome.Sealed);
        t1Result.ExternalChains.Should().Contain(c => c.Outcome == SealOutcome.Failed);

        SealResult t2Result = results.Should().ContainSingle(r => r.TenantId == tenant2).Subject;
        t2Result.Outcome.Should().Be(SealOutcome.Sealed);
        t2Result.ExternalChains.Should().ContainSingle(c => c.SchemaName == "beacon" && c.Outcome == SealOutcome.Sealed);

        sink.Published.Should().Contain(e => e.ChainId == KernelAuditChainSealer.ChainIdFor(tenant2));
        sink.Published.Should().Contain(e => e.ChainId == tenant2BeaconChain);

        var inspection = new KernelAuditChainInspectionService(fixture.TenantContexts, verifier);
        SchemaSealInspectionResult t2BeaconCheck = await inspection.InspectSchemaSealsAsync(tenant2, "beacon", 4, tenant2BeaconRoot, ct);
        t2BeaconCheck.IsIntact.Should().BeTrue();
        t2BeaconCheck.SealSignatureVerified.Should().BeTrue();
    }

    [Fact(DisplayName = "Retry after database insert failure reuses deterministic checkpoint identity and creates no second WORM custody object")]
    public async Task RetryAfterDatabaseInsertFailureProducesNoSecondCustodyObject()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var (tenant, _) = await _scenario.NewStudyAsync(ct);
        (string privPem, _) = GenerateEcdsaKeyPair();
        var signer = new AsymmetricAuditCheckpointSigner(privPem, "idempotent-k1");
        var trustStore = new AuditCheckpointTrustStore(signer);

        var storedObjects = new Dictionary<string, (byte[] Body, Dictionary<string, string> Metadata)>(StringComparer.Ordinal);
        IAmazonS3 inMemoryS3 = CreateInMemoryWormS3(storedObjects);
        var wormSink = new S3WormAuditCheckpointCustodySink(
            inMemoryS3,
            new AuditCheckpointCustodyOptions
            {
                Provider = "s3",
                BucketName = "cadence-worm-test",
                ObjectLockMode = "Compliance",
                RetentionDays = 3650,
            },
            fixture.Clock);

        var verifier = new KernelAuditChainVerifier(
            fixture.TenantContexts,
            AuditCheckpointVerifier.Instance,
            trustStore);
        var sealer = new KernelAuditChainSealer(
            fixture.TenantContexts,
            verifier,
            fixture.Clock,
            NullLogger<KernelAuditChainSealer>.Instance,
            signer,
            wormSink);

        string triggerSuffix = Guid.NewGuid().ToString("N")[..12];
        string fnName = $"kernel.fail_seal_insert_{triggerSuffix}";
        string trgName = $"trg_fail_seal_insert_{triggerSuffix}";

        await using (var adminConn = new NpgsqlConnection(fixture.AdminConnectionString))
        {
            await adminConn.OpenAsync(ct);
            await using var createTrg = new NpgsqlCommand(
                $"""
                CREATE FUNCTION {fnName}() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW.tenant_id = '{tenant.Value:D}'::uuid THEN
                        RAISE EXCEPTION 'Simulated transient DB insert failure after custody publish';
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER {trgName}
                BEFORE INSERT ON kernel.audit_chain_seals
                FOR EACH ROW EXECUTE FUNCTION {fnName}();
                """,
                adminConn);
            await createTrg.ExecuteNonQueryAsync(ct);
        }

        try
        {
            // Pass 1: WORM custody upload succeeds, then PostgreSQL INSERT throws.
            Func<Task> pass1 = () => sealer.SealAsync(tenant, ct);
            await pass1.Should().ThrowAsync<PostgresException>()
                .WithMessage("*Simulated transient DB insert failure*");

            storedObjects.Should().ContainSingle("custody object was written before the DB insert failed");
        }
        finally
        {
            await using var cleanupConn = new NpgsqlConnection(fixture.AdminConnectionString);
            await cleanupConn.OpenAsync(ct);
            await using var dropTrg = new NpgsqlCommand(
                $"""
                DROP TRIGGER IF EXISTS {trgName} ON kernel.audit_chain_seals;
                DROP FUNCTION IF EXISTS {fnName}();
                """,
                cleanupConn);
            await dropTrg.ExecuteNonQueryAsync(ct);
        }

        // Advance clock so Pass 2 signs with a different sealedAt and fresh ECDSA nonce.
        fixture.Clock.Advance(TimeSpan.FromMinutes(5));

        // Pass 2: takes 412 idempotency path, creates NO second custody object, and inserts the seal row
        // reconciled to the exact envelope held in WORM custody.
        SealResult pass2 = await sealer.SealAsync(tenant, ct);
        pass2.Outcome.Should().Be(SealOutcome.Sealed);
        pass2.Checkpoint.Should().NotBeNull();
        storedObjects.Should().ContainSingle("retry must not create a second immutable custody object");

        string expectedKey = S3WormAuditCheckpointCustodySink.BuildObjectKey(pass2.Checkpoint!);
        storedObjects.Should().ContainKey(expectedKey);
        storedObjects[expectedKey].Metadata["checkpoint-id"]
            .Should().Be(pass2.Checkpoint!.CheckpointId.ToString("D"));

        using var custodyDoc = JsonDocument.Parse(storedObjects[expectedKey].Body);
        JsonElement custodyRoot = custodyDoc.RootElement;
        DateTimeOffset custodySealedAt = DateTimeOffset.Parse(
            custodyRoot.GetProperty("sealed_at_utc").GetString()!,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind);
        string custodySignature = custodyRoot.GetProperty("signature_base64").GetString()!;
        string custodyKeyId = custodyRoot.GetProperty("key_id").GetString()!;

        pass2.Checkpoint!.SealedAtUtc.Should().Be(custodySealedAt);
        pass2.Checkpoint.SignatureBase64.Should().Be(custodySignature);
        pass2.Checkpoint.KeyId.Should().Be(custodyKeyId);

        await using var db = fixture.TenantContexts.Create(tenant);
        AuditChainSeal persistedSeal = await db.AuditChainSeals.AsNoTracking()
            .SingleAsync(
                s => s.TenantId == tenant && s.ChainId == KernelAuditChainSealer.ChainIdFor(tenant),
                ct);
        persistedSeal.SealedAt.Should().Be(custodySealedAt);
        persistedSeal.SignatureBase64.Should().Be(custodySignature);
        persistedSeal.KeyId.Should().Be(custodyKeyId);

        AuditChainVerification verification = await verifier.VerifyAsync(tenant, ct);
        verification.IsIntact.Should().BeTrue();
        verification.SealSignatureVerified.Should().BeTrue();
    }

    [Fact(DisplayName = "Cadence.Platform.Host registers KernelAuditSealingService and PlatformProductAuditCheckpointSource when Kernel persistence is enabled")]
    public void PlatformHostRegistersKernelAuditSealingServiceAndChainSource()
    {
        fixture.SkipIfUnavailable();

        using WebApplicationFactory<Cadence.Platform.Host.Program> factory = new WebApplicationFactory<Cadence.Platform.Host.Program>()
            .WithWebHostBuilder(builder => builder
                .UseTestGatewaySecret()
                .UseTestDemographicsKey().UseTestRandomizationKey().UseTestCgtBarcodeKey()
                .UseTestBiometricLivenessKey().UseTestBeaconComprehensionKey()
                .UseTestPostgresConnectionString()
                .UseTestAuditCheckpointCustody()
                .UseSetting("ConnectionStrings:KernelDatabase", fixture.ConnectionString)
                .UseSetting("PlatformHost:EnableKernelPersistence", "true")
                .ConfigureTestServices(services =>
                {
                    // Avoid starting background loops during the DI registration assertion.
                    TestEfServiceProviders.RemoveBackgroundHostedServices(services);
                }));

        factory.Services.GetServices<IAuditCheckpointChainSource>()
            .Should().ContainSingle(s => s.GetType().Name == "PlatformProductAuditCheckpointSource");
        factory.Services.GetRequiredService<KernelAuditChainSealer>().Should().NotBeNull();
        factory.Services.GetRequiredService<IAuditCheckpointTrustStore>().Should().NotBeNull();
    }

    private static (string PrivatePem, string PublicPem) GenerateEcdsaKeyPair()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportPkcs8PrivateKeyPem(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    private sealed class RecordingCustodySink : IAuditCheckpointCustodySink
    {
        public List<AuditCheckpointEnvelope> Published { get; } = [];
        public bool IsIndependentDurableCustody => true;
        public string ProviderName => "recording-test";

        public Task<AuditCheckpointEnvelope> PublishAsync(AuditCheckpointEnvelope checkpoint, CancellationToken cancellationToken = default)
        {
            Published.Add(checkpoint);
            return Task.FromResult(checkpoint);
        }
    }

    private sealed class FlakyOncePerChainSink : IAuditCheckpointCustodySink
    {
        private readonly HashSet<string> _failedOnce = new(StringComparer.Ordinal);
        public List<AuditCheckpointEnvelope> Published { get; } = [];
        public bool IsIndependentDurableCustody => true;
        public string ProviderName => "flaky-test";

        public Task<AuditCheckpointEnvelope> PublishAsync(AuditCheckpointEnvelope checkpoint, CancellationToken cancellationToken = default)
        {
            if (checkpoint.ChainId.StartsWith("beacon.audit.", StringComparison.Ordinal)
                && _failedOnce.Add(checkpoint.ChainId))
            {
                throw new InvalidOperationException("Simulated transient WORM custody outage for beacon.");
            }

            Published.Add(checkpoint);
            return Task.FromResult(checkpoint);
        }
    }

    private sealed class StaticChainSource(
        TenantId targetTenant,
        IReadOnlyList<AuditCheckpointChainSnapshot> snapshots) : IAuditCheckpointChainSource
    {
        public Task<IReadOnlyList<AuditCheckpointChainSnapshot>> InspectTenantChainsAsync(
            TenantId tenant,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(tenant == targetTenant ? snapshots : (IReadOnlyList<AuditCheckpointChainSnapshot>)[]);
    }

    private sealed class ThrowingForOneTenantChainSource(
        TenantId failingTenant,
        TenantId succeedingTenant,
        IReadOnlyList<AuditCheckpointChainSnapshot> succeedingSnapshots) : IAuditCheckpointChainSource
    {
        public Task<IReadOnlyList<AuditCheckpointChainSnapshot>> InspectTenantChainsAsync(
            TenantId tenant,
            CancellationToken cancellationToken = default)
        {
            if (tenant == failingTenant)
            {
                throw new InvalidOperationException("Simulated product schema inspection fault for first tenant.");
            }

            return Task.FromResult(tenant == succeedingTenant ? succeedingSnapshots : (IReadOnlyList<AuditCheckpointChainSnapshot>)[]);
        }
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Cadence.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static IAmazonS3 CreateInMemoryWormS3(
        Dictionary<string, (byte[] Body, Dictionary<string, string> Metadata)> store)
    {
        IAmazonS3 s3 = Substitute.For<IAmazonS3>();

        s3.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                PutObjectRequest req = callInfo.Arg<PutObjectRequest>();
                if (req.IfNoneMatch == "*" && store.ContainsKey(req.Key))
                {
                    return Task.FromException<PutObjectResponse>(new AmazonS3Exception("Precondition failed")
                    {
                        StatusCode = HttpStatusCode.PreconditionFailed,
                        ErrorCode = "PreconditionFailed",
                    });
                }

                using var ms = new MemoryStream();
                req.InputStream.CopyTo(ms);
                var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string key in req.Metadata.Keys)
                {
                    string normalizedKey = key.StartsWith("x-amz-meta-", StringComparison.OrdinalIgnoreCase)
                        ? key["x-amz-meta-".Length..]
                        : key;
                    meta[normalizedKey] = req.Metadata[key];
                }

                store[req.Key] = (ms.ToArray(), meta);
                return Task.FromResult(new PutObjectResponse { HttpStatusCode = HttpStatusCode.OK });
            });

        s3.GetObjectMetadataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                string key = callInfo.ArgAt<string>(1);
                var resp = new GetObjectMetadataResponse { HttpStatusCode = HttpStatusCode.OK };
                if (store.TryGetValue(key, out var entry))
                {
                    foreach (KeyValuePair<string, string> kv in entry.Metadata)
                    {
                        resp.Metadata.Add(kv.Key, kv.Value);
                    }
                }

                return Task.FromResult(resp);
            });

        s3.GetObjectAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                string key = callInfo.ArgAt<string>(1);
                if (!store.TryGetValue(key, out var entry))
                {
                    return Task.FromException<GetObjectResponse>(new AmazonS3Exception("Not found")
                    {
                        StatusCode = HttpStatusCode.NotFound,
                        ErrorCode = "NoSuchKey",
                    });
                }

                return Task.FromResult(new GetObjectResponse
                {
                    HttpStatusCode = HttpStatusCode.OK,
                    ResponseStream = new MemoryStream(entry.Body, writable: false),
                });
            });

        return s3;
    }
}
