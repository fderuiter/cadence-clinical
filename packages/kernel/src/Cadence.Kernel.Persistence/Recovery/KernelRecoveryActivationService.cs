using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;

using Npgsql;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>
/// Authorized recovery activation workflow (<c>CORE-FEAT-755</c>). Validates <c>recovery.activate</c> scope
/// authority and the signed <see cref="ReconciliationCertificate"/>, atomically advances
/// <c>kernel.recovery_epochs</c>, records a fencing audit entry in each in-scope tenant's Merkle audit chain, and
/// fences all prior write epochs.
/// </summary>
internal sealed class KernelRecoveryActivationService(
    KernelConnectionString connectionString,
    IRecoveryScopeAuthorizer scopeAuthorizer,
    RecoveryManifestSigner signer,
    KernelWriteAuthorityGuard writeAuthorityGuard,
    IClock clock) : IKernelRecoveryActivationService
{
    private static readonly long ActivationLockKey =
        BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes("cadence:kernel:recovery_epoch_activation")));

    /// <inheritdoc />
    public async Task<CommandResult<RecoveryActivationOutcome>> ActivateAsync(
        RecoveryCallerContext caller,
        RecoveryActivationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (scopeAuthorizer.Authorize(caller, request.Scope, RecoveryCapabilities.ActivateRecovery) is { } denial)
        {
            return denial;
        }

        if (string.IsNullOrWhiteSpace(request.ReasonForChange)
            || request.ReasonForChange.Trim().Length < KernelCommandPipeline.MinimumReasonLength)
        {
            return KernelErrors.ReasonForChangeRequired;
        }

        if (request.Certificate is null
            || request.Certificate.BackupId != request.BackupId
            || !string.Equals(request.Certificate.CandidateDigest, request.CandidateDigest, StringComparison.Ordinal)
            || !signer.VerifyCertificateSignature(request.Certificate))
        {
            return RecoveryErrors.InvalidCertificate;
        }

        var activatedAt = KernelTimestamps.ToStoredPrecision(clock.UtcNow);
        var activityId = Guid.CreateVersion7(activatedAt);
        var orderedTenants = request.Scope.TenantIds.Distinct().OrderBy(t => t.Value).ToList();
        var auditSequences = new Dictionary<TenantId, long>(orderedTenants.Count);

        await using var connection = new NpgsqlConnection(connectionString.Value);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        await using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@key)", connection, transaction))
        {
            lockCmd.Parameters.AddWithValue("key", ActivationLockKey);
            await lockCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        long previousEpoch;
        await using (var epochCmd = new NpgsqlCommand("SELECT COALESCE(MAX(epoch_number), 0) FROM kernel.recovery_epochs", connection, transaction))
        {
            var scalar = await epochCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            previousEpoch = Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
        }

        var newEpoch = previousEpoch + 1;

        const string insertEpochSql = """
            INSERT INTO kernel.recovery_epochs
                (epoch_number, backup_id, certificate_id, candidate_digest, activated_by, activated_at, reason_for_change)
            VALUES
                (@epoch, @backup_id, @certificate_id, @candidate_digest, @activated_by, @activated_at, @reason)
            """;
        await using (var insertCmd = new NpgsqlCommand(insertEpochSql, connection, transaction))
        {
            insertCmd.Parameters.AddWithValue("epoch", newEpoch);
            insertCmd.Parameters.AddWithValue("backup_id", request.BackupId);
            insertCmd.Parameters.AddWithValue("certificate_id", request.Certificate.CertificateId);
            insertCmd.Parameters.AddWithValue("candidate_digest", request.CandidateDigest);
            insertCmd.Parameters.AddWithValue("activated_by", caller.Actor.Id);
            insertCmd.Parameters.AddWithValue("activated_at", activatedAt);
            insertCmd.Parameters.AddWithValue("reason", request.ReasonForChange);
            await insertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // Bind the transaction-local writer epoch so PostgreSQL's fencing trigger permits this activation's audit entries.
        const string setEpochSql = $"SELECT pg_catalog.set_config('{RecoveryEpochSql.WriterEpochSetting}', @epoch, true)";
        await using (var bindCmd = new NpgsqlCommand(setEpochSql, connection, transaction))
        {
            bindCmd.Parameters.AddWithValue("epoch", newEpoch.ToString(CultureInfo.InvariantCulture));
            await bindCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var fencingPayload = JsonSerializer.Serialize(new
        {
            previous_epoch = previousEpoch,
            active_epoch = newEpoch,
            backup_id = request.BackupId,
            certificate_id = request.Certificate.CertificateId,
            candidate_digest = request.CandidateDigest,
            fenced_prior_epochs = true,
        });

        foreach (var tenantId in orderedTenants)
        {
            var seq = await AppendFencingAuditEntryAsync(
                connection,
                transaction,
                tenantId,
                activityId,
                activatedAt,
                caller.Actor.Id,
                newEpoch,
                request.ReasonForChange,
                fencingPayload,
                cancellationToken).ConfigureAwait(false);
            auditSequences[tenantId] = seq;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        if (request.AlignCurrentHost)
        {
            writeAuthorityGuard.SetHostEpoch(newEpoch);
        }

        return CommandResult<RecoveryActivationOutcome>.Success(new RecoveryActivationOutcome(
            previousEpoch,
            newEpoch,
            request.BackupId,
            request.Certificate.CertificateId,
            activatedAt,
            auditSequences));
    }

    private static async Task<long> AppendFencingAuditEntryAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        TenantId tenantId,
        Guid activityId,
        DateTimeOffset recordedAt,
        string actorId,
        long newEpoch,
        string reasonForChange,
        string changesJson,
        CancellationToken cancellationToken)
    {
        const string setTenantSql = $"SELECT pg_catalog.set_config('{TenantIsolationSql.TenantSetting}', @tenant, true)";
        await using (var setTenant = new NpgsqlCommand(setTenantSql, connection, transaction))
        {
            setTenant.Parameters.AddWithValue("tenant", tenantId.Value.ToString("D"));
            await setTenant.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        const string ensureHeadSql = """
            INSERT INTO kernel.audit_chain_heads (tenant_id, last_sequence, last_hash)
            VALUES (@tenant, 0, '')
            ON CONFLICT (tenant_id) DO NOTHING
            """;
        await using (var ensureCmd = new NpgsqlCommand(ensureHeadSql, connection, transaction))
        {
            ensureCmd.Parameters.AddWithValue("tenant", tenantId.Value);
            await ensureCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        long lastSequence;
        string lastHash;
        const string lockHeadSql = """
            SELECT last_sequence, last_hash
            FROM kernel.audit_chain_heads
            WHERE tenant_id = @tenant
            FOR UPDATE
            """;
        await using (var headCmd = new NpgsqlCommand(lockHeadSql, connection, transaction))
        {
            headCmd.Parameters.AddWithValue("tenant", tenantId.Value);
            await using var reader = await headCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Audit chain head missing for tenant {tenantId}.");
            }

            lastSequence = reader.GetInt64(0);
            lastHash = reader.GetString(1);
        }

        var entry = new AuditEntryRecord
        {
            Id = Guid.CreateVersion7(recordedAt),
            TenantId = tenantId,
            Sequence = lastSequence + 1,
            RecordedAt = recordedAt,
            OccurredValid = null,
            ActorId = actorId,
            DelegatedClientId = null,
            Action = "RecoveryEpochActivated",
            Outcome = "Committed",
            AggregateType = "RecoveryEpoch",
            AggregateId = newEpoch.ToString(CultureInfo.InvariantCulture),
            AggregateVersion = newEpoch,
            ReasonForChange = reasonForChange,
            ActivityId = activityId,
            Changes = changesJson,
            PredecessorHash = lastHash,
            HashVersion = KernelAuditHash.EnvelopeV2,
        };
        entry.Hash = KernelAuditHash.Compute(entry);

        const string insertAuditSql = """
            INSERT INTO kernel.audit_entries
                (id, tenant_id, sequence, recorded_at, occurred_valid, actor_id, delegated_client_id,
                 action, outcome, aggregate_type, aggregate_id, aggregate_version, reason_for_change,
                 activity_id, changes, predecessor_hash, hash_version, hash)
            VALUES
                (@id, @tenant_id, @sequence, @recorded_at, @occurred_valid, @actor_id, @delegated_client_id,
                 @action, @outcome, @aggregate_type, @aggregate_id, @aggregate_version, @reason_for_change,
                 @activity_id, @changes, @predecessor_hash, @hash_version, @hash)
            """;
        await using (var auditCmd = new NpgsqlCommand(insertAuditSql, connection, transaction))
        {
            auditCmd.Parameters.AddWithValue("id", entry.Id);
            auditCmd.Parameters.AddWithValue("tenant_id", entry.TenantId.Value);
            auditCmd.Parameters.AddWithValue("sequence", entry.Sequence);
            auditCmd.Parameters.AddWithValue("recorded_at", entry.RecordedAt);
            auditCmd.Parameters.AddWithValue("occurred_valid", DBNull.Value);
            auditCmd.Parameters.AddWithValue("actor_id", entry.ActorId);
            auditCmd.Parameters.AddWithValue("delegated_client_id", DBNull.Value);
            auditCmd.Parameters.AddWithValue("action", entry.Action);
            auditCmd.Parameters.AddWithValue("outcome", entry.Outcome);
            auditCmd.Parameters.AddWithValue("aggregate_type", entry.AggregateType!);
            auditCmd.Parameters.AddWithValue("aggregate_id", entry.AggregateId!);
            auditCmd.Parameters.AddWithValue("aggregate_version", entry.AggregateVersion!.Value);
            auditCmd.Parameters.AddWithValue("reason_for_change", entry.ReasonForChange);
            auditCmd.Parameters.AddWithValue("activity_id", entry.ActivityId);
            auditCmd.Parameters.AddWithValue("changes", entry.Changes);
            auditCmd.Parameters.AddWithValue("predecessor_hash", entry.PredecessorHash);
            auditCmd.Parameters.AddWithValue("hash_version", entry.HashVersion);
            auditCmd.Parameters.AddWithValue("hash", entry.Hash);
            await auditCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        const string updateHeadSql = """
            UPDATE kernel.audit_chain_heads
            SET last_sequence = @sequence, last_hash = @hash
            WHERE tenant_id = @tenant
            """;
        await using (var updateCmd = new NpgsqlCommand(updateHeadSql, connection, transaction))
        {
            updateCmd.Parameters.AddWithValue("sequence", entry.Sequence);
            updateCmd.Parameters.AddWithValue("hash", entry.Hash);
            updateCmd.Parameters.AddWithValue("tenant", tenantId.Value);
            await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var clearTenant = new NpgsqlCommand(setTenantSql, connection, transaction))
        {
            clearTenant.Parameters.AddWithValue("tenant", string.Empty);
            await clearTenant.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return entry.Sequence;
    }
}
