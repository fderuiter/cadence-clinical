using System;
using System.Buffers;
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

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;

using Npgsql;

namespace Cadence.Cli.Services.Recovery;

/// <summary>
/// Native AOT-compatible <see cref="IKernelRecoveryActivationService"/> backed by Npgsql (<c>CORE-FEAT-755</c>).
/// Validates <c>recovery.activate</c> authority and the signed <see cref="ReconciliationCertificate"/>, monotonically
/// advances <c>kernel.recovery_epochs</c>, records a <c>RecoveryEpochActivated</c> audit link per in-scope tenant,
/// and verifies write-authority fencing alignment.
/// </summary>
public sealed class CliRecoveryActivationService(
    string connectionString,
    IRecoveryScopeAuthorizer scopeAuthorizer,
    CliRecoverySigner signer,
    IClock? clock = null) : IKernelRecoveryActivationService
{
    private const int MinimumReasonLength = 3;

    private static readonly KernelError ReasonForChangeRequired =
        new("K.ReasonForChangeRequired", 400, "A reason for change is required for every mutation.");

    private static readonly long ActivationLockKey =
        BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes("cadence:kernel:recovery_epoch_activation")));

    private readonly IClock _clock = clock ?? SystemClock.Instance;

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
            || request.ReasonForChange.Trim().Length < MinimumReasonLength)
        {
            return ReasonForChangeRequired;
        }

        if (request.Certificate is null
            || request.Certificate.BackupId != request.BackupId
            || !string.Equals(request.Certificate.CandidateDigest, request.CandidateDigest, StringComparison.Ordinal)
            || !signer.VerifyCertificateSignature(request.Certificate))
        {
            return RecoveryErrors.InvalidCertificate;
        }

        var activatedAt = KernelTimestamps.ToStoredPrecision(_clock.UtcNow);
        var activityId = Guid.CreateVersion7(activatedAt);
        var orderedTenants = request.Scope.TenantIds.Distinct().OrderBy(t => t.Value).ToList();
        var auditSequences = new Dictionary<TenantId, long>(orderedTenants.Count);

        await using var connection = new NpgsqlConnection(connectionString);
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

        const string setEpochSql = $"SELECT pg_catalog.set_config('{CliKernelAuditVerifier.WriterEpochSetting}', @epoch, true)";
        await using (var bindCmd = new NpgsqlCommand(setEpochSql, connection, transaction))
        {
            bindCmd.Parameters.AddWithValue("epoch", newEpoch.ToString(CultureInfo.InvariantCulture));
            await bindCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var fencingPayload = SerializeFencingPayload(
            previousEpoch, newEpoch, request.BackupId, request.Certificate.CertificateId, request.CandidateDigest);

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

        return CommandResult<RecoveryActivationOutcome>.Success(new RecoveryActivationOutcome(
            previousEpoch,
            newEpoch,
            request.BackupId,
            request.Certificate.CertificateId,
            activatedAt,
            auditSequences));
    }

    /// <summary>Verifies that PostgreSQL's authoritative <c>kernel.recovery_epochs</c> matches <paramref name="expectedEpoch"/>.</summary>
    public async Task<WriteAuthorityStatus> VerifyWriteAuthorityAlignmentAsync(
        long expectedEpoch,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("SELECT COALESCE(MAX(epoch_number), 0) FROM kernel.recovery_epochs", connection);
        var scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        var activeEpoch = Convert.ToInt64(scalar, CultureInfo.InvariantCulture);

        var aligned = expectedEpoch == activeEpoch;
        var detail = aligned
            ? $"Write authority aligned at recovery epoch {activeEpoch}."
            : $"Write authority fenced: expected epoch {expectedEpoch} does not match authoritative epoch {activeEpoch}.";

        return new WriteAuthorityStatus(aligned, expectedEpoch, activeEpoch, detail);
    }

    private static string SerializeFencingPayload(
        long previousEpoch,
        long activeEpoch,
        Guid backupId,
        Guid certificateId,
        string candidateDigest)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("previous_epoch", previousEpoch);
            writer.WriteNumber("active_epoch", activeEpoch);
            writer.WriteString("backup_id", backupId.ToString("D"));
            writer.WriteString("certificate_id", certificateId.ToString("D"));
            writer.WriteString("candidate_digest", candidateDigest);
            writer.WriteBoolean("fenced_prior_epochs", true);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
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
        await CliKernelAuditVerifier.SetLocalTenantAsync(connection, transaction, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);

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

        var nextSequence = lastSequence + 1;
        var entryId = Guid.CreateVersion7(recordedAt);
        var aggregateId = newEpoch.ToString(CultureInfo.InvariantCulture);

        var row = new CliAuditEntryRow(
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
            HashVersion: CliKernelAuditVerifier.EnvelopeV2,
            Hash: string.Empty);

        var hash = CliKernelAuditVerifier.ComputeHash(row);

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
            auditCmd.Parameters.AddWithValue("id", entryId);
            auditCmd.Parameters.AddWithValue("tenant_id", tenantId.Value);
            auditCmd.Parameters.AddWithValue("sequence", nextSequence);
            auditCmd.Parameters.AddWithValue("recorded_at", recordedAt);
            auditCmd.Parameters.AddWithValue("occurred_valid", DBNull.Value);
            auditCmd.Parameters.AddWithValue("actor_id", actorId);
            auditCmd.Parameters.AddWithValue("delegated_client_id", DBNull.Value);
            auditCmd.Parameters.AddWithValue("action", "RecoveryEpochActivated");
            auditCmd.Parameters.AddWithValue("outcome", "Committed");
            auditCmd.Parameters.AddWithValue("aggregate_type", "RecoveryEpoch");
            auditCmd.Parameters.AddWithValue("aggregate_id", aggregateId);
            auditCmd.Parameters.AddWithValue("aggregate_version", newEpoch);
            auditCmd.Parameters.AddWithValue("reason_for_change", reasonForChange);
            auditCmd.Parameters.AddWithValue("activity_id", activityId);
            auditCmd.Parameters.AddWithValue("changes", changesJson);
            auditCmd.Parameters.AddWithValue("predecessor_hash", lastHash);
            auditCmd.Parameters.AddWithValue("hash_version", CliKernelAuditVerifier.EnvelopeV2);
            auditCmd.Parameters.AddWithValue("hash", hash);
            await auditCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        const string updateHeadSql = """
            UPDATE kernel.audit_chain_heads
            SET last_sequence = @sequence, last_hash = @hash
            WHERE tenant_id = @tenant
            """;
        await using (var updateCmd = new NpgsqlCommand(updateHeadSql, connection, transaction))
        {
            updateCmd.Parameters.AddWithValue("sequence", nextSequence);
            updateCmd.Parameters.AddWithValue("hash", hash);
            updateCmd.Parameters.AddWithValue("tenant", tenantId.Value);
            await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await CliKernelAuditVerifier.SetLocalTenantAsync(connection, transaction, string.Empty, cancellationToken)
            .ConfigureAwait(false);

        return nextSequence;
    }
}
