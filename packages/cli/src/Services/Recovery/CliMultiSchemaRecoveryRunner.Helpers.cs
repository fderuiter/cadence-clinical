using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Recovery;

using Npgsql;

namespace Cadence.Cli.Services.Recovery;

public static partial class CliMultiSchemaRecoveryRunner
{
    internal static bool MatchesSignedCheckpointPrefix(
        IReadOnlyList<string> orderedHashes,
        int expectedEntryCount,
        SchemaAuditWatermark expected)
    {
        if (expectedEntryCount == 0)
        {
            return string.Equals(EmptyMerkleRoot, expected.SchemaMerkleRootSha256, StringComparison.Ordinal)
                && string.Equals(null, expected.LatestBlockHash, StringComparison.Ordinal);
        }

        IReadOnlyList<string> prefix = expectedEntryCount == orderedHashes.Count
            ? orderedHashes
            : orderedHashes.Take(expectedEntryCount).ToList();
        var prefixMerkleRoot = ComputeMerkleRoot(prefix);
        var prefixLatestHash = prefix[expectedEntryCount - 1];

        return string.Equals(prefixMerkleRoot, expected.SchemaMerkleRootSha256, StringComparison.Ordinal)
            && string.Equals(prefixLatestHash, expected.LatestBlockHash, StringComparison.Ordinal);
    }

    private static (bool IsValid, List<string> OrderedHashes, string? FailureReason) VerifyAuditRows(List<AuditRow> rows)
    {
        var orderedHashes = new List<string>(rows.Count);
        foreach (var group in rows.GroupBy(static r => r.EntityName, StringComparer.Ordinal).OrderBy(static g => g.Key, StringComparer.Ordinal))
        {
            var entries = group.ToList();
            var geneses = entries.Where(static e => IsGenesis(e.PredecessorHash)).ToList();
            if (geneses.Count == 0)
            {
                return (false, orderedHashes, $"Missing genesis entry for {group.Key}.");
            }

            if (geneses.Count > 1)
            {
                return (false, orderedHashes, $"Duplicate genesis entries detected for {group.Key}.");
            }

            var byPred = new Dictionary<string, AuditRow>(entries.Count, StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (IsGenesis(entry.PredecessorHash))
                {
                    continue;
                }

                if (!byPred.TryAdd(entry.PredecessorHash, entry))
                {
                    return (false, orderedHashes, $"Chain fork detected for {group.Key}.");
                }
            }

            var visited = new HashSet<Guid>();
            AuditRow? current = geneses[0];
            while (current is not null)
            {
                if (!visited.Add(current.Id))
                {
                    return (false, orderedHashes, $"Cycle detected in audit chain for {group.Key}.");
                }

                var recomputed = ComputeAuditBlockHash(current);
                if (!string.Equals(current.BlockHash, recomputed, StringComparison.Ordinal))
                {
                    return (false, orderedHashes, $"Block hash mismatch for {current.EntityName} at entry {current.Id}.");
                }

                orderedHashes.Add(current.BlockHash);
                byPred.TryGetValue(current.BlockHash, out current);
            }

            if (visited.Count != entries.Count)
            {
                return (false, orderedHashes, $"Orphan audit entries detected for {group.Key}.");
            }
        }

        return (true, orderedHashes, null);
    }

    private static bool IsGenesis(string? predecessorHash) =>
        string.Equals(predecessorHash ?? string.Empty, string.Empty, StringComparison.Ordinal)
        || string.Equals(predecessorHash, "GENESIS", StringComparison.Ordinal);

