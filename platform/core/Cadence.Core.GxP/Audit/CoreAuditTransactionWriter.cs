using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Persistence;

namespace Cadence.Core.GxP.Audit;

/// <summary>
/// Appends one entry to the <c>core.audit_log_entries</c> Merkle chain on a connection and transaction that another
/// write owns, so the entry commits or rolls back with that write.
/// </summary>
internal static class CoreAuditTransactionWriter
{
    private const string TipSql = """
        SELECT a."BlockHash", a."VersionIndex"
        FROM core.audit_log_entries a
        WHERE a.tenant_id = @tenantId
          AND a."EntityName" = @entityName
          AND NOT EXISTS (
              SELECT 1
              FROM core.audit_log_entries sub
              WHERE sub.tenant_id = @tenantId
                AND sub."EntityName" = @entityName
                AND sub."PredecessorHash" = a."BlockHash"
          )
        ORDER BY a."Timestamp" DESC, a."VersionIndex" DESC, a."Id" DESC
        LIMIT 1
        """;

    private const string InsertSql = """
        INSERT INTO core.audit_log_entries
            ("Id", "EntityName", "EntityId", "Action", "UserId", "Timestamp", "ReasonForChange",
             "ChangesJson", "VersionIndex", "PredecessorHash", "BlockHash", tenant_id)
        VALUES
            (@id, @entityName, @entityId, @action, @userId, @timestamp, @reason,
             @changesJson, @versionIndex, @predecessorHash, @blockHash, @tenantId)
        """;

    /// <summary>Serializes on the tenant's chain for the entity, then inserts the next entry and returns it.</summary>
    public static async Task<AuditLogEntry> AppendAsync(
        DbConnection connection,
        DbTransaction transaction,
        GxPAuditEntryInput input,
        CancellationToken cancellationToken)
    {
        string entityName = input.EntityName.Trim();
        string lockKey = $"{CoreAuditDbContext.CoreSchemaName}|{input.TenantId.Value:D}|{entityName}";
        await ExecuteAsync(
            connection,
            transaction,
            "SELECT pg_advisory_xact_lock(hashtextextended(@lockKey, 0))",
            new() { ["lockKey"] = lockKey },
            cancellationToken).ConfigureAwait(false);

        string predecessor = AuditLogEntry.GenesisPredecessorHash;
        long version = 1;
        await using (DbCommand tip = CreateCommand(
            connection,
            transaction,
            TipSql,
            new() { ["tenantId"] = input.TenantId.Value, ["entityName"] = entityName }))
        await using (DbDataReader reader = await tip.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                predecessor = reader.GetString(0);
                version = reader.GetInt64(1) + 1;
            }
        }

        string entityKey = input.EntityKey.Trim();
        string action = input.Action.Trim();
        string actorId = input.ActorId.Trim();
        string payloadJson = input.PayloadJson ?? string.Empty;
        DateTime timestamp = AuditLogEntry.NormalizeTimestamp(input.OccurredAtUtc.UtcDateTime);
        var entry = new AuditLogEntry
        {
            Id = Guid.CreateVersion7(),
            EntityName = entityName,
            EntityId = entityKey,
            Action = action,
            Timestamp = timestamp,
            UserId = actorId,
            ReasonForChange = input.ReasonForChange.Trim(),
            VersionIndex = version,
            ChangesJson = payloadJson,
            PredecessorHash = predecessor,
            BlockHash = AuditLogEntry.ComputeBlockHash(
                entityName, entityKey, action, timestamp, actorId, version, payloadJson, predecessor),
        };

        await ExecuteAsync(
            connection,
            transaction,
            InsertSql,
            new()
            {
                ["id"] = entry.Id,
                ["entityName"] = entry.EntityName,
                ["entityId"] = entry.EntityId,
                ["action"] = entry.Action,
                ["userId"] = entry.UserId,
                ["timestamp"] = entry.Timestamp,
                ["reason"] = entry.ReasonForChange,
                ["changesJson"] = entry.ChangesJson,
                ["versionIndex"] = entry.VersionIndex,
                ["predecessorHash"] = entry.PredecessorHash,
                ["blockHash"] = entry.BlockHash,
                ["tenantId"] = input.TenantId.Value,
            },
            cancellationToken).ConfigureAwait(false);
        return entry;
    }

    private static async Task ExecuteAsync(
        DbConnection connection,
        DbTransaction transaction,
        string sql,
        Dictionary<string, object> parameters,
        CancellationToken cancellationToken)
    {
        await using DbCommand command = CreateCommand(connection, transaction, sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static DbCommand CreateCommand(
        DbConnection connection,
        DbTransaction transaction,
        string sql,
        Dictionary<string, object> parameters)
    {
        DbCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach ((string name, object value) in parameters)
        {
            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        return command;
    }
}
