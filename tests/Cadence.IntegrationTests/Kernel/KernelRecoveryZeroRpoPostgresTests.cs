using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Cli.Commands;
using Cadence.Cli.Services.Recovery;
using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Recovery;
using Cadence.Testing;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 zero-RPO fault-injection qualification tests (<c>PLAT-NFR-703</c>, <c>CORE-FEAT-753</c>,
/// <c>CORE-FEAT-754</c>, <c>CORE-FEAT-755</c>). Exercises <see cref="KernelUnitOfWorkFactory.FaultInjector"/>
/// (<see cref="CommitStage"/>) under acknowledged clinical load, isolated candidate database restore from an
/// exported PostgreSQL 18 snapshot (<c>pg_export_snapshot()</c> / <c>SET TRANSACTION SNAPSHOT</c>), stale-writer
/// epoch fencing (<c>KF001</c> / HTTP 409), and end-to-end Native AOT <c>Cadence.Cli</c> recovery services.
/// Skipped unless <c>CADENCE_TEST_POSTGRES</c> or <c>CADENCE_TEST_DOCKER=1</c> is set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelRecoveryZeroRpoPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private const string Reason = "Zero-RPO fault-injection qualification";

    public void Dispose()
    {
        if (fixture.ConnectionString is null)
        {
            return;
        }

        fixture.UnitOfWork.FaultInjector = null;
        fixture.Authorizer.Policy = null;
        fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
    }

    [Theory(DisplayName = "ZeroRpo_MidCommitAbort_LeavesZeroPartialRowsOrOrphanAudits_AndCleanIdempotentRetrySucceeds")]
    [InlineData(nameof(CommitStage.StateStamped))]
    [InlineData(nameof(CommitStage.AuditAppended))]
    [InlineData(nameof(CommitStage.IdempotencyStaged))]
    [InlineData(nameof(CommitStage.Saved))]
    public async Task ZeroRpoMidCommitAbortLeavesZeroPartialRowsAndCleanRetrySucceeds(string stageName)
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var stage = Enum.Parse<CommitStage>(stageName);

        var tenant = await SeedTenantAsync(ct);
        var idempotencyKey = $"fault-abort-{stageName}-{Guid.NewGuid():N}";
        var orgId = OrganizationId.New();
        var command = new RegisterOrganization(
            tenant,
            orgId,
            $"Faulted Org {stageName}",
            $"F{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}",
            OrganizationKind.Sponsor,
            idempotencyKey,
            Reason);

        // 1. Inject a mid-commit abort fault before commit.
        fixture.UnitOfWork.FaultInjector = s =>
        {
            if (s == stage)
            {
                throw new IOException($"Simulated primary failure at {s}.");
            }
        };

        var abortedAttempt = async () => await fixture.Sender.SendAsync(command, cancellationToken: ct);
        await abortedAttempt.Should().ThrowAsync<IOException>();
        fixture.UnitOfWork.FaultInjector = null;

        // 2. Verify zero partial clinical rows, zero orphan audit entries, and zero orphan idempotency receipts.
        await using (var db = fixture.CreateContext(tenant))
        {
            (await db.Organizations.AsNoTracking().AnyAsync(o => o.Id == orgId, ct)).Should().BeFalse();
            (await db.AuditEntries.AsNoTracking().CountAsync(a => a.TenantId == tenant, ct)).Should().Be(0);
            (await db.IdempotencyRecords.AsNoTracking().CountAsync(r => r.TenantId == tenant, ct)).Should().Be(0);
        }

        (await fixture.AuditChainVerifier.VerifyAsync(tenant, ct)).IsIntact.Should().BeTrue();

        // 3. Clean retry with the exact same idempotency key commits atomically once.
        var retry = await fixture.Sender.SendAsync(command, cancellationToken: ct);
        retry.IsSuccess.Should().BeTrue(retry.Error?.Message);
        retry.Replayed.Should().BeFalse();

        // 4. Subsequent duplicate retry replays without duplicating rows.
        var replay = await fixture.Sender.SendAsync(command, cancellationToken: ct);
        replay.IsSuccess.Should().BeTrue();
        replay.Replayed.Should().BeTrue();

        await using (var db = fixture.CreateContext(tenant))
        {
            (await db.Organizations.AsNoTracking().CountAsync(o => o.Id == orgId, ct)).Should().Be(1);
            (await db.AuditEntries.AsNoTracking().CountAsync(a => a.TenantId == tenant, ct)).Should().Be(1);
            (await db.IdempotencyRecords.AsNoTracking().CountAsync(r => r.TenantId == tenant, ct)).Should().Be(1);
        }

        (await fixture.AuditChainVerifier.VerifyAsync(tenant, ct)).IsIntact.Should().BeTrue();
    }

    [Fact(DisplayName = "ZeroRpo_PostCommitCrashAndIsolatedCandidateRestore_ReconcilesAllAcknowledgedWrites")]
    public async Task ZeroRpoPostCommitCrashAndIsolatedCandidateRestoreReconcilesAllAcknowledgedWrites()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var tenant = await SeedTenantAsync(ct);
        var acknowledgedKeys = new List<string>();
        var acknowledgedOrgIds = new List<OrganizationId>();

        // 1. Drive acknowledged clinical commits under load.
        for (var i = 0; i < 4; i++)
        {
            var orgId = OrganizationId.New();
            var key = $"ack-clinical-{i}-{Guid.NewGuid():N}";
            var res = await fixture.Sender.SendAsync(
                new RegisterOrganization(
                    tenant,
                    orgId,
                    $"Acknowledged Clinical Sponsor {i}",
                    $"AC{i}{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                    OrganizationKind.Sponsor,
                    key,
                    Reason),
                cancellationToken: ct);
            res.IsSuccess.Should().BeTrue(res.Error?.Message);
            acknowledgedKeys.Add(key);
            acknowledgedOrgIds.Add(orgId);
        }

        // Seal the audit chain at the acknowledged watermark.
        await fixture.AuditChainSealer.SealAsync(tenant, ct);

        // 2. Simulate an in-flight unacknowledged crash right before backup capture.
        fixture.UnitOfWork.FaultInjector = s =>
        {
            if (s == CommitStage.Saved)
            {
                throw new IOException("Simulated host crash during uncommitted transaction.");
            }
        };
        var crashedOrgId = OrganizationId.New();
        Func<Task> crashedWrite = () => fixture.Sender.SendAsync(
            new RegisterOrganization(
                tenant,
                crashedOrgId,
                "Uncommitted Crashed Sponsor",
                "CRASH1",
                OrganizationKind.Sponsor,
                $"crashed-{Guid.NewGuid():N}",
                Reason),
            cancellationToken: ct);
        await crashedWrite.Should().ThrowAsync<IOException>();
        fixture.UnitOfWork.FaultInjector = null;

        // 3. Provision a completely isolated throwaway PostgreSQL 18 candidate database without touching primary.
        var candidateDbName = $"cadence_candidate_{Guid.NewGuid():N}";
        var candidateRole = $"{candidateDbName}_app";
        var candidatePassword = Guid.NewGuid().ToString("N");
        var serverAdminConn = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString!) { Database = "postgres" }.ConnectionString;
        var candidateAdminConn = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString!) { Database = candidateDbName }.ConnectionString;
        var candidateAppConn = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString!)
        {
            Database = candidateDbName,
            Username = candidateRole,
            Password = candidatePassword,
        }.ConnectionString;

        await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConn, $"CREATE DATABASE \"{candidateDbName}\"", ct);
        await PostgresTestServer.ExecuteAdminDdlAsync(
            serverAdminConn,
            $"CREATE ROLE \"{candidateRole}\" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{candidatePassword}'",
            ct);

        try
        {
            await KernelDatabase.MigrateAsync(candidateAdminConn, ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(candidateAdminConn, KernelDatabase.GrantAppRoleSql(candidateRole), ct);

            // 4. Capture consistent PG18 snapshot via IKernelBackupCaptureService and export/restore the
            //    exact snapshot point into the isolated candidate database using SET TRANSACTION SNAPSHOT.
            var scope = new RecoveryScope([tenant]);
            var caller = AuthorizedCaller(
                tenant,
                RecoveryCapabilities.CaptureBackup,
                RecoveryCapabilities.ReconcileCandidate,
                RecoveryCapabilities.ActivateRecovery);

            var signingKey = Encoding.UTF8.GetBytes("cadence-zero-rpo-integration-signing-key-32bytes!");
            var cliSigner = new CliRecoverySigner(signingKey);
            var cliAuthorizer = new CliRecoveryScopeAuthorizer();
            var cliCapture = new CliBackupCaptureService(fixture.ConnectionString!, cliAuthorizer, cliSigner, fixture.Clock);

            var captureResult = await cliCapture.CaptureAsync(
                caller,
                new BackupCaptureRequest(scope, Reason),
                artifactExporter: async (snapshotId, token) =>
                {
                    await CopySnapshotToIsolatedCandidateAsync(
                        fixture.AdminConnectionString!,
                        candidateAdminConn,
                        snapshotId,
                        tenant,
                        token);

                    var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"snapshot:{snapshotId}")));
                    return
                    [
                        new BackupArtifactDigest("logical/clinical_records.snap", sha, 1024, "clinical_records"),
                        new BackupArtifactDigest("logical/audit_entries.snap", sha, 512, "audit_entries"),
                        new BackupArtifactDigest("logical/audit_chain_heads.snap", sha, 128, "audit_chain_heads"),
                        new BackupArtifactDigest("logical/audit_chain_seals.snap", sha, 128, "audit_chain_seals"),
                        new BackupArtifactDigest("logical/idempotency_records.snap", sha, 256, "idempotency_records"),
                    ];
                },
                cancellationToken: ct);

            captureResult.IsSuccess.Should().BeTrue(captureResult.Error?.Message);
            var manifest = captureResult.Value!;
            manifest.CompletenessStatus.Should().Be(BackupCompletenessStatus.Complete);
            manifest.IsEligibleForActivation.Should().BeTrue();

            // 5. Reconcile the isolated candidate database via CliRecoveryReconcilerService (IKernelRecoveryReconciler)
            //    and prove RPO = 0: 100% of acknowledged clinical revisions and receipts reconciled against audit_entries & seals.
            var candidateDigest = CliRecoveryReconcilerService.ComputeCandidateDigest(manifest, candidateAppConn);
            var cliReconciler = new CliRecoveryReconcilerService(candidateAppConn, cliAuthorizer, cliSigner, fixture.Clock);
            var reconcileResult = await cliReconciler.ReconcileAsync(caller, manifest, candidateDigest, requireAllChainsSealed: true, cancellationToken: ct);

            reconcileResult.IsSuccess.Should().BeTrue(reconcileResult.Error?.Message);
            var report = reconcileResult.Value!;
            report.Status.Should().Be(ReconciliationStatus.Verified);
            report.EligibleForActivation.Should().BeTrue();
            report.Certificate.Should().NotBeNull();
            report.BlockingReasons.Should().BeEmpty();
            report.ReceiptOutcomes.Should().HaveCount(acknowledgedKeys.Count);
            report.ReceiptOutcomes.Select(r => r.IdempotencyKey).Should().BeEquivalentTo(acknowledgedKeys);
            report.ReceiptOutcomes.Should().OnlyContain(r => r.HasMatchingAuditTransition);
            report.VersionOutcomes.Should().HaveCount(acknowledgedOrgIds.Count);
            report.VersionOutcomes.Should().OnlyContain(v => v.HasMatchingAuditTransition);

            // 6. Activate the isolated candidate via CliRecoveryActivationService and verify epoch fencing & intact audit chain.
            var cliActivator = new CliRecoveryActivationService(candidateAppConn, cliAuthorizer, cliSigner, fixture.Clock);
            var activateResult = await cliActivator.ActivateAsync(
                caller,
                new RecoveryActivationRequest(scope, manifest.BackupId, candidateDigest, report.Certificate!, Reason),
                ct);

            activateResult.IsSuccess.Should().BeTrue(activateResult.Error?.Message);
            var activeEpoch = activateResult.Value!.ActiveEpoch;
            activeEpoch.Should().BeGreaterThan(0);

            var alignment = await cliActivator.VerifyWriteAuthorityAlignmentAsync(activeEpoch, ct);
            alignment.IsAligned.Should().BeTrue();

            // Verify stale writer directly against the isolated candidate triggers SQLSTATE KF001.
            await using var staleConn = new NpgsqlConnection(candidateAppConn);
            await staleConn.OpenAsync(ct);
            await using var staleTx = await staleConn.BeginTransactionAsync(ct);
            await using (var setTenant = new NpgsqlCommand("SELECT pg_catalog.set_config('cadence.tenant_id', @t, true)", staleConn, staleTx))
            {
                setTenant.Parameters.AddWithValue("t", tenant.Value.ToString("D"));
                await setTenant.ExecuteNonQueryAsync(ct);
            }

            await using (var setEpoch = new NpgsqlCommand("SELECT pg_catalog.set_config('cadence.writer_epoch', @e, true)", staleConn, staleTx))
            {
                setEpoch.Parameters.AddWithValue("e", (activeEpoch - 1).ToString());
                await setEpoch.ExecuteNonQueryAsync(ct);
            }

            await using var staleInsert = new NpgsqlCommand(
                """
                INSERT INTO kernel.idempotency_records
                    (tenant_id, idempotency_key, command_type, request_hash, result_json, activity_id, recorded_at)
                VALUES
                    (@tenant, 'stale-writer-retry', 'RegisterOrganization', repeat('a', 64), '{}', @activity, NOW())
                """,
                staleConn,
                staleTx);
            staleInsert.Parameters.AddWithValue("tenant", tenant.Value);
            staleInsert.Parameters.AddWithValue("activity", Guid.CreateVersion7());

            var ex = await Assert.ThrowsAsync<PostgresException>(() => staleInsert.ExecuteNonQueryAsync(ct));
            ex.SqlState.Should().Be("KF001");
            await staleTx.RollbackAsync(ct);

            // Verify candidate audit chain remains 100% intact after activation and rejected stale write.
            await using var verifyConn = new NpgsqlConnection(candidateAppConn);
            await verifyConn.OpenAsync(ct);
            await using var verifyTx = await verifyConn.BeginTransactionAsync(ct);
            var chain = await CliKernelAuditVerifier.VerifyTenantAsync(verifyConn, verifyTx, tenant, ct);
            chain.IsIntact.Should().BeTrue(chain.Problem);
            chain.EntriesChecked.Should().Be(acknowledgedKeys.Count + 1);
            await verifyTx.CommitAsync(ct);
        }
        finally
        {
            using (var c1 = new NpgsqlConnection(candidateAppConn))
            {
                NpgsqlConnection.ClearPool(c1);
            }

            using (var c2 = new NpgsqlConnection(candidateAdminConn))
            {
                NpgsqlConnection.ClearPool(c2);
            }

            await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConn, $"DROP DATABASE IF EXISTS \"{candidateDbName}\" WITH (FORCE)", ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConn, $"DROP ROLE IF EXISTS \"{candidateRole}\"", ct);
        }
    }

    [Fact(DisplayName = "ZeroRpo_StaleWriterRetryAfterActivation_ReturnsWriteAuthorityFenced409AndZeroMutations")]
    public async Task ZeroRpoStaleWriterRetryAfterActivationReturnsWriteAuthorityFenced409AndZeroMutations()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var tenant = await SeedTenantAsync(ct);
        var initial = await fixture.Sender.SendAsync(
            new RegisterOrganization(tenant, OrganizationId.New(), "Pre-Failover Org", "PREF1", OrganizationKind.Sponsor, $"pre-{Guid.NewGuid():N}", Reason),
            cancellationToken: ct);
        initial.IsSuccess.Should().BeTrue();

        await fixture.AuditChainSealer.SealAsync(tenant, ct);

        var scope = new RecoveryScope([tenant]);
        var caller = AuthorizedCaller(
            tenant,
            RecoveryCapabilities.CaptureBackup,
            RecoveryCapabilities.ReconcileCandidate,
            RecoveryCapabilities.ActivateRecovery);

        var manifest = (await fixture.BackupCapture.CaptureAsync(caller, new BackupCaptureRequest(scope, Reason), cancellationToken: ct)).Value!;
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"stale-retry-{tenant}")));
        var report = (await fixture.RecoveryReconciler.ReconcileAsync(caller, manifest, digest, requireAllChainsSealed: true, cancellationToken: ct)).Value!;
        report.Status.Should().Be(ReconciliationStatus.Verified);

        // Activate recovery without aligning the stale writer's host epoch.
        var activation = await fixture.RecoveryActivation.ActivateAsync(
            caller,
            new RecoveryActivationRequest(scope, manifest.BackupId, digest, report.Certificate!, Reason, AlignCurrentHost: false),
            ct);
        activation.IsSuccess.Should().BeTrue();

        var chainBefore = await fixture.AuditChainVerifier.VerifyAsync(tenant, ct);
        chainBefore.IsIntact.Should().BeTrue();

        var staleOrgId = OrganizationId.New();
        var staleRetry = await fixture.Sender.SendAsync(
            new RegisterOrganization(tenant, staleOrgId, "Stale Writer Org", "STALE1", OrganizationKind.Sponsor, $"stale-{Guid.NewGuid():N}", Reason),
            cancellationToken: ct);

        staleRetry.IsSuccess.Should().BeFalse();
        staleRetry.Error.Should().Be(KernelErrors.WriteAuthorityFenced);
        staleRetry.Error!.HttpStatus.Should().Be(409);

        await using (var db = fixture.CreateContext(tenant))
        {
            (await db.Organizations.AsNoTracking().AnyAsync(o => o.Id == staleOrgId, ct)).Should().BeFalse();
        }

        var chainAfter = await fixture.AuditChainVerifier.VerifyAsync(tenant, ct);
        chainAfter.IsIntact.Should().BeTrue();
        chainAfter.EntriesChecked.Should().Be(chainBefore.EntriesChecked);

        // Restore host alignment so subsequent fixture tests remain aligned.
        await fixture.WriteAuthorityGuard.SyncWithDatabaseAsync(ct);
    }

    private async Task<TenantId> SeedTenantAsync(CancellationToken ct)
    {
        var graph = KernelSchemaPostgresTests.NewGraph();
        await fixture.SeedAsync(graph.Tenant);
        await fixture.WriteAuthorityGuard.SyncWithDatabaseAsync(ct);
        fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
        fixture.Authorizer.Policy = (_, _) => AuthorizationDecision.Permit("zero-rpo qualification");
        return graph.Tenant.Id;
    }

    private static RecoveryCallerContext AuthorizedCaller(TenantId tenant, params string[] capabilities) =>
        new(
            Actor.Person("zero-rpo-operator@cadence.test"),
            new HashSet<string>(capabilities, StringComparer.Ordinal),
            new HashSet<TenantId> { tenant });

    /// <summary>
    /// Attaches to the primary's exported PostgreSQL 18 <c>REPEATABLE READ</c> snapshot via
    /// <c>SET TRANSACTION SNAPSHOT</c> and copies the tenant's consistent clinical, provenance, audit, seal, and
    /// idempotency tables into the isolated candidate database.
    /// </summary>
    private static async Task CopySnapshotToIsolatedCandidateAsync(
        string primaryAdminConnStr,
        string candidateAdminConnStr,
        string snapshotId,
        TenantId tenantId,
        CancellationToken ct)
    {
        var tables = new[]
        {
            "tenants",
            "organizations",
            "provenance_activities",
            "audit_entries",
            "audit_chain_heads",
            "audit_chain_seals",
            "idempotency_records",
        };

        await using var sourceConn = new NpgsqlConnection(primaryAdminConnStr);
        await sourceConn.OpenAsync(ct);
        await using var sourceTx = await sourceConn.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using (var setSnap = new NpgsqlCommand($"SET TRANSACTION SNAPSHOT '{snapshotId.Replace("'", "''", StringComparison.Ordinal)}'", sourceConn, sourceTx))
        {
            await setSnap.ExecuteNonQueryAsync(ct);
        }

        await using var targetConn = new NpgsqlConnection(candidateAdminConnStr);
        await targetConn.OpenAsync(ct);
        await using var targetTx = await targetConn.BeginTransactionAsync(ct);
        await using (var replicaRole = new NpgsqlCommand("SET LOCAL session_replication_role = 'replica'", targetConn, targetTx))
        {
            await replicaRole.ExecuteNonQueryAsync(ct);
        }

        foreach (var table in tables)
        {
            var filterCol = table == "tenants" ? "id" : "tenant_id";
            var selectSql = $"SELECT * FROM kernel.\"{table}\" WHERE \"{filterCol}\" = @tenant";
            var rows = new List<(string[] Columns, string[] DataTypes, object[] Values)>();

            await using (var readCmd = new NpgsqlCommand(selectSql, sourceConn, sourceTx))
            {
                readCmd.Parameters.AddWithValue("tenant", tenantId.Value);
                await using var reader = await readCmd.ExecuteReaderAsync(ct);
                var cols = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
                var dataTypes = Enumerable.Range(0, reader.FieldCount).Select(reader.GetDataTypeName).ToArray();
                while (await reader.ReadAsync(ct))
                {
                    var vals = new object[reader.FieldCount];
                    reader.GetValues(vals);
                    rows.Add((cols, dataTypes, vals));
                }
            }

            foreach (var (cols, dataTypes, vals) in rows)
            {
                var colList = string.Join(", ", cols.Select(c => $"\"{c}\""));
                var paramList = string.Join(", ", Enumerable.Range(0, cols.Length).Select(i => $"@p{i}"));
                var insertSql = $"INSERT INTO kernel.\"{table}\" ({colList}) VALUES ({paramList})";
                await using var writeCmd = new NpgsqlCommand(insertSql, targetConn, targetTx);
                for (var i = 0; i < cols.Length; i++)
                {
                    var value = vals[i] ?? DBNull.Value;
                    if (string.Equals(dataTypes[i], "jsonb", StringComparison.OrdinalIgnoreCase))
                    {
                        writeCmd.Parameters.Add(new NpgsqlParameter($"p{i}", NpgsqlTypes.NpgsqlDbType.Jsonb) { Value = value });
                    }
                    else if (string.Equals(dataTypes[i], "json", StringComparison.OrdinalIgnoreCase))
                    {
                        writeCmd.Parameters.Add(new NpgsqlParameter($"p{i}", NpgsqlTypes.NpgsqlDbType.Json) { Value = value });
                    }
                    else
                    {
                        writeCmd.Parameters.AddWithValue($"p{i}", value);
                    }
                }

                await writeCmd.ExecuteNonQueryAsync(ct);
            }
        }

        await targetTx.CommitAsync(ct);
        await sourceTx.CommitAsync(ct);
    }
}
