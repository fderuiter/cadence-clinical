using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Recovery;

/// <summary>
/// Shared Native AOT-compatible recovery epoch activation and fencing-audit writer used by both
/// <c>Cadence.Cli</c> and <c>Cadence.Kernel.Persistence</c>.
/// </summary>
public static class RecoveryActivationShared
{
    public const int MinimumReasonLength = 3;

    private static readonly long ActivationLockKey =
        BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes("cadence:kernel:recovery_epoch_activation")));

    public static async Task<RecoveryActivationOutcome> ActivateInTransactionAsync(
        DbConnection connection,
        DbTransaction transaction,
        RecoveryCallerContext caller,
        RecoveryActivationRequest request,
        DateTimeOffset activatedAt,
        string writerEpochSetting,
        string tenantSetting,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        var activityId = Guid.CreateVersion7(activatedAt);
        var orderedTenants = request.Scope.TenantIds.Distinct().OrderBy(t => t.Value).ToList();
        var auditSequences = new Dictionary<TenantId, long>(orderedTenants.Count);

        await using (var lockCmd = CreateCommand(connection, transaction, "SELECT pg_advisory_xact_lock(@key)"))
        {
            AddParam(lockCmd, "key", ActivationLockKey);
            await lockCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var previousEpoch = await RecoverySharedLogic
            .ReadActiveEpochAsync(connection, transaction, cancellationToken)
            .ConfigureAwait(false);
        var newEpoch = previousEpoch + 1;

        const string insertEpochSql = """
            INSERT INTO kernel.recovery_epochs
                (epoch_number, backup_id, certificate_id, candidate_digest, activated_by, activated_at, reason_for_change)
            VALUES
                (@epoch, @backup_id, @certificate_id, @candidate_digest, @activated_by, @activated_at, @reason)
            """;
        await using (var insertCmd = CreateCommand(connection, transaction, insertEpochSql))
        {
            AddParam(insertCmd, "epoch", newEpoch);
            AddParam(insertCmd, "backup_id", request.BackupId);
            AddParam(insertCmd, "certificate_id", request.Certificate!.CertificateId);
            AddParam(insertCmd, "candidate_digest", request.CandidateDigest);
            AddParam(insertCmd, "activated_by", caller.Actor.Id);
            AddParam(insertCmd, "activated_at", activatedAt);
            AddParam(insertCmd, "reason", request.ReasonForChange);
            await insertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await SetLocalConfigAsync(
            connection,
            transaction,
            writerEpochSetting,
            newEpoch.ToString(CultureInfo.InvariantCulture),
            cancellationToken).ConfigureAwait(false);

        var fencingPayload = RecoveryCanonicalSigner.SerializeFencingPayload(
            previousEpoch,
            newEpoch,
            request.BackupId,
            request.Certificate.CertificateId,
            request.CandidateDigest);

        foreach (var tenantId in orderedTenants)
        {
            var seq = await AppendFencingAuditEntryAsync(
                connection,
                transaction,
                tenantSetting,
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

        return new RecoveryActivationOutcome(
            previousEpoch,
            newEpoch,
            request.BackupId,
            request.Certificate.CertificateId,
            activatedAt,
            auditSequences);
    }

    private static async Task<long> AppendFencingAuditEntryAsync(
        DbConnection connection,
        DbTransaction transaction,
        string tenantSetting,
        TenantId tenantId,
        Guid activityId,
        DateTimeOffset recordedAt,
        string actorId,
        long newEpoch,
        string reasonForChange,
        string changesJson,
        CancellationToken cancellationToken)
    {
        await SetLocalConfigAsync(connection, transaction, tenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);

        const string ensureHeadSql = """
            INSERT INTO kernel.audit_chain_heads (tenant_id, last_sequence, last_hash)
            VALUES (@tenant, 0, '')
            ON CONFLICT (tenant_id) DO NOTHING
            """;
        await using (var ensureCmd = CreateCommand(connection, transaction, ensureHeadSql))
        {
            AddParam(ensureCmd, "tenant", tenantId.Value);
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
        await using (var headCmd = CreateCommand(connection, transaction, lockHeadSql))
        {
            AddParam(headCmd, "tenant", tenantId.Value);
            await using var reader = await headCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Audit chain head missing for tenant {tenantId}.");
            }

            lastSequence = reader.GetInt64(0);
            lastHash = reader.GetString(1);
        }

        var nextSequence = lastSequence + 1;
        var entryId = Guid.CreateVersion7(recordedAt);
        var aggregateId = newEpoch.ToString(CultureInfo.InvariantCulture);

        var hashInput = new KernelAuditHashInput(
            tenantId,
            nextSequence,
            recordedAt,
            OccurredValid: null,
            actorId,
            DelegatedClientId: null,
            Action: "RecoveryEpochActivated",
            Outcome: "Committed",
            AggregateType: "RecoveryEpoch",
            AggregateId: aggregateId,
            AggregateVersion: newEpoch,
            ReasonForChange: reasonForChange,
            ActivityId: activityId,
            Changes: changesJson,
            PredecessorHash: lastHash,
            HashVersion: KernelAuditCanonicalHash.EnvelopeV2);

        var hash = KernelAuditCanonicalHash.Compute(in hashInput);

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
        await using (var auditCmd = CreateCommand(connection, transaction, insertAuditSql))
        {
            AddParam(auditCmd, "id", entryId);
            AddParam(auditCmd, "tenant_id", tenantId.Value);
            AddParam(auditCmd, "sequence", nextSequence);
            AddParam(auditCmd, "recorded_at", recordedAt);
            AddParam(auditCmd, "occurred_valid", DBNull.Value);
            AddParam(auditCmd, "actor_id", actorId);
            AddParam(auditCmd, "delegated_client_id", DBNull.Value);
            AddParam(auditCmd, "action", "RecoveryEpochActivated");
            AddParam(auditCmd, "outcome", "Committed");
            AddParam(auditCmd, "aggregate_type", "RecoveryEpoch");
            AddParam(auditCmd, "aggregate_id", aggregateId);
            AddParam(auditCmd, "aggregate_version", newEpoch);
            AddParam(auditCmd, "reason_for_change", reasonForChange);
            AddParam(auditCmd, "activity_id", activityId);
            AddParam(auditCmd, "changes", changesJson);
            AddParam(auditCmd, "predecessor_hash", lastHash);
            AddParam(auditCmd, "hash_version", KernelAuditCanonicalHash.EnvelopeV2);
            AddParam(auditCmd, "hash", hash);
            await auditCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        const string updateHeadSql = """
            UPDATE kernel.audit_chain_heads
            SET last_sequence = @sequence, last_hash = @hash
            WHERE tenant_id = @tenant
            """;
        await using (var updateCmd = CreateCommand(connection, transaction, updateHeadSql))
        {
            AddParam(updateCmd, "sequence", nextSequence);
            AddParam(updateCmd, "hash", hash);
            AddParam(updateCmd, "tenant", tenantId.Value);
            await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await SetLocalConfigAsync(connection, transaction, tenantSetting, string.Empty, cancellationToken)
            .ConfigureAwait(false);

        return nextSequence;
    }

    private static async Task SetLocalConfigAsync(
        DbConnection connection,
        DbTransaction transaction,
        string settingName,
        string value,
        CancellationToken cancellationToken)
    {
        await using var cmd = CreateCommand(connection, transaction, "SELECT pg_catalog.set_config(@setting, @val, true)");
        AddParam(cmd, "setting", settingName);
        AddParam(cmd, "val", value);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static DbCommand CreateCommand(DbConnection connection, DbTransaction transaction, string sql)
    {
        var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        return cmd;
    }

    private static void AddParam(DbCommand cmd, string name, object value)
    {
        var param = cmd.CreateParameter();
        param.ParameterName = name;
        param.Value = value;
        cmd.Parameters.Add(param);
    }
}
