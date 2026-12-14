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

/// <summary>
/// Native AOT-compatible multi-schema backup watermark capture and candidate reconciliation runner backed by pure
/// Npgsql (<c>CORE-NFR-704</c>, <c>CORE-NFR-710</c>). Executes independent single-schema queries in deterministic
/// ordinal order (zero cross-schema SQL joins) and enforces <c>allocate</c> blinding isolation.
/// </summary>
public static partial class CliMultiSchemaRecoveryRunner
{
    private const byte MerkleLeafPrefix = 0x00;
    private const byte MerkleNodePrefix = 0x01;
    private const string AllocateSchemaName = "allocate";
    private const string BlindingScopeSetting = "cadence.blinding_scope";
    private const string CoreSignaturesName = "core.signatures";
    private const string SignatureCanonicalVersion = "gxp-esig-v2";
    private const string RedactedBlindingFailure =
        "Audit chain integrity verification failed in schema 'allocate' (details redacted for blinding isolation).";
    private const string RedactedBlindingAuthorityRequired =
        "Blinded scope authority is required to reconcile non-empty blinded recovery watermarks (details redacted).";

    public static readonly string EmptyMerkleRoot = Convert.ToHexStringLower(SHA256.HashData(Array.Empty<byte>()));

    /// <summary>Canonical ordinal list of all governed Core and GxP product schemas.</summary>
    public static readonly IReadOnlyList<string> DefaultGovernedSchemas =
    [
        "allocate",
        "assure",
        "atlas",
        "beacon",
        "blueprint",
        "core",
        "folio",
        "lens",
        "vigil",
    ];

