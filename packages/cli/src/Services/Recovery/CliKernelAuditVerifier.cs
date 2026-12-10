using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;

using Npgsql;

namespace Cadence.Cli.Services.Recovery;

/// <summary>Result of verifying one tenant's Merkle audit chain in Native AOT CLI mode.</summary>
public sealed record CliAuditChainVerification(
    bool IsIntact,
    long EntriesChecked,
    string LastHash,
    long? BrokenAtSequence,
    string? Problem)
{
    public static CliAuditChainVerification Intact(long entries, string lastHash) =>
        new(true, entries, lastHash, null, null);

    public static CliAuditChainVerification Broken(long entries, string lastHash, long sequence, string problem) =>
        new(false, entries, lastHash, sequence, problem);
}

/// <summary>Projected row from <c>kernel.audit_entries</c> for hash verification and reconciliation.</summary>
internal sealed record CliAuditEntryRow(
    TenantId TenantId,
    long Sequence,
    DateTimeOffset RecordedAt,
    DateTimeOffset? OccurredValid,
    string ActorId,
    string? DelegatedClientId,
    string Action,
    string Outcome,
    string? AggregateType,
    string? AggregateId,
    long? AggregateVersion,
    string ReasonForChange,
    Guid ActivityId,
    string Changes,
    string PredecessorHash,
    string HashVersion,
    string Hash);

/// <summary>
/// Pure Npgsql, Native AOT-compatible audit chain verifier and canonical hash engine matching
/// <c>KernelAuditHash</c> and <c>KernelAuditChainVerifier</c> byte-for-byte.
/// </summary>
public static class CliKernelAuditVerifier
{
    public const string GenesisHash = "";
    public const string EnvelopeV1 = "cadence.kernel.audit/v1";
    public const string EnvelopeV2 = "cadence.kernel.audit/v2";
    public const string TenantSetting = "cadence.tenant_id";
    public const string WriterEpochSetting = "cadence.writer_epoch";

    private const int BatchSize = 1000;

    internal static string ComputeHash(CliAuditEntryRow entry) =>
        string.Equals(entry.HashVersion, EnvelopeV1, StringComparison.Ordinal)
            ? ComputeV1(entry)
            : ComputeV2(entry);

