using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Signatures;
using Cadence.Kernel;
using Cadence.Kernel.Recovery;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Cadence.Core.GxP.Recovery;

/// <summary>
/// Dedicated Core <see cref="IRecoverySchemaParticipant"/> verifying 21 CFR Part 11 electronic signature receipts
/// (<c>core.electronic_signature_receipts</c>), single-use consumed step-up tokens
/// (<c>core.consumed_signature_tokens</c>), and in-memory linkage to verified target-schema audit records
/// (<c>CORE-NFR-710</c>) with zero cross-schema SQL joins.
/// </summary>
public sealed class CoreSignatureRecoveryParticipant(
    IServiceScopeFactory scopeFactory,
    IGxPSignatureKeyProvider? keyProvider = null) : IRecoverySchemaParticipant
{
    /// <summary>Canonical participant identifier for Core Part 11 signature receipt reconciliation.</summary>
    public const string ParticipantSchemaName = "core.signatures";

    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    private readonly IGxPSignatureKeyProvider _keyProvider = keyProvider ?? new ConfiguredGxPSignatureKeyProvider();

    /// <inheritdoc />
    public string SchemaName => ParticipantSchemaName;

    /// <inheritdoc />
    public bool RequiresBlindingAuthority => false;

    /// <inheritdoc />
    public Task<SchemaAuditWatermark> CaptureWatermarkAsync(
        DbConnection connection,
        DbTransaction transaction,
        RecoveryCallerContext caller,
        TenantId tenantId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new SchemaAuditWatermark(
            tenantId,
            SchemaName,
            EntryCount: 0,
            SchemaMerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
            LatestBlockHash: null));

    /// <inheritdoc />
    public async Task<SignatureReceiptWatermark?> CaptureSignatureWatermarkAsync(
        DbConnection connection,
        DbTransaction transaction,
        RecoveryCallerContext caller,
        TenantId tenantId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        await PostgresGxPRecoverySchemaParticipant<CoreAuditDbContext>.SetLocalSettingAsync(
            connection,
            transaction,
            PostgresGxPRecoverySchemaParticipant<CoreAuditDbContext>.TenantSetting,
            tenantId.Value.ToString("D"),
            cancellationToken).ConfigureAwait(false);

        try
        {
            if (!await PostgresGxPRecoverySchemaParticipant<CoreAuditDbContext>.TableExistsAsync(
                connection, transaction, "\"core\".\"electronic_signature_receipts\"", cancellationToken).ConfigureAwait(false))
            {
                return new SignatureReceiptWatermark(tenantId, 0, 0, Rfc6962MerkleTree.EmptyRootHash);
            }

            List<ReceiptRow> receipts = await ReadReceiptRowsAsync(connection, transaction, tenantId, cancellationToken)
                .ConfigureAwait(false);
            HashSet<string> consumedTokens = await ReadConsumedTokensAsync(
                connection,
                transaction,
                receipts.Where(r => !string.IsNullOrWhiteSpace(r.SignatureTokenId)).Select(r => r.SignatureTokenId!).Distinct(StringComparer.Ordinal).ToArray(),
                cancellationToken).ConfigureAwait(false);

            long matchedTokens = receipts.Count(r => !string.IsNullOrWhiteSpace(r.SignatureTokenId) && consumedTokens.Contains(r.SignatureTokenId!));
            string digest = ComputeReceiptsDigest(receipts);
            return new SignatureReceiptWatermark(tenantId, receipts.Count, matchedTokens, digest);
        }
        finally
        {
            await PostgresGxPRecoverySchemaParticipant<CoreAuditDbContext>.SetLocalSettingAsync(
                connection,
                transaction,
                PostgresGxPRecoverySchemaParticipant<CoreAuditDbContext>.TenantSetting,
                string.Empty,
                cancellationToken).ConfigureAwait(false);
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
        var blockingReasons = new List<string>();
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        CoreSignatureTokenDbContext? db = scope.ServiceProvider.GetService<CoreSignatureTokenDbContext>();
        if (db is null || !db.Database.IsRelational())
        {
            const string msg = "Core signature receipt DbContext is unavailable for candidate reconciliation.";
            blockingReasons.Add(msg);
            return new RecoverySchemaReconciliationResult(
                new SchemaReconciliationSummary(
                    tenantId, SchemaName, false, 0, Rfc6962MerkleTree.EmptyRootHash, 0, 0, 1, false, msg),
                blockingReasons);
        }

        (List<ReceiptRow>? receipts, HashSet<string> consumedTokens) = await db.Database.CreateExecutionStrategy().ExecuteAsync(
            async ct =>
            {
                await using IDbContextTransaction efTx = await db.Database
                    .BeginTransactionAsync(IsolationLevel.RepeatableRead, ct)
                    .ConfigureAwait(false);
                DbConnection conn = db.Database.GetDbConnection();
                DbTransaction tx = efTx.GetDbTransaction();

                await PostgresGxPRecoverySchemaParticipant<CoreAuditDbContext>.SetLocalSettingAsync(
                    conn,
                    tx,
                    PostgresGxPRecoverySchemaParticipant<CoreAuditDbContext>.TenantSetting,
                    tenantId.Value.ToString("D"),
                    ct).ConfigureAwait(false);

                if (!await PostgresGxPRecoverySchemaParticipant<CoreAuditDbContext>.TableExistsAsync(
                    conn, tx, "\"core\".\"electronic_signature_receipts\"", ct).ConfigureAwait(false))
                {
                    return ((List<ReceiptRow>?)null, new HashSet<string>(StringComparer.Ordinal));
                }

                List<ReceiptRow> loadedReceipts = await ReadReceiptRowsAsync(conn, tx, tenantId, ct).ConfigureAwait(false);
                string[] tokenIds = loadedReceipts
                    .Where(r => !string.IsNullOrWhiteSpace(r.SignatureTokenId))
                    .Select(r => r.SignatureTokenId!)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                HashSet<string> tokens = await ReadConsumedTokensAsync(conn, tx, tokenIds, ct).ConfigureAwait(false);
                return (loadedReceipts, tokens);
            },
            cancellationToken).ConfigureAwait(false);

        if (receipts is null)
        {
            const string missingTable = "Table 'core.electronic_signature_receipts' is missing on candidate database.";
            blockingReasons.Add(missingTable);
            return new RecoverySchemaReconciliationResult(
                new SchemaReconciliationSummary(
                    tenantId, SchemaName, false, 0, Rfc6962MerkleTree.EmptyRootHash, 0, 0, 1, false, missingTable),
                blockingReasons);
        }

        int discrepancies = 0;
        long matchedTokens = 0;

        // Build an in-memory lookup of verified audit targets across all restored schemas (zero cross-schema SQL joins).
        var verifiedTargets = new HashSet<(string EntityName, string EntityId)>();
        if (verifiedAuditReferences is not null)
        {
            foreach (VerifiedSchemaAuditReference auditRef in verifiedAuditReferences)
            {
                verifiedTargets.Add((auditRef.EntityName, auditRef.EntityId));
            }
        }

        foreach (ReceiptRow receipt in receipts)
        {
            if (!_keyProvider.TryGetVerificationKey(receipt.KeyId, out byte[] key))
            {
                discrepancies++;
                blockingReasons.Add($"Electronic signature receipt '{receipt.SignatureId:D}' references unknown HMAC key '{receipt.KeyId}'.");
            }
            else
            {
                string recomputed = GxPESignatureService.ComputeSignatureHmac(
                    key,
                    receipt.KeyId,
                    receipt.SignatureId,
                    new ClinicalTenantId(receipt.TenantId),
                    receipt.SignerId,
                    receipt.SignerDisplayName,
                    receipt.Intent,
                    receipt.TargetEntity,
                    receipt.TargetEntityKey,
                    receipt.TargetRevision,
                    receipt.RecordDigest,
                    receipt.ReasonForChange,
                    receipt.SignatureTokenId,
                    receipt.SignedAtUtc);

                byte[] expectedBytes = Encoding.UTF8.GetBytes(recomputed);
                byte[] actualBytes = Encoding.UTF8.GetBytes(receipt.SignatureHash);
                if (expectedBytes.Length != actualBytes.Length
                    || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
                {
                    discrepancies++;
                    blockingReasons.Add($"Electronic signature receipt '{receipt.SignatureId:D}' failed keyed HMAC-SHA256 integrity verification.");
                }
            }

            if (!string.IsNullOrWhiteSpace(receipt.SignatureTokenId))
            {
                if (consumedTokens.Contains(receipt.SignatureTokenId))
                {
                    matchedTokens++;
                }
                else
                {
                    discrepancies++;
                    blockingReasons.Add($"Electronic signature receipt '{receipt.SignatureId:D}' is missing its consumed single-use signature token.");
                }
            }

            if (!verifiedTargets.Contains((receipt.TargetEntity, receipt.TargetEntityKey)))
            {
                discrepancies++;
                blockingReasons.Add($"Electronic signature receipt '{receipt.SignatureId:D}' is orphaned with no matching verified audit record for '{receipt.TargetEntity}'.");
            }
        }

        string actualDigest = ComputeReceiptsDigest(receipts);
        if (expectedSignatureWatermark is not null)
        {
            if (receipts.Count < expectedSignatureWatermark.ReceiptCount)
            {
                discrepancies++;
                blockingReasons.Add(
                    $"Candidate signature receipt count ({receipts.Count}) is shorter than manifest watermark ({expectedSignatureWatermark.ReceiptCount}).");
            }
            else if (receipts.Count == expectedSignatureWatermark.ReceiptCount
                && !string.Equals(actualDigest, expectedSignatureWatermark.ReceiptsDigestSha256, StringComparison.Ordinal))
            {
                discrepancies++;
                blockingReasons.Add("Candidate signature receipts digest does not match backup manifest watermark.");
            }

            if (matchedTokens < expectedSignatureWatermark.ConsumedTokenCount)
            {
                discrepancies++;
                blockingReasons.Add(
                    $"Candidate consumed signature token count ({matchedTokens}) is shorter than manifest watermark ({expectedSignatureWatermark.ConsumedTokenCount}).");
            }
        }

        var summary = new SchemaReconciliationSummary(
            tenantId,
            SchemaName,
            AuditChainIntact: discrepancies == 0,
            AuditEntriesChecked: 0,
            SchemaMerkleRootSha256: actualDigest,
            SignatureReceiptsChecked: receipts.Count,
            ConsumedTokensMatched: matchedTokens,
            DiscrepancyCount: discrepancies,
            BlindedScopeWithheld: false,
            Problem: blockingReasons.FirstOrDefault());

        return new RecoverySchemaReconciliationResult(summary, blockingReasons);
    }

    internal static string ComputeReceiptsDigest(IReadOnlyList<ReceiptRow> receipts)
    {
        if (receipts.Count == 0)
        {
            return Rfc6962MerkleTree.EmptyRootHash;
        }

        var leaves = receipts
            .OrderBy(r => r.SignatureId)
            .Select(r => $"{r.SignatureId:D}|{r.SignatureHash}|{r.SignatureTokenId ?? string.Empty}")
            .ToList();
        return Rfc6962MerkleTree.ComputeRoot(leaves);
    }

    private static async Task<List<ReceiptRow>> ReadReceiptRowsAsync(
        DbConnection connection,
        DbTransaction transaction,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        var list = new List<ReceiptRow>();
        await using DbCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT "SignatureId", "tenant_id", "SignerId", "SignerDisplayName", "Intent",
                   "TargetEntity", "TargetEntityKey", "TargetRevision", "RecordDigest",
                   "ReasonForChange", "SignatureTokenId", "KeyId", "SignatureHash", "SignedAtUtc"
            FROM "core"."electronic_signature_receipts"
            WHERE "tenant_id" = @tenant
            ORDER BY "SignatureId"
            """;
        DbParameter param = cmd.CreateParameter();
        param.ParameterName = "tenant";
        param.Value = tenantId.Value;
        cmd.Parameters.Add(param);

        await using DbDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            string? tokenId = await reader.IsDBNullAsync(10, cancellationToken).ConfigureAwait(false)
                ? null
                : reader.GetString(10);
            DateTimeOffset signedAt = await reader.GetFieldValueAsync<DateTimeOffset>(13, cancellationToken).ConfigureAwait(false);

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
        DbConnection connection,
        DbTransaction transaction,
        string[] tokenIds,
        CancellationToken cancellationToken)
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        if (tokenIds.Length == 0)
        {
            return tokens;
        }

        if (!await PostgresGxPRecoverySchemaParticipant<CoreAuditDbContext>.TableExistsAsync(
            connection, transaction, "\"core\".\"consumed_signature_tokens\"", cancellationToken).ConfigureAwait(false))
        {
            return tokens;
        }

        await using DbCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT "TokenId"
            FROM "core"."consumed_signature_tokens"
            WHERE "TokenId" = ANY(@tokenIds)
            """;
        if (cmd is NpgsqlCommand npgsqlCmd)
        {
            npgsqlCmd.Parameters.AddWithValue("tokenIds", tokenIds);
        }
        else
        {
            DbParameter param = cmd.CreateParameter();
            param.ParameterName = "tokenIds";
            param.Value = tokenIds;
            cmd.Parameters.Add(param);
        }

        await using DbDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tokens.Add(reader.GetString(0));
        }

        return tokens;
    }

    internal sealed record ReceiptRow(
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