    public static async Task<(List<SchemaAuditWatermark> SchemaWatermarks, SignatureReceiptWatermark? SignatureWatermark)> CaptureTenantAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RecoveryCallerContext caller,
        TenantId tenantId,
        IReadOnlyList<string> schemas,
        CancellationToken cancellationToken)
    {
        var orderedSchemas = schemas
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static s => s, StringComparer.Ordinal)
            .ToList();

        var schemaWatermarks = new List<SchemaAuditWatermark>(orderedSchemas.Count);
        foreach (var schema in orderedSchemas)
        {
            var isBlinded = string.Equals(schema, AllocateSchemaName, StringComparison.Ordinal);
            if (isBlinded && !caller.CanAccessBlindedScope)
            {
                schemaWatermarks.Add(new SchemaAuditWatermark(
                    tenantId, schema, 0, EmptyMerkleRoot, null, RequiresBlindingAuthority: true, BlindedScopeWithheld: true));
                continue;
            }

            await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
                .ConfigureAwait(false);
            if (isBlinded)
            {
                await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, AllocateSchemaName, cancellationToken)
                    .ConfigureAwait(false);
            }

            try
            {
                var rows = await ReadAuditRowsOrNullAsync(connection, transaction, schema, tenantId, cancellationToken)
                    .ConfigureAwait(false);
                if (rows is null || rows.Count == 0)
                {
                    schemaWatermarks.Add(new SchemaAuditWatermark(
                        tenantId, schema, 0, EmptyMerkleRoot, null, RequiresBlindingAuthority: isBlinded, BlindedScopeWithheld: false));
                }
                else
                {
                    var (_, orderedHashes, _) = VerifyAuditRows(rows);
                    var root = ComputeMerkleRoot(orderedHashes);
                    var latestHash = orderedHashes.Count > 0 ? orderedHashes[^1] : null;
                    schemaWatermarks.Add(new SchemaAuditWatermark(
                        tenantId, schema, rows.Count, root, latestHash, RequiresBlindingAuthority: isBlinded, BlindedScopeWithheld: false));
                }
            }
            finally
            {
                if (isBlinded)
                {
                    await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, string.Empty, cancellationToken)
                        .ConfigureAwait(false);
                }

                await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, string.Empty, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        SignatureReceiptWatermark? sigWatermark = await CaptureSignatureWatermarkAsync(
            connection, transaction, tenantId, cancellationToken).ConfigureAwait(false);

        return (schemaWatermarks, sigWatermark);
    }

    public static async Task<(List<SchemaReconciliationSummary> Summaries, long AdditionalAuditEntries)> ReconcileTenantAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RecoveryCallerContext caller,
        TenantId tenantId,
        IReadOnlyList<string> configuredSchemas,
        IReadOnlyDictionary<(TenantId TenantId, string SchemaName), SchemaAuditWatermark> expectedSchemaWatermarks,
        SignatureReceiptWatermark? expectedSignatureWatermark,
        List<VerifiedSchemaAuditReference> verifiedAuditRefs,
        List<string> blockingReasons,
        IReadOnlyDictionary<string, byte[]>? signatureVerificationKeys,
        CancellationToken cancellationToken)
    {
        var allSchemas = configuredSchemas
            .Concat(expectedSchemaWatermarks.Keys.Where(k => k.TenantId == tenantId).Select(k => k.SchemaName))
            .Where(static s => !string.IsNullOrWhiteSpace(s) && !string.Equals(s, CoreSignaturesName, StringComparison.Ordinal))
            .Select(static s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static s => s, StringComparer.Ordinal)
            .ToList();

        var summaries = new List<SchemaReconciliationSummary>();
        long totalEntries = 0;

        foreach (var schema in allSchemas)
        {
            expectedSchemaWatermarks.TryGetValue((tenantId, schema), out var expected);
            var isBlinded = string.Equals(schema, AllocateSchemaName, StringComparison.Ordinal);

            if (isBlinded && !caller.CanAccessBlindedScope)
            {
                if (expected is { BlindedScopeWithheld: false, EntryCount: > 0 })
                {
                    blockingReasons.Add(RedactedBlindingAuthorityRequired);
                    summaries.Add(new SchemaReconciliationSummary(
                        tenantId, schema, false, 0, EmptyMerkleRoot, 0, 0, 1, true, RedactedBlindingAuthorityRequired));
                }
                else
                {
                    summaries.Add(new SchemaReconciliationSummary(
                        tenantId, schema, true, 0, EmptyMerkleRoot, 0, 0, 0, true, null));
                }

                continue;
            }

            await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
                .ConfigureAwait(false);
            if (isBlinded)
            {
                await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, AllocateSchemaName, cancellationToken)
                    .ConfigureAwait(false);
            }

            try
            {
                var rows = await ReadAuditRowsOrNullAsync(connection, transaction, schema, tenantId, cancellationToken)
                    .ConfigureAwait(false);
                if (rows is null)
                {
                    var msg = isBlinded
                        ? RedactedBlindingFailure
                        : $"Audit ledger table '{schema}.audit_log_entries' is missing or uninitialized on candidate database.";
                    blockingReasons.Add(msg);
                    summaries.Add(new SchemaReconciliationSummary(
                        tenantId, schema, false, 0, EmptyMerkleRoot, 0, 0, 1, false, msg));
                    continue;
                }

                var (isValid, orderedHashes, failureReason) = VerifyAuditRows(rows);
                var merkleRoot = ComputeMerkleRoot(orderedHashes);
                var discrepancies = 0;
                string? problem = null;

                if (rows.Count > 0 && !isValid)
                {
                    discrepancies++;
                    problem = isBlinded ? RedactedBlindingFailure : failureReason ?? $"Audit chain verification failed in schema '{schema}'.";
                    blockingReasons.Add(problem);
                }

                if (expected is not null && !expected.BlindedScopeWithheld)
                {
                    if (rows.Count < expected.EntryCount)
                    {
                        discrepancies++;
                        var msg = isBlinded
                            ? RedactedBlindingFailure
                            : $"Schema '{schema}' candidate audit chain ({rows.Count}) is shorter than manifest watermark ({expected.EntryCount}).";
                        problem ??= msg;
                        blockingReasons.Add(msg);
                    }
                    else if (expected.EntryCount < 0
                        || expected.EntryCount > orderedHashes.Count
                        || !MatchesSignedCheckpointPrefix(orderedHashes, (int)expected.EntryCount, expected))
                    {
                        discrepancies++;
                        var unredactedMsg = rows.Count == expected.EntryCount
                            ? $"Schema '{schema}' candidate audit Merkle root or latest block hash does not match backup manifest watermark."
                            : $"Schema '{schema}' candidate audit prefix (first {expected.EntryCount} of {rows.Count} entries) does not match backup manifest watermark.";
                        var msg = isBlinded ? RedactedBlindingFailure : unredactedMsg;
                        problem ??= msg;
                        blockingReasons.Add(msg);
                    }
                }

                if (!isBlinded && discrepancies == 0 && rows.Count > 0)
                {
                    foreach (var row in rows)
                    {
                        verifiedAuditRefs.Add(new VerifiedSchemaAuditReference(
                            schema, row.EntityName, row.EntityId, row.VersionIndex, row.Action, row.BlockHash));
                    }
                }

                totalEntries += rows.Count;
                summaries.Add(new SchemaReconciliationSummary(
                    tenantId, schema, discrepancies == 0, rows.Count, merkleRoot, 0, 0, discrepancies, false, problem));
            }
            finally
            {
                if (isBlinded)
                {
                    await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, string.Empty, cancellationToken)
                        .ConfigureAwait(false);
                }

                await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, string.Empty, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (expectedSignatureWatermark is not null || allSchemas.Contains("core", StringComparer.Ordinal))
        {
            var sigSummary = await ReconcileCoreSignaturesAsync(
                connection,
                transaction,
                tenantId,
                expectedSignatureWatermark,
                verifiedAuditRefs,
                blockingReasons,
                signatureVerificationKeys,
                cancellationToken).ConfigureAwait(false);
            if (sigSummary is not null)
            {
                summaries.Add(sigSummary);
            }
        }

        return (summaries, totalEntries);
    }

    /// <summary>
    /// Correlates acknowledged product-schema write receipts against verified single-schema <c>audit_log_entries</c>
    /// in application memory with zero cross-schema SQL joins while preserving <c>allocate</c> blinding redaction (<c>CORE-NFR-704</c>).
    /// </summary>
    public static IReadOnlyList<ProductWriteReceiptReconciliationEntry> ReconcileProductWriteReceipts(
        RecoveryCallerContext caller,
        TenantId tenantId,
        IReadOnlyList<ProductWriteReceipt> expectedReceipts,
        IReadOnlyList<VerifiedSchemaAuditReference> verifiedAuditRefs)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(expectedReceipts);
        ArgumentNullException.ThrowIfNull(verifiedAuditRefs);

        var verifiedLookup = verifiedAuditRefs
            .Select(static a => (a.SchemaName, a.EntityName, a.EntityId, a.VersionIndex, a.Action, a.BlockHash))
            .ToHashSet();

        var outcomes = new List<ProductWriteReceiptReconciliationEntry>();
        foreach (var receipt in expectedReceipts.Where(r => r.TenantId == tenantId))
        {
            bool isBlinded = string.Equals(receipt.SchemaName, AllocateSchemaName, StringComparison.Ordinal);
            if (isBlinded && !caller.CanAccessBlindedScope)
            {
                outcomes.Add(new ProductWriteReceiptReconciliationEntry(
                    tenantId, receipt.SchemaName, "[REDACTED]", "[REDACTED]", 0, false, RedactedBlindingAuthorityRequired));
                continue;
            }

            bool matched = verifiedLookup.Contains((
                receipt.SchemaName, receipt.EntityName, receipt.EntityId, receipt.VersionIndex, receipt.Action, receipt.BlockHash));
            string entityName = isBlinded ? "[REDACTED]" : receipt.EntityName;
            string entityId = isBlinded ? "[REDACTED]" : receipt.EntityId;
            string? discrepancy = null;
            if (!matched)
            {
                discrepancy = isBlinded
                    ? RedactedBlindingFailure
                    : $"Acknowledged write receipt for '{receipt.SchemaName}.{receipt.EntityName}:{receipt.EntityId}@v{receipt.VersionIndex}' has no matching verified audit transition.";
            }
            outcomes.Add(new ProductWriteReceiptReconciliationEntry(
                tenantId, receipt.SchemaName, entityName, entityId, receipt.VersionIndex, matched, discrepancy));
        }

        return outcomes;
    }

    /// <summary>
    /// Correlates acknowledged product-schema write receipts against verified single-schema <c>audit_log_entries</c>,
    /// querying <c>allocate.audit_log_entries</c> directly when <paramref name="caller"/> holds blinding authority
    /// (since <see cref="ReconcileTenantAsync"/> omits blinded refs from cross-schema <paramref name="verifiedAuditRefs"/>)
    /// while keeping returned <c>allocate</c> identifiers redacted as <c>[REDACTED]</c> (<c>CORE-NFR-704</c>).
    /// </summary>
    public static async Task<IReadOnlyList<ProductWriteReceiptReconciliationEntry>> ReconcileProductWriteReceiptsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RecoveryCallerContext caller,
        TenantId tenantId,
        IReadOnlyList<ProductWriteReceipt> expectedReceipts,
        IReadOnlyList<VerifiedSchemaAuditReference> verifiedAuditRefs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(expectedReceipts);
        ArgumentNullException.ThrowIfNull(verifiedAuditRefs);

        bool hasBlindedReceipts = expectedReceipts.Any(r =>
            r.TenantId == tenantId && string.Equals(r.SchemaName, AllocateSchemaName, StringComparison.Ordinal));
        if (!hasBlindedReceipts || !caller.CanAccessBlindedScope)
        {
            return ReconcileProductWriteReceipts(caller, tenantId, expectedReceipts, verifiedAuditRefs);
        }

        var combinedRefs = new List<VerifiedSchemaAuditReference>(verifiedAuditRefs);
        await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, AllocateSchemaName, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            List<AuditRow>? allocateRows = await ReadAuditRowsOrNullAsync(connection, transaction, AllocateSchemaName, tenantId, cancellationToken)
                .ConfigureAwait(false);
            if (allocateRows is not null && allocateRows.Count > 0)
            {
                var (isValid, _, _) = VerifyAuditRows(allocateRows);
                if (isValid)
                {
                    foreach (AuditRow row in allocateRows)
                    {
                        combinedRefs.Add(new VerifiedSchemaAuditReference(
                            AllocateSchemaName, row.EntityName, row.EntityId, row.VersionIndex, row.Action, row.BlockHash));
                    }
                }
            }
        }
        finally
        {
            await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, string.Empty, cancellationToken)
                .ConfigureAwait(false);
            await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, string.Empty, cancellationToken)
                .ConfigureAwait(false);
        }

        return ReconcileProductWriteReceipts(caller, tenantId, expectedReceipts, combinedRefs);
    }

    private static async Task<SignatureReceiptWatermark?> CaptureSignatureWatermarkAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        try
        {
            if (!await TableExistsAsync(connection, transaction, "\"core\".\"electronic_signature_receipts\"", cancellationToken)
                .ConfigureAwait(false))
            {
                return null;
            }

            var receipts = await ReadReceiptsAsync(connection, transaction, tenantId, cancellationToken).ConfigureAwait(false);
            var tokenIds = receipts
                .Where(static r => !string.IsNullOrWhiteSpace(r.SignatureTokenId))
                .Select(static r => r.SignatureTokenId!)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var consumed = await ReadConsumedTokensAsync(connection, transaction, tokenIds, cancellationToken).ConfigureAwait(false);
            var matched = receipts.Count(r => !string.IsNullOrWhiteSpace(r.SignatureTokenId) && consumed.Contains(r.SignatureTokenId!));
            return new SignatureReceiptWatermark(tenantId, receipts.Count, matched, ComputeReceiptsDigest(receipts));
        }
        finally
        {
            await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, string.Empty, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static async Task<SchemaReconciliationSummary?> ReconcileCoreSignaturesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        TenantId tenantId,
        SignatureReceiptWatermark? expected,
        IReadOnlyList<VerifiedSchemaAuditReference> verifiedAuditRefs,
        List<string> blockingReasons,
        IReadOnlyDictionary<string, byte[]>? signatureVerificationKeys,
        CancellationToken cancellationToken)
    {
        await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        try
        {
            if (!await TableExistsAsync(connection, transaction, "\"core\".\"electronic_signature_receipts\"", cancellationToken)
                .ConfigureAwait(false))
            {
                if (expected is { ReceiptCount: > 0 })
                {
                    const string msg = "Table 'core.electronic_signature_receipts' is missing on candidate database.";
                    blockingReasons.Add(msg);
                    return new SchemaReconciliationSummary(tenantId, CoreSignaturesName, false, 0, EmptyMerkleRoot, 0, 0, 1, false, msg);
                }

                return null;
            }

            var receipts = await ReadReceiptsAsync(connection, transaction, tenantId, cancellationToken).ConfigureAwait(false);
            var tokenIds = receipts
                .Where(static r => !string.IsNullOrWhiteSpace(r.SignatureTokenId))
                .Select(static r => r.SignatureTokenId!)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var consumed = await ReadConsumedTokensAsync(connection, transaction, tokenIds, cancellationToken).ConfigureAwait(false);
            var verifiedTargets = new HashSet<(string EntityName, string EntityId)>(
                verifiedAuditRefs.Select(static r => (r.EntityName, r.EntityId)));

            var keys = signatureVerificationKeys ?? ResolveDefaultSignatureKeys();
            var discrepancies = 0;
            long matchedTokens = 0;

            foreach (var r in receipts)
            {
                if (!keys.TryGetValue(r.KeyId, out var key))
                {
                    discrepancies++;
                    blockingReasons.Add($"Electronic signature receipt '{r.SignatureId:D}' references unknown HMAC key '{r.KeyId}'.");
                }
                else
                {
                    var recomputed = ComputeSignatureHmac(key, r);
                    var left = Encoding.UTF8.GetBytes(recomputed);
                    var right = Encoding.UTF8.GetBytes(r.SignatureHash);
                    if (left.Length != right.Length || !CryptographicOperations.FixedTimeEquals(left, right))
                    {
                        discrepancies++;
                        blockingReasons.Add($"Electronic signature receipt '{r.SignatureId:D}' failed keyed HMAC-SHA256 integrity verification.");
                    }
                }

                if (!string.IsNullOrWhiteSpace(r.SignatureTokenId))
                {
                    if (consumed.Contains(r.SignatureTokenId))
                    {
                        matchedTokens++;
                    }
                    else
                    {
                        discrepancies++;
                        blockingReasons.Add($"Electronic signature receipt '{r.SignatureId:D}' is missing its consumed single-use signature token.");
                    }
                }

                if (!verifiedTargets.Contains((r.TargetEntity, r.TargetEntityKey)))
                {
                    discrepancies++;
                    blockingReasons.Add($"Electronic signature receipt '{r.SignatureId:D}' is orphaned with no matching verified audit record for '{r.TargetEntity}'.");
                }
            }

            var actualDigest = ComputeReceiptsDigest(receipts);
            if (expected is not null)
            {
                if (receipts.Count < expected.ReceiptCount)
                {
                    discrepancies++;
                    blockingReasons.Add($"Candidate signature receipt count ({receipts.Count}) is shorter than manifest watermark ({expected.ReceiptCount}).");
                }
                else if (receipts.Count == expected.ReceiptCount
                    && !string.Equals(actualDigest, expected.ReceiptsDigestSha256, StringComparison.Ordinal))
                {
                    discrepancies++;
                    blockingReasons.Add("Candidate signature receipts digest does not match backup manifest watermark.");
                }

                if (matchedTokens < expected.ConsumedTokenCount)
                {
                    discrepancies++;
                    blockingReasons.Add($"Candidate consumed signature token count ({matchedTokens}) is shorter than manifest watermark ({expected.ConsumedTokenCount}).");
                }
            }

            return new SchemaReconciliationSummary(
                tenantId,
                CoreSignaturesName,
                AuditChainIntact: discrepancies == 0,
                AuditEntriesChecked: 0,
                SchemaMerkleRootSha256: actualDigest,
                SignatureReceiptsChecked: receipts.Count,
                ConsumedTokensMatched: matchedTokens,
                DiscrepancyCount: discrepancies,
                BlindedScopeWithheld: false,
                Problem: discrepancies > 0 ? blockingReasons[^1] : null);
        }
        finally
        {
            await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, string.Empty, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
