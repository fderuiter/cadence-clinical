using System;
using System.Collections.Generic;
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
/// Native AOT-compatible shared recovery logic used by both <c>Cadence.Cli</c> and
/// <c>Cadence.Kernel.Persistence</c> so backup capture and candidate reconciliation share one
/// authoritative implementation without duplicating SQL readers or completeness/certificate rules.
/// </summary>
public static class RecoverySharedLogic
{
    public static readonly string[] RequiredAuditCategories =
    [
        "audit_entries",
        "audit_chain_heads",
        "audit_chain_seals",
        "idempotency_records",
    ];

    public static bool IsValidSha256Hex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length != 64)
        {
            return false;
        }

        foreach (var ch in hex)
        {
            var isHex = (ch >= '0' && ch <= '9')
                || (ch >= 'a' && ch <= 'f')
                || (ch >= 'A' && ch <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }

    public static async Task<(string SnapshotId, string PostgresVersion, string WalLsn)> ReadSnapshotMetadataAsync(
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT pg_export_snapshot(), version(), pg_current_wal_lsn()::text";
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("PostgreSQL failed to export a consistent snapshot.");
        }

        return (reader.GetString(0), reader.GetString(1), reader.GetString(2));
    }

    public static async Task<long> ReadActiveEpochAsync(
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT COALESCE(MAX(epoch_number), 0) FROM kernel.recovery_epochs";
        var scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }

    public static async Task<TenantAuditWatermark> ReadTenantWatermarkAsync(
        DbConnection connection,
        DbTransaction transaction,
        TenantId tenantId,
        string genesisHash,
        Func<DbConnection, DbTransaction, string, CancellationToken, Task> setLocalTenantAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(setLocalTenantAsync);

        await setLocalTenantAsync(connection, transaction, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);

        long headSeq = 0;
        var headHash = genesisHash;
        await using (var headCmd = CreateTenantQuery(
            connection,
            transaction,
            "SELECT last_sequence, last_hash FROM kernel.audit_chain_heads WHERE tenant_id = @tenant",
            tenantId))
        {
            await using var reader = await headCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                headSeq = reader.GetInt64(0);
                headHash = reader.GetString(1);
            }
        }

        long sealSeq = 0;
        string? sealHash = null;
        await using (var sealCmd = CreateTenantQuery(
            connection,
            transaction,
            """
            SELECT sequence, hash
            FROM kernel.audit_chain_seals
            WHERE tenant_id = @tenant
            ORDER BY sequence DESC
            LIMIT 1
            """,
            tenantId))
        {
            await using var reader = await sealCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                sealSeq = reader.GetInt64(0);
                sealHash = reader.GetString(1);
            }
        }

        var auditCount = await ReadTenantCountAsync(
            connection,
            transaction,
            "SELECT COUNT(*) FROM kernel.audit_entries WHERE tenant_id = @tenant",
            tenantId,
            cancellationToken).ConfigureAwait(false);
        var idempotencyCount = await ReadTenantCountAsync(
            connection,
            transaction,
            "SELECT COUNT(*) FROM kernel.idempotency_records WHERE tenant_id = @tenant",
            tenantId,
            cancellationToken).ConfigureAwait(false);

        await setLocalTenantAsync(connection, transaction, string.Empty, cancellationToken)
            .ConfigureAwait(false);

        return new TenantAuditWatermark(
            tenantId,
            headSeq,
            headHash,
            sealSeq,
            sealHash,
            auditCount,
            idempotencyCount);
    }

    public static List<BackupArtifactDigest> BuildLogicalSnapshotArtifacts(
        string snapshotId,
        string walLsn,
        IReadOnlyList<TenantAuditWatermark> watermarks)
    {
        ArgumentNullException.ThrowIfNull(watermarks);

        var summary = string.Join(
            '|',
            watermarks.Select(w => $"{w.TenantId}:{w.AuditHeadSequence}:{w.AuditHeadHash}:{w.LatestSealSequence}:{w.AuditEntryCount}:{w.IdempotencyRecordCount}"));

        static BackupArtifactDigest MakeDigest(string path, string category, string seed)
        {
            var bytes = Encoding.UTF8.GetBytes(seed);
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            return new BackupArtifactDigest(path, sha, bytes.LongLength, category);
        }

        return
        [
            MakeDigest("logical/clinical_records.snap", "clinical_records", $"clinical|{snapshotId}|{walLsn}|{summary}"),
            MakeDigest("logical/audit_entries.snap", "audit_entries", $"audit_entries|{snapshotId}|{walLsn}|{summary}"),
            MakeDigest("logical/audit_chain_heads.snap", "audit_chain_heads", $"audit_chain_heads|{snapshotId}|{walLsn}|{summary}"),
            MakeDigest("logical/audit_chain_seals.snap", "audit_chain_seals", $"audit_chain_seals|{snapshotId}|{walLsn}|{summary}"),
            MakeDigest("logical/idempotency_records.snap", "idempotency_records", $"idempotency_records|{snapshotId}|{walLsn}|{summary}"),
        ];
    }

    public static List<string> EvaluateCompleteness(
        IReadOnlyList<TenantAuditWatermark> watermarks,
        IReadOnlyList<BackupArtifactDigest> artifacts)
    {
        ArgumentNullException.ThrowIfNull(watermarks);
        ArgumentNullException.ThrowIfNull(artifacts);

        var findings = new List<string>();
        if (artifacts.Count == 0)
        {
            findings.Add("Backup package contains zero captured artifacts.");
        }

        var presentCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var artifact in artifacts)
        {
            if (!IsValidSha256Hex(artifact.Sha256Hex))
            {
                findings.Add($"Artifact '{artifact.RelativePath}' has a missing or malformed SHA-256 digest.");
            }

            if (!string.IsNullOrWhiteSpace(artifact.Category))
            {
                presentCategories.Add(artifact.Category);
            }
        }

        foreach (var required in RequiredAuditCategories)
        {
            if (!presentCategories.Contains(required))
            {
                findings.Add($"Backup package is missing required integrity evidence category '{required}'.");
            }
        }

        foreach (var wm in watermarks)
        {
            if (wm.IdempotencyRecordCount > 0 && (wm.AuditEntryCount == 0 || wm.AuditHeadSequence == 0))
            {
                findings.Add($"Tenant '{wm.TenantId}' has acknowledged write receipts without corresponding audit chain evidence.");
            }

            if (wm.AuditHeadSequence != wm.AuditEntryCount)
            {
                findings.Add($"Tenant '{wm.TenantId}' audit chain head sequence ({wm.AuditHeadSequence}) does not match captured audit entry count ({wm.AuditEntryCount}).");
            }
        }

        return findings;
    }

    public static (bool SealCoversHead, int Discrepancies) EvaluateTenantChainAndWatermark(
        TenantId tenantId,
        bool chainIsIntact,
        long entriesChecked,
        long? brokenAtSequence,
        string? problem,
        string? lastHash,
        long latestSeal,
        bool requireAllChainsSealed,
        TenantAuditWatermark? watermark,
        List<string> blockingReasons)
    {
        ArgumentNullException.ThrowIfNull(blockingReasons);

        var sealCoversHead = entriesChecked == 0 || latestSeal >= entriesChecked;
        var discrepancies = 0;

        if (!chainIsIntact)
        {
            discrepancies++;
            blockingReasons.Add(
                $"Tenant '{tenantId}' audit chain is broken at sequence {brokenAtSequence}: {problem}");
        }

        if (requireAllChainsSealed && !sealCoversHead)
        {
            discrepancies++;
            blockingReasons.Add(
                $"Tenant '{tenantId}' audit chain head ({entriesChecked}) is not covered by a seal (latest seal: {latestSeal}).");
        }

        if (watermark is not null)
        {
            if (entriesChecked < watermark.AuditHeadSequence)
            {
                discrepancies++;
                blockingReasons.Add(
                    $"Tenant '{tenantId}' candidate audit chain ({entriesChecked}) is shorter than manifest watermark ({watermark.AuditHeadSequence}).");
            }
            else if (entriesChecked == watermark.AuditHeadSequence
                && !string.Equals(lastHash, watermark.AuditHeadHash, StringComparison.Ordinal))
            {
                discrepancies++;
                blockingReasons.Add(
                    $"Tenant '{tenantId}' candidate audit head hash does not match backup manifest watermark.");
            }
        }

        return (sealCoversHead, discrepancies);
    }

    public static CommandResult<ReconciliationReport> BuildReconciliationResult(
        Guid reportId,
        BackupManifest manifest,
        string candidateDigest,
        DateTimeOffset reconciledAt,
        string actorId,
        bool manifestSealValid,
        List<TenantReconciliationSummary> tenantSummaries,
        List<ReceiptReconciliationEntry> receiptOutcomes,
        List<VersionReconciliationEntry> versionOutcomes,
        List<string> blockingReasons,
        long totalAuditEntries,
        Func<ReconciliationCertificate, string> computeCertificateSignature,
        IReadOnlyList<SchemaReconciliationSummary>? schemaSummaries = null,
        IReadOnlyList<ProductWriteReceiptReconciliationEntry>? productWriteReceiptOutcomes = null,
        DateTimeOffset? productWriteReceiptLedgerCoverageStartUtc = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(tenantSummaries);
        ArgumentNullException.ThrowIfNull(receiptOutcomes);
        ArgumentNullException.ThrowIfNull(versionOutcomes);
        ArgumentNullException.ThrowIfNull(blockingReasons);
        ArgumentNullException.ThrowIfNull(computeCertificateSignature);

        var passed = blockingReasons.Count == 0;
        ReconciliationCertificate? certificate = null;
        if (passed)
        {
            long verifiedReceipts = receiptOutcomes.Count(static r => r.HasMatchingAuditTransition)
                + (productWriteReceiptOutcomes?.Count(static r => r.HasMatchingAuditTransition) ?? 0);
            var unsignedCert = new ReconciliationCertificate(
                Guid.CreateVersion7(reconciledAt),
                manifest.BackupId,
                candidateDigest,
                reconciledAt,
                actorId,
                verifiedReceipts,
                versionOutcomes.Count,
                totalAuditEntries,
                CertificateSignature: string.Empty);
            certificate = unsignedCert with
            {
                CertificateSignature = computeCertificateSignature(unsignedCert),
            };
        }

        var report = new ReconciliationReport(
            reportId,
            manifest.BackupId,
            candidateDigest,
            reconciledAt,
            passed ? ReconciliationStatus.Verified : ReconciliationStatus.Blocked,
            manifestSealValid,
            EligibleForActivation: passed,
            tenantSummaries,
            receiptOutcomes,
            versionOutcomes,
            blockingReasons,
            certificate,
            SchemaSummaries: schemaSummaries is { Count: > 0 } ? schemaSummaries : null,
            ProductWriteReceiptOutcomes: productWriteReceiptOutcomes is { Count: > 0 } ? productWriteReceiptOutcomes : null,
            ProductWriteReceiptLedgerCoverageStartUtc: productWriteReceiptLedgerCoverageStartUtc);

        return CommandResult<ReconciliationReport>.Success(report);
    }

    private static DbCommand CreateTenantQuery(
        DbConnection connection,
        DbTransaction transaction,
        string sql,
        TenantId tenantId)
    {
        var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        var param = cmd.CreateParameter();
        param.ParameterName = "tenant";
        param.Value = tenantId.Value;
        cmd.Parameters.Add(param);
        return cmd;
    }

    private static async Task<long> ReadTenantCountAsync(
        DbConnection connection,
        DbTransaction transaction,
        string sql,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        await using var cmd = CreateTenantQuery(connection, transaction, sql, tenantId);
        var scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }
}
