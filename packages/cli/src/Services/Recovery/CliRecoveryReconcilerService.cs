using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;

using Npgsql;

namespace Cadence.Cli.Services.Recovery;

/// <summary>
/// Native AOT-compatible <see cref="IKernelRecoveryReconciler"/> backed by Npgsql (<c>CORE-FEAT-754</c>).
/// Verifies manifest integrity, on-disk artifact SHA-256 digests, optional isolated <c>pg_restore</c> into a
/// candidate database, per-tenant audit chains and seals, acknowledged write receipts, and persisted clinical
/// revisions, emitting redacted JSON + Markdown reports and a signed <see cref="ReconciliationCertificate"/>.
/// </summary>
public sealed class CliRecoveryReconcilerService(
    string candidateConnectionString,
    IRecoveryScopeAuthorizer scopeAuthorizer,
    CliRecoverySigner signer,
    IClock? clock = null,
    IReadOnlyList<string>? governedSchemas = null,
    IReadOnlyDictionary<string, byte[]>? signatureVerificationKeys = null) : IKernelRecoveryReconciler
{
    private readonly IClock _clock = clock ?? SystemClock.Instance;
    private readonly IReadOnlyList<string> _governedSchemas = governedSchemas ?? [];
    private readonly IReadOnlyDictionary<string, byte[]>? _signatureVerificationKeys = signatureVerificationKeys;

    public async Task<CommandResult<ReconciliationReport>> ReconcileAsync(
        RecoveryCallerContext caller,
        BackupManifest manifest,
        string candidateDigest,
        bool requireAllChainsSealed = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidateDigest);

        if (scopeAuthorizer.Authorize(caller, manifest.DeclaredScope, RecoveryCapabilities.ReconcileCandidate) is { } denial)
        {
            return denial;
        }

        var reconciledAt = KernelTimestamps.ToStoredPrecision(_clock.UtcNow);
        var reportId = Guid.CreateVersion7(reconciledAt);
        var blockingReasons = new List<string>();

        var manifestSealValid = signer.VerifyManifestSeal(manifest);
        if (!manifestSealValid)
        {
            blockingReasons.Add("Backup manifest integrity seal verification failed.");
        }

        if (!manifest.IsEligibleForActivation || manifest.CompletenessStatus != BackupCompletenessStatus.Complete)
        {
            blockingReasons.Add("Backup manifest is marked incomplete or ineligible for activation.");
        }

        if (manifest.Artifacts.Count == 0 || manifest.Artifacts.Any(a => !CliBackupCaptureService.IsValidSha256Hex(a.Sha256Hex)))
        {
            blockingReasons.Add("Backup manifest artifacts are missing or contain invalid SHA-256 digests.");
        }

        var watermarksByTenant = manifest.TenantWatermarks.ToDictionary(w => w.TenantId);
        var schemaWatermarksByKey = (manifest.SchemaWatermarks ?? []).ToDictionary(w => (w.TenantId, w.SchemaName));
        var signatureWatermarksByTenant = (manifest.SignatureWatermarks ?? []).ToDictionary(w => w.TenantId);
        var tenantSummaries = new List<TenantReconciliationSummary>();
        var receiptOutcomes = new List<ReceiptReconciliationEntry>();
        var versionOutcomes = new List<VersionReconciliationEntry>();
        var schemaSummaries = new List<SchemaReconciliationSummary>();
        var productWriteReceiptOutcomes = new List<ProductWriteReceiptReconciliationEntry>();
        DateTimeOffset? productWriteReceiptCoverageStartUtc = null;
        long totalAuditEntries = 0;

        await using var connection = new NpgsqlConnection(candidateConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        foreach (var tenantId in manifest.DeclaredScope.TenantIds.Distinct().OrderBy(t => t.Value))
        {
            await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var chain = await CliKernelAuditVerifier.VerifyTenantAsync(connection, tx, tenantId, cancellationToken)
                .ConfigureAwait(false);
            totalAuditEntries += chain.EntriesChecked;

            var latestSeal = await ReadLatestSealSequenceAsync(connection, tx, tenantId, cancellationToken)
                .ConfigureAwait(false);
            watermarksByTenant.TryGetValue(tenantId, out var watermark);
            var (sealCoversHead, tenantDiscrepancies) = RecoverySharedLogic.EvaluateTenantChainAndWatermark(
                tenantId,
                chain.IsIntact,
                chain.EntriesChecked,
                chain.BrokenAtSequence,
                chain.Problem,
                chain.LastHash,
                latestSeal,
                requireAllChainsSealed,
                watermark,
                blockingReasons);

            var auditsByActivity = await ReadAuditProjectionsAsync(connection, tx, tenantId, cancellationToken)
                .ConfigureAwait(false);
            var receipts = await ReadReceiptsAsync(connection, tx, tenantId, cancellationToken)
                .ConfigureAwait(false);

            foreach (var receipt in receipts)
            {
                var matchedAudit = auditsByActivity.TryGetValue(receipt.ActivityId, out var list)
                    ? list.FirstOrDefault(a => string.Equals(a.Outcome, "Committed", StringComparison.Ordinal))
                    : null;

                if (matchedAudit is null)
                {
                    tenantDiscrepancies++;
                    var discrepancy = $"Acknowledged write receipt '{receipt.IdempotencyKey}' ({receipt.CommandType}) has no matching committed audit transition.";
                    blockingReasons.Add(discrepancy);
                    receiptOutcomes.Add(new ReceiptReconciliationEntry(
                        tenantId, receipt.IdempotencyKey, receipt.CommandType, receipt.ActivityId, null, null, false, discrepancy));
                }
                else
                {
                    receiptOutcomes.Add(new ReceiptReconciliationEntry(
                        tenantId, receipt.IdempotencyKey, receipt.CommandType, receipt.ActivityId, matchedAudit.Sequence, matchedAudit.Hash, true, null));
                }
            }

            var revisions = await ReadCommittedRevisionsAsync(connection, tx, tenantId, cancellationToken)
                .ConfigureAwait(false);

            foreach (var rev in revisions)
            {
                var matchedAudit = auditsByActivity.TryGetValue(rev.ActivityId, out var list)
                    ? list.FirstOrDefault(a =>
                        string.Equals(a.AggregateType, rev.AggregateType, StringComparison.Ordinal)
                        && string.Equals(a.AggregateId, rev.AggregateId, StringComparison.Ordinal)
                        && a.AggregateVersion == rev.AggregateVersion)
                    : null;

                if (matchedAudit is null)
                {
                    tenantDiscrepancies++;
                    var discrepancy = $"Persisted clinical revision {rev.AggregateType}:{rev.AggregateId}@v{rev.AggregateVersion} lacks a matching audit transition.";
                    blockingReasons.Add(discrepancy);
                    versionOutcomes.Add(new VersionReconciliationEntry(
                        tenantId, rev.AggregateType, rev.AggregateId, rev.AggregateVersion, rev.ActivityId, null, null, false, discrepancy));
                }
                else
                {
                    versionOutcomes.Add(new VersionReconciliationEntry(
                        tenantId, rev.AggregateType, rev.AggregateId, rev.AggregateVersion, rev.ActivityId, matchedAudit.Sequence, matchedAudit.Hash, true, null));
                }
            }

            var (receiptSchemas, blindedReceiptsWithheld, tenantCoverageStartUtc) =
                await CliMultiSchemaRecoveryRunner.InspectDurableProductWriteReceiptsAsync(
                    connection, tx, caller, tenantId, cancellationToken).ConfigureAwait(false);
            if (tenantCoverageStartUtc is { } start
                && (productWriteReceiptCoverageStartUtc is null || start < productWriteReceiptCoverageStartUtc.Value))
            {
                productWriteReceiptCoverageStartUtc = start;
            }

            var effectiveSchemas = _governedSchemas
                .Concat(receiptSchemas)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static s => s, StringComparer.Ordinal)
                .ToList();

            var verifiedAuditRefs = auditsByActivity.Values
                .SelectMany(static list => list)
                .Where(static a => !string.IsNullOrWhiteSpace(a.AggregateType) && !string.IsNullOrWhiteSpace(a.AggregateId))
                .Select(static a => new VerifiedSchemaAuditReference(
                    "kernel", a.AggregateType!, a.AggregateId!, a.AggregateVersion ?? 0, a.Outcome, a.Hash))
                .ToList();

            if (effectiveSchemas.Count > 0 || schemaWatermarksByKey.Count > 0 || signatureWatermarksByTenant.Count > 0)
            {
                signatureWatermarksByTenant.TryGetValue(tenantId, out var expectedSigWm);
                var (tenantSchemaSummaries, extraAuditEntries) = await CliMultiSchemaRecoveryRunner.ReconcileTenantAsync(
                    connection,
                    tx,
                    caller,
                    tenantId,
                    effectiveSchemas,
                    schemaWatermarksByKey,
                    expectedSigWm,
                    verifiedAuditRefs,
                    blockingReasons,
                    _signatureVerificationKeys,
                    cancellationToken).ConfigureAwait(false);
                schemaSummaries.AddRange(tenantSchemaSummaries);
                totalAuditEntries += extraAuditEntries;
            }

            if (blindedReceiptsWithheld)
            {
                var withheldOutcome = CliMultiSchemaRecoveryRunner.CreateBlindedReceiptsWithheldOutcome(tenantId);
                productWriteReceiptOutcomes.Add(withheldOutcome);
                blockingReasons.Add(withheldOutcome.Discrepancy!);
            }

            foreach (string receiptSchema in receiptSchemas)
            {
                await foreach (List<ProductWriteReceipt> batch in CliMultiSchemaRecoveryRunner
                    .StreamDurableProductWriteReceiptsForSchemaAsync(
                        connection, tx, caller, tenantId, receiptSchema,
                        IProductWriteReceiptReader.DefaultBatchSize, cancellationToken)
                    .ConfigureAwait(false))
                {
                    var tenantProductOutcomes = await CliMultiSchemaRecoveryRunner.ReconcileProductWriteReceiptsAsync(
                        connection, tx, caller, tenantId, batch, verifiedAuditRefs, cancellationToken).ConfigureAwait(false);
                    foreach (var outcome in tenantProductOutcomes)
                    {
                        productWriteReceiptOutcomes.Add(outcome);
                        if (!outcome.HasMatchingAuditTransition)
                        {
                            blockingReasons.Add(outcome.Discrepancy ?? $"Product write receipt for schema '{outcome.SchemaName}' failed reconciliation.");
                        }
                    }
                }
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

            tenantSummaries.Add(new TenantReconciliationSummary(
                tenantId,
                chain.IsIntact,
                chain.EntriesChecked,
                latestSeal,
                sealCoversHead,
                receipts.Count,
                revisions.Count,
                tenantDiscrepancies,
                chain.Problem));
        }

        return RecoverySharedLogic.BuildReconciliationResult(
            reportId, manifest, candidateDigest, reconciledAt, caller.Actor.Id, manifestSealValid,
            tenantSummaries, receiptOutcomes, versionOutcomes, blockingReasons, totalAuditEntries,
            signer.ComputeCertificateSignature, schemaSummaries, productWriteReceiptOutcomes,
            productWriteReceiptCoverageStartUtc);
    }

    /// <summary>Verifies every artifact listed in <paramref name="manifest"/> against its on-disk SHA-256 digest.</summary>
    public static async Task<IReadOnlyList<string>> VerifyArtifactsOnDiskAsync(
        BackupManifest manifest,
        string artifactDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var failures = new List<string>();
        var fullBaseDir = Path.GetFullPath(artifactDirectory);

        foreach (var artifact in manifest.Artifacts)
        {
            if (artifact.RelativePath.StartsWith("logical/", StringComparison.Ordinal))
            {
                // Logical-only manifests without physical files on disk are only checked when the file exists.
                var logicalPath = Path.GetFullPath(Path.Combine(fullBaseDir, artifact.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                if (!File.Exists(logicalPath))
                {
                    continue;
                }
            }

            var candidatePath = Path.GetFullPath(Path.Combine(fullBaseDir, artifact.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!candidatePath.StartsWith(fullBaseDir, StringComparison.Ordinal))
            {
                failures.Add($"Artifact path '{artifact.RelativePath}' escapes the artifact directory.");
                continue;
            }

            if (!File.Exists(candidatePath))
            {
                failures.Add($"Artifact '{artifact.RelativePath}' is missing from '{artifactDirectory}'.");
                continue;
            }

            var (actualSha, actualLength) = await CliBackupCaptureService.ComputeFileSha256Async(candidatePath, cancellationToken)
                .ConfigureAwait(false);
            if (!string.Equals(actualSha, artifact.Sha256Hex, StringComparison.OrdinalIgnoreCase))
            {
                failures.Add($"Artifact '{artifact.RelativePath}' SHA-256 mismatch (expected {artifact.Sha256Hex}, actual {actualSha}).");
            }
            else if (actualLength != artifact.ByteLength)
            {
                failures.Add($"Artifact '{artifact.RelativePath}' byte length mismatch (expected {artifact.ByteLength}, actual {actualLength}).");
            }
        }

        return failures;
    }

    /// <summary>Computes a deterministic candidate digest binding the backup manifest and target database.</summary>
    public static string ComputeCandidateDigest(BackupManifest manifest, string candidateConnectionString)
    {
        var builder = DatabaseResetService.ParsePostgresConnectionString("Candidate", candidateConnectionString);
        var seed = $"{manifest.BackupId:D}|{manifest.ManifestIntegritySeal}|{builder.Host}:{builder.Port}/{builder.Database}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));
    }

    /// <summary>Ensures the candidate database is strictly isolated from the primary database when both are provided.</summary>
    public static void EnsureIsolatedCandidateTarget(string candidateConnectionString, string? primaryConnectionString)
    {
        if (string.IsNullOrWhiteSpace(primaryConnectionString))
        {
            return;
        }

        var candidate = DatabaseResetService.ParsePostgresConnectionString("Candidate", candidateConnectionString);
        var primary = DatabaseResetService.ParsePostgresConnectionString("Primary", primaryConnectionString);

        if (string.Equals(candidate.Host, primary.Host, StringComparison.OrdinalIgnoreCase)
            && candidate.Port == primary.Port
            && string.Equals(candidate.Database, primary.Database, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Isolation violation: candidate database must not match the primary database.");
        }
    }

    /// <summary>Restores a <c>pg_dump --format=directory</c> backup into the isolated candidate database.</summary>
    public static async Task RestoreDirectoryDumpAsync(
        string dumpDirectory,
        string candidateConnectionString,
        string? pgRestoreExecutable = null,
        CancellationToken cancellationToken = default)
    {
        var exe = string.IsNullOrWhiteSpace(pgRestoreExecutable) ? "pg_restore" : pgRestoreExecutable;
        var psi = CliBackupCaptureService.CreatePostgresToolProcessStartInfo("Candidate", candidateConnectionString, exe);
        psi.ArgumentList.Add("--clean");
        psi.ArgumentList.Add("--if-exists");
        psi.ArgumentList.Add("--no-owner");
        psi.ArgumentList.Add("--no-privileges");
        psi.ArgumentList.Add(dumpDirectory);

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to launch '{exe}'.");
        var stdOutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var stdErr = await stdErrTask.ConfigureAwait(false);
        _ = await stdOutTask.ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"pg_restore exited with code {process.ExitCode}: {stdErr.Trim()}");
        }
    }

    /// <summary>Renders a human-readable Markdown reconciliation report with blinded/PII redaction enforced.</summary>
    public static string RenderMarkdownReport(ReconciliationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var sb = new StringBuilder();
        sb.AppendLine("# Cadence GxP Recovery Reconciliation Report");
        sb.AppendLine();
        sb.AppendLine($"- **Report ID:** `{report.ReportId:D}`");
        sb.AppendLine($"- **Backup ID:** `{report.BackupId:D}`");
        sb.AppendLine($"- **Candidate Digest:** `{report.CandidateDigest}`");
        sb.AppendLine($"- **Reconciled At (UTC):** `{report.ReconciledAtUtc.UtcDateTime:O}`");
        sb.AppendLine($"- **Status:** `{report.Status}`");
        sb.AppendLine($"- **Manifest Integrity Valid:** `{report.ManifestIntegrityValid}`");
        sb.AppendLine($"- **Eligible For Activation:** `{report.EligibleForActivation}`");
        sb.AppendLine($"- **Blinded/PII Policy:** Operator-facing summaries exclude blinded treatment assignments and IdentityVault PII.");
        string coverageNote = report.ProductWriteReceiptLedgerCoverageStartUtc is { } coverageStart
            ? $"`{coverageStart.UtcDateTime:O}` (writes predating this timestamp are outside product write-receipt ledger coverage)"
            : "`None` (no post-migration product write receipts recorded in candidate)";
        sb.AppendLine($"- **Product Write Receipt Ledger Coverage Start (UTC):** {coverageNote}");
        sb.AppendLine();
        sb.AppendLine("## Tenant Summary");
        sb.AppendLine();
        sb.AppendLine("| Tenant ID | Audit Chain Intact | Audit Entries | Latest Seal | Seal Covers Head | Receipts | Versions | Discrepancies |");
        sb.AppendLine("| --- | --- | ---: | ---: | --- | ---: | ---: | ---: |");
        foreach (var t in report.Tenants)
        {
            sb.AppendLine($"| `{t.TenantId}` | {t.AuditChainIntact} | {t.AuditEntriesChecked} | {t.LatestSealSequence} | {t.SealCoversHead} | {t.AcknowledgedReceiptsChecked} | {t.PersistedVersionsChecked} | {t.DiscrepancyCount} |");
        }

        if (report.ProductWriteReceiptOutcomes is { Count: > 0 } productOutcomes)
        {
            int verifiedCount = productOutcomes.Count(static o => o.HasMatchingAuditTransition);
            int unmatchedCount = productOutcomes.Count - verifiedCount;
            sb.AppendLine();
            sb.AppendLine("## Product Write Receipt Reconciliation");
            sb.AppendLine();
            sb.AppendLine($"- **Verified Product Write Receipts:** `{verifiedCount}`");
            sb.AppendLine($"- **Unmatched Product Write Receipts:** `{unmatchedCount}`");
            sb.AppendLine();
            sb.AppendLine("| Tenant ID | Schema | Entity | Entity ID | Version | Matched | Discrepancy |");
            sb.AppendLine("| --- | --- | --- | --- | ---: | --- | --- |");
            foreach (var o in productOutcomes)
            {
                bool isBlinded = string.Equals(o.SchemaName, "allocate", StringComparison.Ordinal);
                string entityName = isBlinded ? "[REDACTED]" : CliRecoveryRedactor.RedactOperatorText(o.EntityName);
                string entityId = isBlinded ? "[REDACTED]" : CliRecoveryRedactor.RedactOperatorText(o.EntityId);
                string discrepancy = o.Discrepancy is null ? string.Empty : CliRecoveryRedactor.RedactOperatorText(o.Discrepancy);
                sb.AppendLine($"| `{o.TenantId}` | `{o.SchemaName}` | `{entityName}` | `{entityId}` | {o.VersionIndex} | {o.HasMatchingAuditTransition} | {discrepancy} |");
            }
        }

        if (report.BlockingReasons.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Blocking Reasons");
            sb.AppendLine();
            foreach (var reason in report.BlockingReasons)
            {
                sb.AppendLine($"- {CliRecoveryRedactor.RedactOperatorText(reason)}");
            }
        }

        if (report.Certificate is { } cert)
        {
            sb.AppendLine();
            sb.AppendLine("## Reconciliation Certificate");
            sb.AppendLine();
            sb.AppendLine($"- **Certificate ID:** `{cert.CertificateId:D}`");
            sb.AppendLine($"- **Verified Receipts:** `{cert.VerifiedReceipts}`");
            sb.AppendLine($"- **Verified Versions:** `{cert.VerifiedVersions}`");
            sb.AppendLine($"- **Verified Audit Entries:** `{cert.VerifiedAuditEntries}`");
            sb.AppendLine($"- **Signature (HMAC-SHA256):** `{cert.CertificateSignature}`");
        }

        return sb.ToString();
    }

    private static async Task<long> ReadLatestSealSequenceAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        const string sql = "SELECT COALESCE(MAX(sequence), 0) FROM kernel.audit_chain_seals WHERE tenant_id = @tenant";
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddWithValue("tenant", tenantId.Value);
        var scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }

    private static async Task<Dictionary<Guid, List<AuditProjection>>> ReadAuditProjectionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT activity_id, sequence, hash, outcome, aggregate_type, aggregate_id, aggregate_version
            FROM kernel.audit_entries
            WHERE tenant_id = @tenant
            ORDER BY sequence
            """;
        var byActivity = new Dictionary<Guid, List<AuditProjection>>();
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddWithValue("tenant", tenantId.Value);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var activityId = reader.GetGuid(0);
            string? aggregateType = await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(4);
            string? aggregateId = await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(5);
            long? aggregateVersion = await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(6);
            var proj = new AuditProjection(
                activityId,
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3),
                aggregateType,
                aggregateId,
                aggregateVersion);

            if (!byActivity.TryGetValue(activityId, out var list))
            {
                list = [];
                byActivity[activityId] = list;
            }

            list.Add(proj);
        }

        return byActivity;
    }

    private static async Task<List<(string IdempotencyKey, string CommandType, Guid ActivityId)>> ReadReceiptsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT idempotency_key, command_type, activity_id
            FROM kernel.idempotency_records
            WHERE tenant_id = @tenant
            ORDER BY recorded_at, idempotency_key
            """;
        var list = new List<(string, string, Guid)>();
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddWithValue("tenant", tenantId.Value);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add((reader.GetString(0), reader.GetString(1), reader.GetGuid(2)));
        }

        return list;
    }

    private static async Task<List<(Guid ActivityId, string AggregateType, string AggregateId, long AggregateVersion)>> ReadCommittedRevisionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id, aggregate_type, aggregate_id, aggregate_version
            FROM kernel.provenance_activities
            WHERE tenant_id = @tenant
              AND outcome = 'Committed'
              AND aggregate_type IS NOT NULL
              AND aggregate_id IS NOT NULL
              AND aggregate_version IS NOT NULL
            ORDER BY recorded_at, id
            """;
        var list = new List<(Guid, string, string, long)>();
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddWithValue("tenant", tenantId.Value);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3)));
        }

        return list;
    }

    private sealed record AuditProjection(
        Guid ActivityId,
        long Sequence,
        string Hash,
        string Outcome,
        string? AggregateType,
        string? AggregateId,
        long? AggregateVersion);
}
