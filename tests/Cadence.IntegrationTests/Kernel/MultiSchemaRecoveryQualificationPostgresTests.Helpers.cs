using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Signatures;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Recovery;
using Cadence.TestSupport.Database;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Cadence.IntegrationTests.Kernel;

internal static class MultiSchemaRecoveryTestHelpers
{
    public static readonly string[] AllProductSchemas =
    [
        "allocate",
        "assure",
        "atlas",
        "beacon",
        "blueprint",
        "folio",
        "lens",
        "vigil",
    ];

    public static async Task ProvisionGovernedSchemasAsync(string adminConnectionString, string? appRole, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync(ct);

        // Create core schema + tables
        await ExecAsync(
            conn,
            """
            CREATE SCHEMA IF NOT EXISTS "core";
            CREATE TABLE IF NOT EXISTS "core"."audit_log_entries" (
                "Id" uuid PRIMARY KEY,
                "tenant_id" uuid NOT NULL,
                "EntityName" text NOT NULL,
                "EntityId" text NOT NULL,
                "Action" text NOT NULL,
                "Timestamp" timestamp with time zone NOT NULL,
                "UserId" text NOT NULL,
                "ReasonForChange" text NOT NULL DEFAULT '',
                "VersionIndex" bigint NOT NULL,
                "ChangesJson" text NULL,
                "PredecessorHash" text NOT NULL DEFAULT '',
                "BlockHash" text NOT NULL DEFAULT ''
            );
            CREATE TABLE IF NOT EXISTS "core"."consumed_signature_tokens" (
                "TokenId" text PRIMARY KEY,
                "UserId" text NOT NULL,
                "TenantId" uuid NOT NULL,
                "ConsumedAtUtc" timestamp with time zone NOT NULL,
                "ExpiresAtUtc" timestamp with time zone NOT NULL
            );
            CREATE TABLE IF NOT EXISTS "core"."electronic_signature_receipts" (
                "SignatureId" uuid PRIMARY KEY,
                "tenant_id" uuid NOT NULL,
                "SignerId" text NOT NULL,
                "SignerDisplayName" text NOT NULL,
                "Intent" text NOT NULL,
                "TargetEntity" text NOT NULL,
                "TargetEntityKey" text NOT NULL,
                "TargetRevision" integer NOT NULL,
                "RecordDigest" text NOT NULL,
                "ReasonForChange" text NOT NULL,
                "SignatureTokenId" text NULL,
                "KeyId" text NOT NULL,
                "SignatureHash" text NOT NULL,
                "SignedAtUtc" timestamp with time zone NOT NULL
            );
            """,
            ct);

        if (!string.IsNullOrWhiteSpace(appRole))
        {
            await ExecAsync(
                conn,
                $"""
                GRANT USAGE ON SCHEMA "core" TO "{appRole}";
                GRANT SELECT, INSERT ON ALL TABLES IN SCHEMA "core" TO "{appRole}";
                """,
                ct);
        }

        // Create all 8 product schemas + audit_log_entries tables
        foreach (string schema in AllProductSchemas)
        {
            await ExecAsync(
                conn,
                $"""
                CREATE SCHEMA IF NOT EXISTS "{schema}";
                CREATE TABLE IF NOT EXISTS "{schema}"."audit_log_entries" (
                    "Id" uuid PRIMARY KEY,
                    "tenant_id" uuid NOT NULL,
                    "EntityName" text NOT NULL,
                    "EntityId" text NOT NULL,
                    "Action" text NOT NULL,
                    "Timestamp" timestamp with time zone NOT NULL,
                    "UserId" text NOT NULL,
                    "ReasonForChange" text NOT NULL DEFAULT '',
                    "VersionIndex" bigint NOT NULL,
                    "ChangesJson" text NULL,
                    "PredecessorHash" text NOT NULL DEFAULT '',
                    "BlockHash" text NOT NULL DEFAULT ''
                );
                """,
                ct);

            if (!string.IsNullOrWhiteSpace(appRole))
            {
                await ExecAsync(
                    conn,
                    $"""
                    GRANT USAGE ON SCHEMA "{schema}" TO "{appRole}";
                    GRANT SELECT, INSERT ON "{schema}"."audit_log_entries" TO "{appRole}";
                    """,
                    ct);
            }
        }

        // Install multi-schema KF001 fencing triggers (idempotent).
        await MultiSchemaRecoveryFencingSql.EnsureInstalledAsync(adminConnectionString, cancellationToken: ct);
    }