    internal static string ComputeV1(CliAuditEntryRow entry)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(EnvelopeV1);
            writer.WriteStringValue(entry.TenantId.Value.ToString("D"));
            writer.WriteNumberValue(entry.Sequence);
            writer.WriteStringValue(FormatTime(entry.RecordedAt));
            writer.WriteStringValue(entry.ActorId);
            writer.WriteStringValue(entry.Action);
            WriteNullable(writer, entry.AggregateType);
            WriteNullable(writer, entry.AggregateId);
            WriteNullableLong(writer, entry.AggregateVersion);
            writer.WriteStringValue(entry.ReasonForChange);
            writer.WriteStringValue(entry.ActivityId.ToString("D"));
            writer.WriteStringValue(entry.Changes);
            writer.WriteStringValue(entry.PredecessorHash);
            writer.WriteEndArray();
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.WrittenSpan));
    }

    internal static string ComputeV2(CliAuditEntryRow entry)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(EnvelopeV2);
            writer.WriteStringValue(entry.TenantId.Value.ToString("D"));
            writer.WriteNumberValue(entry.Sequence);
            writer.WriteStringValue(FormatTime(entry.RecordedAt));
            WriteNullableTime(writer, entry.OccurredValid);
            writer.WriteStringValue(entry.ActorId);
            WriteNullable(writer, entry.DelegatedClientId);
            writer.WriteStringValue(entry.Action);
            writer.WriteStringValue(entry.Outcome);
            WriteNullable(writer, entry.AggregateType);
            WriteNullable(writer, entry.AggregateId);
            WriteNullableLong(writer, entry.AggregateVersion);
            writer.WriteStringValue(entry.ReasonForChange);
            writer.WriteStringValue(entry.ActivityId.ToString("D"));
            writer.WriteStringValue(entry.Changes);
            writer.WriteStringValue(entry.PredecessorHash);
            writer.WriteEndArray();
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.WrittenSpan));
    }

    public static async Task<CliAuditChainVerification> VerifyTenantAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        TenantId tenantId,
        CancellationToken cancellationToken = default)
    {
        await SetLocalTenantAsync(connection, transaction, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);

        long headSequence = 0;
        string headHash = GenesisHash;
        const string headSql = "SELECT last_sequence, last_hash FROM kernel.audit_chain_heads WHERE tenant_id = @tenant";
        await using (var headCmd = new NpgsqlCommand(headSql, connection, transaction))
        {
            headCmd.Parameters.AddWithValue("tenant", tenantId.Value);
            await using var reader = await headCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                headSequence = reader.GetInt64(0);
                headHash = reader.GetString(1);
            }
        }

        var seals = new Dictionary<long, string>();
        const string sealsSql = "SELECT sequence, hash FROM kernel.audit_chain_seals WHERE tenant_id = @tenant";
        await using (var sealsCmd = new NpgsqlCommand(sealsSql, connection, transaction))
        {
            sealsCmd.Parameters.AddWithValue("tenant", tenantId.Value);
            await using var reader = await sealsCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                seals[reader.GetInt64(0)] = reader.GetString(1);
            }
        }

        long checkedCount = 0;
        var expectedPredecessor = GenesisHash;
        while (checkedCount < headSequence)
        {
            var batch = await ReadBatchAsync(connection, transaction, tenantId, checkedCount, headSequence, cancellationToken)
                .ConfigureAwait(false);
            if (batch.Count == 0)
            {
                break;
            }

            foreach (var entry in batch)
            {
                if (CheckEntry(entry, checkedCount, expectedPredecessor, seals) is { } problem)
                {
                    return CliAuditChainVerification.Broken(checkedCount, expectedPredecessor, checkedCount + 1, problem);
                }

                expectedPredecessor = entry.Hash;
                checkedCount++;
            }
        }

        if (checkedCount != headSequence)
        {
            return CliAuditChainVerification.Broken(
                checkedCount, expectedPredecessor, checkedCount + 1, $"Sequence {checkedCount + 1} is missing.");
        }

        if (!string.Equals(headHash, expectedPredecessor, StringComparison.Ordinal))
        {
            return CliAuditChainVerification.Broken(
                checkedCount, expectedPredecessor, headSequence, "The chain head does not match the last link.");
        }

        var lostSeal = seals.Keys.Where(s => s > headSequence).Order().FirstOrDefault();
        if (lostSeal != 0)
        {
            return CliAuditChainVerification.Broken(
                checkedCount, expectedPredecessor, lostSeal, $"The chain ends at {headSequence} but was sealed at {lostSeal}.");
        }

        return CliAuditChainVerification.Intact(checkedCount, expectedPredecessor);
    }

    internal static async Task SetLocalTenantAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string tenantValue,
        CancellationToken cancellationToken)
    {
        const string sql = $"SELECT pg_catalog.set_config('{TenantSetting}', @tenant, true)";
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddWithValue("tenant", tenantValue);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<List<CliAuditEntryRow>> ReadBatchAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        TenantId tenantId,
        long afterSequence,
        long maxSequence,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT sequence, recorded_at, occurred_valid, actor_id, delegated_client_id,
                   action, outcome, aggregate_type, aggregate_id, aggregate_version,
                   reason_for_change, activity_id, changes, predecessor_hash, hash_version, hash
            FROM kernel.audit_entries
            WHERE tenant_id = @tenant AND sequence > @after AND sequence <= @max
            ORDER BY sequence
            LIMIT @limit
            """;

        var rows = new List<CliAuditEntryRow>();
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddWithValue("tenant", tenantId.Value);
        cmd.Parameters.AddWithValue("after", afterSequence);
        cmd.Parameters.AddWithValue("max", maxSequence);
        cmd.Parameters.AddWithValue("limit", BatchSize);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var recordedAt = await reader.GetFieldValueAsync<DateTimeOffset>(1, cancellationToken).ConfigureAwait(false);
            DateTimeOffset? occurredValid = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<DateTimeOffset>(2, cancellationToken).ConfigureAwait(false);
            string? delegatedClientId = await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false)
                ? null
                : reader.GetString(4);
            string? aggregateType = await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false)
                ? null
                : reader.GetString(7);
            string? aggregateId = await reader.IsDBNullAsync(8, cancellationToken).ConfigureAwait(false)
                ? null
                : reader.GetString(8);
            long? aggregateVersion = await reader.IsDBNullAsync(9, cancellationToken).ConfigureAwait(false)
                ? null
                : reader.GetInt64(9);

            rows.Add(new CliAuditEntryRow(
                tenantId,
                reader.GetInt64(0),
                recordedAt,
                occurredValid,
                reader.GetString(3),
                delegatedClientId,
                reader.GetString(5),
                reader.GetString(6),
                aggregateType,
                aggregateId,
                aggregateVersion,
                reader.GetString(10),
                reader.GetGuid(11),
                reader.GetString(12),
                reader.GetString(13),
                reader.GetString(14),
                reader.GetString(15)));
        }

        return rows;
    }

    private static string? CheckEntry(
        CliAuditEntryRow entry,
        long checkedCount,
        string expectedPredecessor,
        Dictionary<long, string> seals)
    {
        if (entry.Sequence != checkedCount + 1)
        {
            return $"Sequence {checkedCount + 1} is missing.";
        }

        if (!string.Equals(entry.PredecessorHash, expectedPredecessor, StringComparison.Ordinal))
        {
            return "The predecessor hash does not match the previous link.";
        }

        if (!string.Equals(ComputeHash(entry), entry.Hash, StringComparison.Ordinal))
        {
            return "The stored hash does not match the entry's contents.";
        }

        return seals.TryGetValue(entry.Sequence, out var sealedHash) && !string.Equals(sealedHash, entry.Hash, StringComparison.Ordinal)
            ? "The link no longer matches the hash it was sealed with."
            : null;
    }

    internal static string FormatTime(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);

    private static void WriteNullable(Utf8JsonWriter writer, string? value)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }

    private static void WriteNullableLong(Utf8JsonWriter writer, long? value)
    {
        if (value is { } number)
        {
            writer.WriteNumberValue(number);
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    private static void WriteNullableTime(Utf8JsonWriter writer, DateTimeOffset? value)
    {
        if (value is { } timestamp)
        {
            writer.WriteStringValue(FormatTime(timestamp));
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}
