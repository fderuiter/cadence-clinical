using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Kernel;
using Cadence.Kernel.Recovery;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Cadence.Core.GxP.Recovery;

/// <summary>
/// Self-registering <see cref="IRecoverySchemaParticipant"/> for a single <see cref="GxPModuleDbContext"/> schema
/// (<c>CORE-NFR-704</c>, <c>CORE-NFR-710</c>). Executes single-schema queries only (zero cross-schema SQL joins) and
/// preserves <c>allocate</c>'s <c>RESTRICTIVE</c> blinding isolation barrier (<c>PLAT-UNIQUE-002</c>).
/// </summary>
public sealed class PostgresGxPRecoverySchemaParticipant<TContext>(
    IServiceScopeFactory scopeFactory,
    GxPProductAuditSchema<TContext> schema) : IRecoverySchemaParticipant
    where TContext : GxPModuleDbContext
{
    internal const string AllocateSchemaName = "allocate";
    internal const string BlindingScopeSetting = "cadence.blinding_scope";
    internal const string TenantSetting = "cadence.tenant_id";
    internal const string RedactedBlindingFailure =
        "Audit chain integrity verification failed in schema 'allocate' (details redacted for blinding isolation).";
    internal const string RedactedBlindingAuthorityRequired =
        "Blinded scope authority is required to reconcile non-empty blinded recovery watermarks (details redacted).";

    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));

    /// <inheritdoc />
    public string SchemaName { get; } = (schema ?? throw new ArgumentNullException(nameof(schema))).SchemaName;

    /// <inheritdoc />
    public bool RequiresBlindingAuthority => string.Equals(SchemaName, AllocateSchemaName, StringComparison.Ordinal);

    /// <inheritdoc />
    public async Task<SchemaAuditWatermark> CaptureWatermarkAsync(
        DbConnection connection,
        DbTransaction transaction,
        RecoveryCallerContext caller,
        TenantId tenantId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(caller);

        if (RequiresBlindingAuthority && !caller.CanAccessBlindedScope)
        {
            return new SchemaAuditWatermark(
                tenantId,
                SchemaName,
                EntryCount: 0,
                SchemaMerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
                LatestBlockHash: null,
                RequiresBlindingAuthority: true,
                BlindedScopeWithheld: true);
        }

        await SetLocalSettingAsync(connection, transaction, TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        if (RequiresBlindingAuthority)
        {
            await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, AllocateSchemaName, cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            List<AuditLogEntry> rows = await ReadAuditRowsAsync(connection, transaction, SchemaName, tenantId, cancellationToken)
                .ConfigureAwait(false);
            if (rows.Count == 0)
            {
                return new SchemaAuditWatermark(
                    tenantId,
                    SchemaName,
                    EntryCount: 0,
                    SchemaMerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
                    LatestBlockHash: null,
                    RequiresBlindingAuthority: RequiresBlindingAuthority,
                    BlindedScopeWithheld: false);
            }

            GxPAuditChainVerificationOutcome outcome = GxPAuditChainVerifier.VerifyRows(rows);
            string merkleRoot = Rfc6962MerkleTree.ComputeRoot(outcome.OrderedBlockHashes);
            string? latestHash = outcome.OrderedBlockHashes.Count > 0
                ? outcome.OrderedBlockHashes[^1]
                : null;

            return new SchemaAuditWatermark(
                tenantId,
                SchemaName,
                EntryCount: rows.Count,
                SchemaMerkleRootSha256: merkleRoot,
                LatestBlockHash: latestHash,
                RequiresBlindingAuthority: RequiresBlindingAuthority,
                BlindedScopeWithheld: false);
        }
        finally
        {
            if (RequiresBlindingAuthority)
            {
                await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, string.Empty, cancellationToken)
                    .ConfigureAwait(false);
            }

            await SetLocalSettingAsync(connection, transaction, TenantSetting, string.Empty, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<RecoverySchemaReconciliationResult> ReconcileSchemaAsync(
        RecoveryCallerContext caller,
        TenantId tenantId,
        SchemaAuditWatermark? expectedWatermark,
        SignatureReceiptWatermark? expectedSignatureWatermark,
        IReadOnlyList<VerifiedSchemaAuditReference> verifiedAuditReferences,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);

        if (RequiresBlindingAuthority && !caller.CanAccessBlindedScope)
        {
            if (expectedWatermark is { BlindedScopeWithheld: false, EntryCount: > 0 })
            {
                var blockedSummary = new SchemaReconciliationSummary(
                    tenantId,
                    SchemaName,
                    AuditChainIntact: false,
                    AuditEntriesChecked: 0,
                    SchemaMerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
                    SignatureReceiptsChecked: 0,
                    ConsumedTokensMatched: 0,
                    DiscrepancyCount: 1,
                    BlindedScopeWithheld: true,
                    Problem: RedactedBlindingAuthorityRequired);
                return new RecoverySchemaReconciliationResult(blockedSummary, [RedactedBlindingAuthorityRequired]);
            }

            var withheldSummary = new SchemaReconciliationSummary(
                tenantId,
                SchemaName,
                AuditChainIntact: true,
                AuditEntriesChecked: 0,
                SchemaMerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
                SignatureReceiptsChecked: 0,
                ConsumedTokensMatched: 0,
                DiscrepancyCount: 0,
                BlindedScopeWithheld: true,
                Problem: null);
            return new RecoverySchemaReconciliationResult(withheldSummary, []);
        }

        var blockingReasons = new List<string>();
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        TContext? db = scope.ServiceProvider.GetService<TContext>();
        if (db is null)
        {
            string missingReason = RequiresBlindingAuthority
                ? RedactedBlindingFailure
                : $"Recovery participant DbContext '{typeof(TContext).Name}' for schema '{SchemaName}' is not registered.";
            blockingReasons.Add(missingReason);
            return new RecoverySchemaReconciliationResult(
                new SchemaReconciliationSummary(
                    tenantId,
                    SchemaName,
                    AuditChainIntact: false,
                    AuditEntriesChecked: 0,
                    SchemaMerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
                    SignatureReceiptsChecked: 0,
                    ConsumedTokensMatched: 0,
                    DiscrepancyCount: 1,
                    BlindedScopeWithheld: false,
                    Problem: missingReason),
                blockingReasons);
        }

        List<AuditLogEntry>? rows = await ReadFromDbContextAsync(db, tenantId, cancellationToken).ConfigureAwait(false);
        if (rows is null)
        {
            string schemaMissingReason = RequiresBlindingAuthority
                ? RedactedBlindingFailure
                : $"Audit ledger table '{SchemaName}.audit_log_entries' is missing or uninitialized on candidate database.";
            blockingReasons.Add(schemaMissingReason);
            return new RecoverySchemaReconciliationResult(
                new SchemaReconciliationSummary(
                    tenantId,
                    SchemaName,
                    AuditChainIntact: false,
                    AuditEntriesChecked: 0,
                    SchemaMerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
                    SignatureReceiptsChecked: 0,
                    ConsumedTokensMatched: 0,
                    DiscrepancyCount: 1,
                    BlindedScopeWithheld: false,
                    Problem: schemaMissingReason),
                blockingReasons);
        }

        GxPAuditChainVerificationOutcome outcome = GxPAuditChainVerifier.VerifyRows(rows);
        string merkleRoot = Rfc6962MerkleTree.ComputeRoot(outcome.OrderedBlockHashes);
        int discrepancies = 0;
        string? problem = null;

        if (!outcome.IsEmpty && !outcome.Result.IsValid)
        {
            discrepancies++;
            problem = RequiresBlindingAuthority
                ? RedactedBlindingFailure
                : outcome.Result.FailureReason ?? $"Audit chain verification failed in schema '{SchemaName}'.";
            blockingReasons.Add(problem);
        }

        if (expectedWatermark is not null && !expectedWatermark.BlindedScopeWithheld)
        {
            if (rows.Count < expectedWatermark.EntryCount)
            {
                discrepancies++;
                string msg = RequiresBlindingAuthority
                    ? RedactedBlindingFailure
                    : $"Schema '{SchemaName}' candidate audit chain ({rows.Count}) is shorter than manifest watermark ({expectedWatermark.EntryCount}).";
                problem ??= msg;
                blockingReasons.Add(msg);
            }
            else if (expectedWatermark.EntryCount < 0
                || expectedWatermark.EntryCount > outcome.OrderedBlockHashes.Count
                || !MatchesSignedCheckpointPrefix(outcome.OrderedBlockHashes, (int)expectedWatermark.EntryCount, expectedWatermark))
            {
                discrepancies++;
                string unredactedMsg = rows.Count == expectedWatermark.EntryCount
                    ? $"Schema '{SchemaName}' candidate audit Merkle root or latest block hash does not match backup manifest watermark."
                    : $"Schema '{SchemaName}' candidate audit prefix (first {expectedWatermark.EntryCount} of {rows.Count} entries) does not match backup manifest watermark.";
                string msg = RequiresBlindingAuthority ? RedactedBlindingFailure : unredactedMsg;
                problem ??= msg;
                blockingReasons.Add(msg);
            }
        }

        IReadOnlyList<VerifiedSchemaAuditReference>? auditRefs = null;
        if (!RequiresBlindingAuthority && discrepancies == 0 && rows.Count > 0)
        {
            auditRefs = rows
                .Select(r => new VerifiedSchemaAuditReference(
                    SchemaName,
                    r.EntityName,
                    r.EntityId,
                    r.VersionIndex,
                    r.Action,
                    r.BlockHash))
                .ToList();
        }

        var summary = new SchemaReconciliationSummary(
            tenantId,
            SchemaName,
            AuditChainIntact: discrepancies == 0,
            AuditEntriesChecked: rows.Count,
            SchemaMerkleRootSha256: merkleRoot,
            SignatureReceiptsChecked: 0,
            ConsumedTokensMatched: 0,
            DiscrepancyCount: discrepancies,
            BlindedScopeWithheld: false,
            Problem: problem);

        return new RecoverySchemaReconciliationResult(summary, blockingReasons, auditRefs);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ProductWriteReceiptReconciliationEntry>> ReconcileWriteReceiptsAsync(
        RecoveryCallerContext caller,
        TenantId tenantId,
        IReadOnlyList<ProductWriteReceipt> expectedReceipts,
        IReadOnlyList<VerifiedSchemaAuditReference> verifiedAuditReferences,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(expectedReceipts);
        ArgumentNullException.ThrowIfNull(verifiedAuditReferences);
        cancellationToken.ThrowIfCancellationRequested();

        var schemaReceipts = expectedReceipts
            .Where(r => r.TenantId == tenantId && string.Equals(r.SchemaName, SchemaName, StringComparison.Ordinal))
            .ToList();
        if (schemaReceipts.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<ProductWriteReceiptReconciliationEntry>>([]);
        }

        if (RequiresBlindingAuthority && !caller.CanAccessBlindedScope)
        {
            return Task.FromResult<IReadOnlyList<ProductWriteReceiptReconciliationEntry>>(
            [
                new ProductWriteReceiptReconciliationEntry(
                    tenantId, SchemaName, "[REDACTED]", "[REDACTED]", 0, false, RedactedBlindingAuthorityRequired),
            ]);
        }

        var verifiedLookup = verifiedAuditReferences
            .Where(a => string.Equals(a.SchemaName, SchemaName, StringComparison.Ordinal))
            .Select(static a => (a.EntityName, a.EntityId, a.VersionIndex, a.Action, a.BlockHash))
            .ToHashSet();

        var outcomes = new List<ProductWriteReceiptReconciliationEntry>(schemaReceipts.Count);
        foreach (var receipt in schemaReceipts)
        {
            bool matched = verifiedLookup.Contains((receipt.EntityName, receipt.EntityId, receipt.VersionIndex, receipt.Action, receipt.BlockHash));
            string entityName = RequiresBlindingAuthority ? "[REDACTED]" : receipt.EntityName;
            string entityId = RequiresBlindingAuthority ? "[REDACTED]" : receipt.EntityId;
            string? discrepancy = null;
            if (!matched)
            {
                discrepancy = RequiresBlindingAuthority
                    ? RedactedBlindingFailure
                    : $"Acknowledged write receipt for '{receipt.SchemaName}.{receipt.EntityName}:{receipt.EntityId}@v{receipt.VersionIndex}' has no matching verified audit transition.";
            }
            outcomes.Add(new ProductWriteReceiptReconciliationEntry(
                tenantId, SchemaName, entityName, entityId, receipt.VersionIndex, matched, discrepancy));
        }

        return Task.FromResult<IReadOnlyList<ProductWriteReceiptReconciliationEntry>>(outcomes);
    }

    internal static bool MatchesSignedCheckpointPrefix(
        IReadOnlyList<string> orderedBlockHashes,
        int expectedEntryCount,
        SchemaAuditWatermark expectedWatermark)
    {
        if (expectedEntryCount == 0)
        {
            return string.Equals(Rfc6962MerkleTree.EmptyRootHash, expectedWatermark.SchemaMerkleRootSha256, StringComparison.Ordinal)
                && string.Equals(null, expectedWatermark.LatestBlockHash, StringComparison.Ordinal);
        }

        IReadOnlyList<string> prefix = expectedEntryCount == orderedBlockHashes.Count
            ? orderedBlockHashes
            : orderedBlockHashes.Take(expectedEntryCount).ToList();
        string prefixMerkleRoot = Rfc6962MerkleTree.ComputeRoot(prefix);
        string prefixLatestHash = prefix[expectedEntryCount - 1];

        return string.Equals(prefixMerkleRoot, expectedWatermark.SchemaMerkleRootSha256, StringComparison.Ordinal)
            && string.Equals(prefixLatestHash, expectedWatermark.LatestBlockHash, StringComparison.Ordinal);
    }

    private async Task<List<AuditLogEntry>?> ReadFromDbContextAsync(
        TContext db,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            var clinicalTenant = new ClinicalTenantId(tenantId.Value);
            return await db.AuditLogEntries.AsNoTracking()
                .Where(e => EF.Property<ClinicalTenantId>(e, "TenantId") == clinicalTenant)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return await db.Database.CreateExecutionStrategy().ExecuteAsync(
            async ct =>
            {
                await using IDbContextTransaction efTx = await db.Database
                    .BeginTransactionAsync(IsolationLevel.RepeatableRead, ct)
                    .ConfigureAwait(false);
                DbConnection conn = db.Database.GetDbConnection();
                DbTransaction tx = efTx.GetDbTransaction();

                await SetLocalSettingAsync(conn, tx, TenantSetting, tenantId.Value.ToString("D"), ct)
                    .ConfigureAwait(false);
                if (RequiresBlindingAuthority)
                {
                    await SetLocalSettingAsync(conn, tx, BlindingScopeSetting, AllocateSchemaName, ct)
                        .ConfigureAwait(false);
                }

                try
                {
                    return await ReadAuditRowsOrNullOnMissingAsync(conn, tx, SchemaName, tenantId, ct)
                        .ConfigureAwait(false);
                }
                finally
                {
                    if (RequiresBlindingAuthority)
                    {
                        await SetLocalSettingAsync(conn, tx, BlindingScopeSetting, string.Empty, ct)
                            .ConfigureAwait(false);
                    }
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<List<AuditLogEntry>> ReadAuditRowsAsync(
        DbConnection connection,
        DbTransaction transaction,
        string schemaName,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        List<AuditLogEntry>? rows = await ReadAuditRowsOrNullOnMissingAsync(
            connection, transaction, schemaName, tenantId, cancellationToken).ConfigureAwait(false);
        return rows ?? [];
    }

    internal static async Task<List<AuditLogEntry>?> ReadAuditRowsOrNullOnMissingAsync(
        DbConnection connection,
        DbTransaction transaction,
        string schemaName,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        string quotedSchema = QuoteIdentifier(schemaName);
        if (!await TableExistsAsync(connection, transaction, $"{quotedSchema}.\"audit_log_entries\"", cancellationToken)
            .ConfigureAwait(false))
        {
            return null;
        }

        var rows = new List<AuditLogEntry>();
        await using DbCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = $"""
            SELECT "Id", "EntityName", "EntityId", "Action", "Timestamp", "UserId",
                   "ReasonForChange", "VersionIndex", "ChangesJson", "PredecessorHash", "BlockHash"
            FROM {quotedSchema}."audit_log_entries"
            WHERE "tenant_id" = @tenant
            """;
        DbParameter param = cmd.CreateParameter();
        param.ParameterName = "tenant";
        param.Value = tenantId.Value;
        cmd.Parameters.Add(param);

        await using DbDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            DateTime timestamp = await reader.GetFieldValueAsync<DateTime>(4, cancellationToken).ConfigureAwait(false);
            string reason = await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false)
                ? string.Empty
                : reader.GetString(6);
            string? changesJson = await reader.IsDBNullAsync(8, cancellationToken).ConfigureAwait(false)
                ? null
                : reader.GetString(8);

            rows.Add(new AuditLogEntry
            {
                Id = reader.GetGuid(0),
                EntityName = reader.GetString(1),
                EntityId = reader.GetString(2),
                Action = reader.GetString(3),
                Timestamp = AuditLogEntry.NormalizeTimestamp(timestamp),
                UserId = reader.GetString(5),
                ReasonForChange = reason,
                VersionIndex = reader.GetInt64(7),
                ChangesJson = changesJson,
                PredecessorHash = reader.GetString(9),
                BlockHash = reader.GetString(10),
            });
        }

        return rows;
    }

    internal static async Task<bool> TableExistsAsync(
        DbConnection connection,
        DbTransaction transaction,
        string qualifiedTable,
        CancellationToken cancellationToken)
    {
        await using DbCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT to_regclass(@regclass) IS NOT NULL";
        DbParameter p = cmd.CreateParameter();
        p.ParameterName = "regclass";
        p.Value = qualifiedTable;
        cmd.Parameters.Add(p);
        object? scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return scalar is true;
    }

    internal static async Task SetLocalSettingAsync(
        DbConnection connection,
        DbTransaction transaction,
        string settingName,
        string value,
        CancellationToken cancellationToken)
    {
        await using DbCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT pg_catalog.set_config(@name, @val, true)";
        DbParameter nameParam = cmd.CreateParameter();
        nameParam.ParameterName = "name";
        nameParam.Value = settingName;
        cmd.Parameters.Add(nameParam);
        DbParameter valParam = cmd.CreateParameter();
        valParam.ParameterName = "val";
        valParam.Value = value;
        cmd.Parameters.Add(valParam);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static string QuoteIdentifier(string identifier)
    {
        string trimmed = identifier.Trim();
        return $"\"{trimmed.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }
}