    private static string ComputeAuditBlockHash(AuditRow row)
    {
        var utc = row.Timestamp.Kind switch
        {
            DateTimeKind.Local => row.Timestamp.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(row.Timestamp, DateTimeKind.Utc),
            _ => row.Timestamp,
        };
        var normalized = new DateTime(utc.Ticks - (utc.Ticks % 10), DateTimeKind.Utc);
        var raw = $"{row.EntityName}|{row.EntityId}|{row.Action}|{normalized:O}|{row.UserId}|{row.VersionIndex}|{row.ChangesJson ?? ""}|{row.PredecessorHash}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    private static string ComputeSignatureHmac(byte[] key, ReceiptRow r)
    {
        var utc = r.SignedAtUtc.ToUniversalTime();
        var normalized = new DateTimeOffset(utc.Ticks - (utc.Ticks % 10), TimeSpan.Zero);
        var sb = new StringBuilder(512);
        AppendLen(sb, SignatureCanonicalVersion);
        AppendLen(sb, r.KeyId);
        AppendLen(sb, r.SignatureId.ToString("D"));
        AppendLen(sb, r.TenantId.ToString("D"));
        AppendLen(sb, r.SignerId);
        AppendLen(sb, r.SignerDisplayName);
        AppendLen(sb, r.Intent);
        AppendLen(sb, r.TargetEntity);
        AppendLen(sb, r.TargetEntityKey);
        AppendLen(sb, r.TargetRevision.ToString(CultureInfo.InvariantCulture));
        AppendLen(sb, r.RecordDigest);
        AppendLen(sb, r.ReasonForChange);
        AppendLen(sb, r.SignatureTokenId ?? string.Empty);
        AppendLen(sb, normalized.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private static void AppendLen(StringBuilder sb, string value)
    {
        sb.Append(Encoding.UTF8.GetByteCount(value).ToString(CultureInfo.InvariantCulture));
        sb.Append(':').Append(value).Append('|');
    }

    private static string ComputeReceiptsDigest(List<ReceiptRow> receipts)
    {
        if (receipts.Count == 0)
        {
            return EmptyMerkleRoot;
        }

        var leaves = receipts
            .OrderBy(static r => r.SignatureId)
            .Select(static r => $"{r.SignatureId:D}|{r.SignatureHash}|{r.SignatureTokenId ?? string.Empty}")
            .ToList();
        return ComputeMerkleRoot(leaves);
    }

    private static string ComputeMerkleRoot(IReadOnlyList<string> leaves)
    {
        if (leaves.Count == 0)
        {
            return EmptyMerkleRoot;
        }

        var leafHashes = new byte[leaves.Count][];
        for (int i = 0; i < leaves.Count; i++)
        {
            var payload = Encoding.UTF8.GetBytes(leaves[i] ?? string.Empty);
            var buf = new byte[1 + payload.Length];
            buf[0] = MerkleLeafPrefix;
            Buffer.BlockCopy(payload, 0, buf, 1, payload.Length);
            leafHashes[i] = SHA256.HashData(buf);
        }

        return Convert.ToHexStringLower(SubtreeHash(leafHashes, 0, leafHashes.Length));
    }

    private static byte[] SubtreeHash(byte[][] leaves, int start, int count)
    {
        if (count == 1)
        {
            return leaves[start];
        }

        int split = 1;
        while ((split << 1) < count)
        {
            split <<= 1;
        }

        var left = SubtreeHash(leaves, start, split);
        var right = SubtreeHash(leaves, start + split, count - split);
        var buf = new byte[1 + left.Length + right.Length];
        buf[0] = MerkleNodePrefix;
        Buffer.BlockCopy(left, 0, buf, 1, left.Length);
        Buffer.BlockCopy(right, 0, buf, 1 + left.Length, right.Length);
        return SHA256.HashData(buf);
    }

    private const int MinimumSignatureSecretLength = 32;

    internal static Dictionary<string, byte[]> ResolveDefaultSignatureKeys(Func<string, string?>? getEnvironmentVariable = null)
    {
        Func<string, string?> readEnv = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var keys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var activeKid = readEnv("GXP_ESIGN_HMAC_KEY_ID")?.Trim();
        if (string.IsNullOrWhiteSpace(activeKid))
        {
            activeKid = "v1";
        }

        var rotated = readEnv("GXP_ESIGN_HMAC_KEYS"); // pragma: allowlist secret
        if (!string.IsNullOrWhiteSpace(rotated))
        {
            foreach (var entry in rotated.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var idx = entry.IndexOf('=', StringComparison.Ordinal);
                if (idx <= 0 || idx >= entry.Length - 1)
                {
                    throw new InvalidOperationException(
                        "GXP_ESIGN_HMAC_KEYS entries must use 'kid=secret' format separated by ';'.");
                }

                var kid = entry[..idx].Trim();
                var secret = entry[(idx + 1)..].Trim();
                if (string.IsNullOrWhiteSpace(kid) || secret.Length < MinimumSignatureSecretLength)
                {
                    throw new InvalidOperationException(
                        $"Rotated key '{kid}' in GXP_ESIGN_HMAC_KEYS must be at least {MinimumSignatureSecretLength} characters.");
                }

                keys[kid] = Encoding.UTF8.GetBytes(secret);
            }
        }

        var primary = readEnv("GXP_ESIGN_HMAC_KEY")?.Trim(); // pragma: allowlist secret
        if (!string.IsNullOrWhiteSpace(primary))
        {
            if (primary.Length < MinimumSignatureSecretLength)
            {
                throw new InvalidOperationException(
                    $"GXP_ESIGN_HMAC_KEY must be at least {MinimumSignatureSecretLength} characters.");
            }

            keys[activeKid] = Encoding.UTF8.GetBytes(primary);
            return keys;
        }

        if (keys.ContainsKey(activeKid))
        {
            return keys;
        }

        var envName = readEnv("CADENCE_ENV") ?? readEnv("ASPNETCORE_ENVIRONMENT");
        if (string.Equals(envName, "Development", StringComparison.OrdinalIgnoreCase)
            || string.Equals(envName, "Testing", StringComparison.OrdinalIgnoreCase))
        {
            keys[activeKid] = SHA256.HashData(Encoding.UTF8.GetBytes("cadence-core-gxp-esig-dev-only-key-do-not-use-in-production"));
            return keys;
        }

        throw new InvalidOperationException(
            $"Core GxP e-signature HMAC key is not explicitly configured outside Development/Testing. " +
            $"Configure GXP_ESIGN_HMAC_KEY with at least {MinimumSignatureSecretLength} characters.");
    }

    private static async Task<List<AuditRow>?> ReadAuditRowsOrNullAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string schema,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        var quotedSchema = $"\"{schema.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        if (!await TableExistsAsync(connection, transaction, $"{quotedSchema}.\"audit_log_entries\"", cancellationToken)
            .ConfigureAwait(false))
        {
            return null;
        }

        var rows = new List<AuditRow>();
        var sql = $"""
            SELECT "Id", "EntityName", "EntityId", "Action", "Timestamp", "UserId",
                   "VersionIndex", "ChangesJson", "PredecessorHash", "BlockHash"
            FROM {quotedSchema}."audit_log_entries"
            WHERE "tenant_id" = @tenant
            """;
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddWithValue("tenant", tenantId.Value);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var changes = await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(7);
            rows.Add(new AuditRow(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetDateTime(4),
                reader.GetString(5),
                reader.GetInt64(6),
                changes,
                reader.GetString(8),
                reader.GetString(9)));
        }