    public static async Task<AuditLogEntry> InsertAuditEntryAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        string schema,
        Guid tenantId,
        string entityName,
        string entityId,
        string action,
        DateTime timestampUtc,
        string userId,
        string reasonForChange,
        long versionIndex,
        string? changesJson,
        string predecessorHash,
        CancellationToken ct)
    {
        DateTime normalizedTs = AuditLogEntry.NormalizeTimestamp(timestampUtc);
        string blockHash = AuditLogEntry.ComputeBlockHash(
            entityName,
            entityId,
            action,
            normalizedTs,
            userId,
            versionIndex,
            changesJson,
            predecessorHash);

        var entry = new AuditLogEntry
        {
            Id = Guid.CreateVersion7(),
            EntityName = entityName,
            EntityId = entityId,
            Action = action,
            Timestamp = normalizedTs,
            UserId = userId,
            ReasonForChange = reasonForChange,
            VersionIndex = versionIndex,
            ChangesJson = changesJson,
            PredecessorHash = predecessorHash,
            BlockHash = blockHash,
        };

        var sql = $"""
            INSERT INTO "{schema}"."audit_log_entries"
                ("Id", "tenant_id", "EntityName", "EntityId", "Action", "Timestamp", "UserId",
                 "ReasonForChange", "VersionIndex", "ChangesJson", "PredecessorHash", "BlockHash")
            VALUES
                (@id, @tenant, @entityName, @entityId, @action, @ts, @userId,
                 @reason, @ver, @changes, @pred, @block)
            """;
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        cmd.Parameters.AddWithValue("id", entry.Id);
        cmd.Parameters.AddWithValue("tenant", tenantId);
        cmd.Parameters.AddWithValue("entityName", entry.EntityName);
        cmd.Parameters.AddWithValue("entityId", entry.EntityId);
        cmd.Parameters.AddWithValue("action", entry.Action);
        cmd.Parameters.AddWithValue("ts", entry.Timestamp);
        cmd.Parameters.AddWithValue("userId", entry.UserId);
        cmd.Parameters.AddWithValue("reason", entry.ReasonForChange);
        cmd.Parameters.AddWithValue("ver", entry.VersionIndex);
        cmd.Parameters.AddWithValue("changes", (object?)entry.ChangesJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("pred", entry.PredecessorHash);
        cmd.Parameters.AddWithValue("block", entry.BlockHash);
        await cmd.ExecuteNonQueryAsync(ct);

        return entry;
    }

    public static async Task<(Guid SignatureId, string TokenId, string SignatureHash)> InsertSignatureReceiptAndTokenAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        Guid tenantId,
        string signerId,
        string signerDisplayName,
        string intent,
        string targetEntity,
        string targetEntityKey,
        int targetRevision,
        string recordDigest,
        string reasonForChange,
        DateTimeOffset signedAtUtc,
        string keyId,
        byte[] hmacKey,
        CancellationToken ct)
    {
        var signatureId = Guid.CreateVersion7();
        var tokenId = $"sig-tok-{Guid.NewGuid():N}";
        var normalizedSignedAt = new DateTimeOffset(
            signedAtUtc.ToUniversalTime().Ticks - (signedAtUtc.ToUniversalTime().Ticks % 10),
            TimeSpan.Zero);

        var signatureHash = ComputeSignatureHmacV2(
            hmacKey,
            keyId,
            signatureId,
            tenantId,
            signerId,
            signerDisplayName,
            intent,
            targetEntity,
            targetEntityKey,
            targetRevision,
            recordDigest,
            reasonForChange,
            tokenId,
            normalizedSignedAt);

        await using (var tokCmd = new NpgsqlCommand(
            """
            INSERT INTO "core"."consumed_signature_tokens"
                ("TokenId", "UserId", "TenantId", "ConsumedAtUtc", "ExpiresAtUtc")
            VALUES (@tok, @user, @tenant, @consumed, @expires)
            """,
            conn,
            tx))
        {
            tokCmd.Parameters.AddWithValue("tok", tokenId);
            tokCmd.Parameters.AddWithValue("user", signerId);
            tokCmd.Parameters.AddWithValue("tenant", tenantId);
            tokCmd.Parameters.AddWithValue("consumed", normalizedSignedAt);
            tokCmd.Parameters.AddWithValue("expires", normalizedSignedAt.AddMinutes(15));
            await tokCmd.ExecuteNonQueryAsync(ct);
        }

        await using (var recCmd = new NpgsqlCommand(
            """
            INSERT INTO "core"."electronic_signature_receipts"
                ("SignatureId", "tenant_id", "SignerId", "SignerDisplayName", "Intent",
                 "TargetEntity", "TargetEntityKey", "TargetRevision", "RecordDigest",
                 "ReasonForChange", "SignatureTokenId", "KeyId", "SignatureHash", "SignedAtUtc")
            VALUES
                (@sigId, @tenant, @signerId, @signerName, @intent,
                 @entity, @entityKey, @rev, @digest,
                 @reason, @tok, @keyId, @sigHash, @signedAt)
            """,
            conn,
            tx))
        {
            recCmd.Parameters.AddWithValue("sigId", signatureId);
            recCmd.Parameters.AddWithValue("tenant", tenantId);
            recCmd.Parameters.AddWithValue("signerId", signerId);
            recCmd.Parameters.AddWithValue("signerName", signerDisplayName);
            recCmd.Parameters.AddWithValue("intent", intent);
            recCmd.Parameters.AddWithValue("entity", targetEntity);
            recCmd.Parameters.AddWithValue("entityKey", targetEntityKey);
            recCmd.Parameters.AddWithValue("rev", targetRevision);
            recCmd.Parameters.AddWithValue("digest", recordDigest);
            recCmd.Parameters.AddWithValue("reason", reasonForChange);
            recCmd.Parameters.AddWithValue("tok", tokenId);
            recCmd.Parameters.AddWithValue("keyId", keyId);
            recCmd.Parameters.AddWithValue("sigHash", signatureHash);
            recCmd.Parameters.AddWithValue("signedAt", normalizedSignedAt);
            await recCmd.ExecuteNonQueryAsync(ct);
        }

        return (signatureId, tokenId, signatureHash);
    }

    public static async Task CopyMultiSchemaSnapshotAsync(
        string sourceAdminConn,
        string targetAdminConn,
        string snapshotId,
        TenantId tenant,
        IReadOnlyList<string> auditSchemas,
        CancellationToken ct)
    {
        await using var src = new NpgsqlConnection(sourceAdminConn);
        await src.OpenAsync(ct);
        await using var srcTx = await src.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await ExecAsync(src, $"SET TRANSACTION SNAPSHOT '{snapshotId.Replace("'", "''", StringComparison.Ordinal)}'", ct, srcTx);

        await using var dst = new NpgsqlConnection(targetAdminConn);
        await dst.OpenAsync(ct);
        await using var dstTx = await dst.BeginTransactionAsync(ct);

        // Set matching writer epoch inside candidate restore transaction so KF001 triggers allow restore inserts.
        await using (var epochRead = new NpgsqlCommand("SELECT COALESCE(MAX(epoch_number), 0) FROM kernel.recovery_epochs", dst, dstTx))
        {
            long epoch = Convert.ToInt64(await epochRead.ExecuteScalarAsync(ct));
            await SetLocalAsync(dst, dstTx, RecoveryEpochSql.WriterEpochSetting, epoch.ToString(), ct);
        }

        // Copy kernel recovery tables
        await CopyTableWhereTenantAsync(src, srcTx, dst, dstTx, "kernel", "tenants", "id", tenant.Value, ct);
        await CopyTableWhereTenantAsync(src, srcTx, dst, dstTx, "kernel", "organizations", "tenant_id", tenant.Value, ct);
        await CopyTableWhereTenantAsync(src, srcTx, dst, dstTx, "kernel", "provenance_activities", "tenant_id", tenant.Value, ct);
        await CopyTableWhereTenantAsync(src, srcTx, dst, dstTx, "kernel", "audit_entries", "tenant_id", tenant.Value, ct);
        await CopyTableWhereTenantAsync(src, srcTx, dst, dstTx, "kernel", "audit_chain_heads", "tenant_id", tenant.Value, ct);
        await CopyTableWhereTenantAsync(src, srcTx, dst, dstTx, "kernel", "audit_chain_seals", "tenant_id", tenant.Value, ct);
        await CopyTableWhereTenantAsync(src, srcTx, dst, dstTx, "kernel", "idempotency_records", "tenant_id", tenant.Value, ct);
        await CopyTableWhereTenantAsync(src, srcTx, dst, dstTx, "kernel", "product_write_receipts", "tenant_id", tenant.Value, ct);

        // Copy governed audit_log_entries tables
        foreach (string schema in auditSchemas)
        {
            await CopyTableWhereTenantAsync(src, srcTx, dst, dstTx, schema, "audit_log_entries", "tenant_id", tenant.Value, ct);
        }

        // Copy core signature tables
        await CopyTableWhereTenantAsync(src, srcTx, dst, dstTx, "core", "consumed_signature_tokens", "TenantId", tenant.Value, ct);
        await CopyTableWhereTenantAsync(src, srcTx, dst, dstTx, "core", "electronic_signature_receipts", "tenant_id", tenant.Value, ct);

        await dstTx.CommitAsync(ct);
        await srcTx.RollbackAsync(ct);
    }

    private static async Task CopyTableWhereTenantAsync(
        NpgsqlConnection src,
        NpgsqlTransaction srcTx,
        NpgsqlConnection dst,
        NpgsqlTransaction dstTx,
        string schema,
        string table,
        string tenantCol,
        Guid tenantId,
        CancellationToken ct)
    {
        var cols = new List<string>();
        await using (var colCmd = new NpgsqlCommand(
            """
            SELECT column_name
            FROM information_schema.columns
            WHERE table_schema = @s AND table_name = @t
            ORDER BY ordinal_position
            """,
            src,
            srcTx))
        {
            colCmd.Parameters.AddWithValue("s", schema);
            colCmd.Parameters.AddWithValue("t", table);
            await using var r = await colCmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                cols.Add(r.GetString(0));
            }
        }

        if (cols.Count == 0)
        {
            return;
        }

        string quotedCols = string.Join(", ", cols.ConvertAll(static c => $"\"{c}\""));
        string paramList = string.Join(", ", Enumerable.Range(0, cols.Count).Select(static i => $"@p{i}"));

        var rows = new List<(string[] DataTypes, object[] Values)>();
        await using (var sel = new NpgsqlCommand($"SELECT {quotedCols} FROM \"{schema}\".\"{table}\" WHERE \"{tenantCol}\" = @tid", src, srcTx))
        {
            sel.Parameters.AddWithValue("tid", tenantId);
            await using var r = await sel.ExecuteReaderAsync(ct);
            string[] dataTypes = Enumerable.Range(0, r.FieldCount).Select(r.GetDataTypeName).ToArray();
            while (await r.ReadAsync(ct))
            {
                var values = new object[cols.Count];
                r.GetValues(values);
                rows.Add((dataTypes, values));
            }
        }

        foreach (var (dataTypes, row) in rows)
        {
            await using var ins = new NpgsqlCommand(
                $"INSERT INTO \"{schema}\".\"{table}\" ({quotedCols}) VALUES ({paramList}) ON CONFLICT DO NOTHING",
                dst,
                dstTx);
            for (int i = 0; i < cols.Count; i++)
            {
                object value = row[i] ?? DBNull.Value;
                if (string.Equals(dataTypes[i], "jsonb", StringComparison.OrdinalIgnoreCase))
                {
                    ins.Parameters.Add(new NpgsqlParameter($"p{i}", NpgsqlTypes.NpgsqlDbType.Jsonb) { Value = value });
                }
                else if (string.Equals(dataTypes[i], "json", StringComparison.OrdinalIgnoreCase))
                {
                    ins.Parameters.Add(new NpgsqlParameter($"p{i}", NpgsqlTypes.NpgsqlDbType.Json) { Value = value });
                }
                else
                {
                    ins.Parameters.AddWithValue($"p{i}", value);
                }
            }

            await ins.ExecuteNonQueryAsync(ct);
        }
    }

    public static async Task SetLocalAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string setting,
        string value,
        CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT pg_catalog.set_config(@k, @v, true)", conn, tx);
        cmd.Parameters.AddWithValue("k", setting);
        cmd.Parameters.AddWithValue("v", value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task ExecAsync(NpgsqlConnection conn, string sql, CancellationToken ct, NpgsqlTransaction? tx = null)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static RecoveryCallerContext AuthorizedCaller(
        TenantId tenant,
        bool canAccessBlindedScope = false,
        params string[] capabilities) =>
        new(
            Actor.Person(KernelPostgresFixture.ActorId),
            new HashSet<string>(capabilities, StringComparer.Ordinal),
            new HashSet<TenantId> { tenant },
            CanAccessBlindedScope: canAccessBlindedScope);

    public static string ComputeExportDigest(string payload) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));

    private static string ComputeSignatureHmacV2(
        byte[] key,
        string keyId,
        Guid signatureId,
        Guid tenantId,
        string signerId,
        string signerDisplayName,
        string intent,
        string targetEntity,
        string targetEntityKey,
        int targetRevision,
        string recordDigest,
        string reasonForChange,
        string? signatureTokenId,
        DateTimeOffset signedAtUtc)
    {
        var sb = new StringBuilder(512);
        static void Append(StringBuilder builder, string value)
        {
            builder.Append(Encoding.UTF8.GetByteCount(value).ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.Append(':').Append(value).Append('|');
        }

        Append(sb, "gxp-esig-v2");
        Append(sb, keyId);
        Append(sb, signatureId.ToString("D"));
        Append(sb, tenantId.ToString("D"));
        Append(sb, signerId);
        Append(sb, signerDisplayName);
        Append(sb, intent);
        Append(sb, targetEntity);
        Append(sb, targetEntityKey);
        Append(sb, targetRevision.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Append(sb, recordDigest);
        Append(sb, reasonForChange);
        Append(sb, signatureTokenId ?? string.Empty);
        Append(sb, signedAtUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(sb.ToString())));
    }

    public class TestProductAuditDbContext(
        DbContextOptions options,
        string schemaName)
        : GxPModuleDbContext(options, schemaName);

    public sealed class TestFolioAuditDbContext(DbContextOptions options)
        : TestProductAuditDbContext(options, "folio");

    public sealed class TestAllocateAuditDbContext(DbContextOptions options)
        : TestProductAuditDbContext(options, "allocate");

    public sealed class StaticTenantAccessor(Guid tenantId) : ICurrentTenantAccessor
    {
        public Guid? GetCurrentTenantId() => tenantId;
        public ValueTask<Guid?> GetCurrentTenantIdAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<Guid?>(tenantId);
        public bool IsSystemSuppressed => false;
        public bool HasHttpRequestWithoutTenant => false;
        public bool IsCurrentTenantReadOnly => false;
        public bool IsHttpWriteExemptFromExpiry => false;
        public bool IsHttpProductFamilyExempt => false;
        public IReadOnlyList<string>? CurrentTenantProductFamilies => null;
        public Cadence.Security.Authentication.TenantScopingCaps? CurrentTenantScoping => null;
    }
}