        return rows;
    }

    private static async Task<List<ReceiptRow>> ReadReceiptsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT "SignatureId", "tenant_id", "SignerId", "SignerDisplayName", "Intent",
                   "TargetEntity", "TargetEntityKey", "TargetRevision", "RecordDigest",
                   "ReasonForChange", "SignatureTokenId", "KeyId", "SignatureHash", "SignedAtUtc"
            FROM "core"."electronic_signature_receipts"
            WHERE "tenant_id" = @tenant
            ORDER BY "SignatureId"
            """;
        var list = new List<ReceiptRow>();
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddWithValue("tenant", tenantId.Value);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var tokenId = await reader.IsDBNullAsync(10, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(10);
            var signedAt = await reader.GetFieldValueAsync<DateTimeOffset>(13, cancellationToken).ConfigureAwait(false);
            list.Add(new ReceiptRow(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetInt32(7),
                reader.GetString(8),
                reader.GetString(9),
                tokenId,
                reader.GetString(11),
                reader.GetString(12),
                signedAt));
        }

        return list;
    }

    private static async Task<HashSet<string>> ReadConsumedTokensAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string[] tokenIds,
        CancellationToken cancellationToken)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (tokenIds.Length == 0
            || !await TableExistsAsync(connection, transaction, "\"core\".\"consumed_signature_tokens\"", cancellationToken)
                .ConfigureAwait(false))
        {
            return set;
        }

        const string sql = """SELECT "TokenId" FROM "core"."consumed_signature_tokens" WHERE "TokenId" = ANY(@tokenIds)""";
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddWithValue("tokenIds", tokenIds);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            set.Add(reader.GetString(0));
        }

        return set;
    }

    private static async Task<bool> TableExistsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string qualifiedTable,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT to_regclass(@regclass) IS NOT NULL", connection, transaction);
        cmd.Parameters.AddWithValue("regclass", qualifiedTable);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task SetLocalSettingAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string name,
        string value,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT pg_catalog.set_config(@name, @val, true)", connection, transaction);
        cmd.Parameters.AddWithValue("name", name);
        cmd.Parameters.AddWithValue("val", value);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed record AuditRow(
        Guid Id,
        string EntityName,
        string EntityId,
        string Action,
        DateTime Timestamp,
        string UserId,
        long VersionIndex,
        string? ChangesJson,
        string PredecessorHash,
        string BlockHash);

    private sealed record ReceiptRow(
        Guid SignatureId,
        Guid TenantId,
        string SignerId,
        string SignerDisplayName,
        string Intent,
        string TargetEntity,
        string TargetEntityKey,
        int TargetRevision,
        string RecordDigest,
        string ReasonForChange,
        string? SignatureTokenId,
        string KeyId,
        string SignatureHash,
        DateTimeOffset SignedAtUtc);
}
