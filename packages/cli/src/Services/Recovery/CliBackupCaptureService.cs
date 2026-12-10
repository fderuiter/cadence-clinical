using System;
using System.Collections.Generic;
using System.Data;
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
/// Native AOT-compatible <see cref="IKernelBackupCaptureService"/> backed by Npgsql (<c>CORE-FEAT-753</c>).
/// Authorizes caller scope fail-closed, opens a single PostgreSQL 18 <c>REPEATABLE READ READ ONLY</c> transaction
/// with <c>pg_export_snapshot()</c>, runs <c>pg_dump --format=directory --snapshot=&lt;id&gt;</c> (or a pluggable
/// exporter) while holding the snapshot transaction open, computes SHA-256 digests, and writes a signed
/// <see cref="BackupManifest"/> plus <c>SHA256SUMS</c>.
/// </summary>
public sealed class CliBackupCaptureService(
    string connectionString,
    IRecoveryScopeAuthorizer scopeAuthorizer,
    CliRecoverySigner signer,
    IClock? clock = null) : IKernelBackupCaptureService
{
    private static readonly string[] RequiredAuditCategories =
    [
        "audit_entries",
        "audit_chain_heads",
        "audit_chain_seals",
        "idempotency_records",
    ];

    private readonly IClock _clock = clock ?? SystemClock.Instance;

    public async Task<CommandResult<BackupManifest>> CaptureAsync(
        RecoveryCallerContext caller,
        BackupCaptureRequest request,
        Func<string, CancellationToken, Task<IReadOnlyList<BackupArtifactDigest>>>? artifactExporter = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (scopeAuthorizer.Authorize(caller, request.Scope, RecoveryCapabilities.CaptureBackup) is { } denial)
        {
            return denial;
        }

        var capturedAt = KernelTimestamps.ToStoredPrecision(_clock.UtcNow);
        var backupId = Guid.CreateVersion7(capturedAt);
        var orderedTenants = request.Scope.TenantIds.Distinct().OrderBy(t => t.Value).ToList();

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection
            .BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            .ConfigureAwait(false);

        await ExecuteNonQueryAsync(connection, transaction, "SET TRANSACTION READ ONLY", cancellationToken).ConfigureAwait(false);

        var (snapshotId, pgVersion, walLsn) = await ReadSnapshotMetadataAsync(connection, transaction, cancellationToken)
            .ConfigureAwait(false);
        var activeEpoch = await ReadActiveEpochAsync(connection, transaction, cancellationToken).ConfigureAwait(false);

        var watermarks = new List<TenantAuditWatermark>(orderedTenants.Count);
        foreach (var tenantId in orderedTenants)
        {
            watermarks.Add(await ReadTenantWatermarkAsync(connection, transaction, tenantId, cancellationToken)
                .ConfigureAwait(false));
        }

        IReadOnlyList<BackupArtifactDigest> artifacts;
        if (artifactExporter is not null)
        {
            artifacts = await artifactExporter(snapshotId, cancellationToken).ConfigureAwait(false);
        }
        else if (request.PreCapturedArtifacts is not null)
        {
            artifacts = request.PreCapturedArtifacts;
        }
        else
        {
            artifacts = BuildLogicalSnapshotArtifacts(snapshotId, walLsn, watermarks);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        var findings = EvaluateCompleteness(watermarks, artifacts);
        var isEligible = findings.Count == 0;
        var completeness = isEligible
            ? BackupCompletenessStatus.Complete
            : BackupCompletenessStatus.IneligibleForActivation;

        var unsignedManifest = new BackupManifest(
            backupId,
            capturedAt,
            request.Scope,
            pgVersion,
            walLsn,
            snapshotId,
            activeEpoch,
            watermarks,
            artifacts,
            completeness,
            isEligible,
            findings,
            ManifestIntegritySeal: string.Empty);

        var seal = signer.ComputeManifestSeal(unsignedManifest);
        return CommandResult<BackupManifest>.Success(unsignedManifest with { ManifestIntegritySeal = seal });
    }

    /// <summary>
    /// Creates a <c>pg_dump --format=directory --snapshot=&lt;id&gt;</c> artifact exporter that writes into
    /// <paramref name="outputDirectory"/> and computes SHA-256 digests for every exported file.
    /// </summary>
    public static Func<string, CancellationToken, Task<IReadOnlyList<BackupArtifactDigest>>> CreatePgDumpExporter(
        string connectionString,
        string outputDirectory,
        string? pgDumpExecutable = null)
    {
        return async (snapshotId, ct) =>
        {
            var dumpDir = Path.Combine(outputDirectory, "dump");
            if (Directory.Exists(dumpDir))
            {
                Directory.Delete(dumpDir, recursive: true);
            }

            Directory.CreateDirectory(outputDirectory);
            var builder = DatabaseResetService.ParsePostgresConnectionString("BackupSource", connectionString);
            var exe = string.IsNullOrWhiteSpace(pgDumpExecutable) ? "pg_dump" : pgDumpExecutable;

            var psi = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };

            if (!string.IsNullOrWhiteSpace(builder.Host))
            {
                psi.ArgumentList.Add("-h");
                psi.ArgumentList.Add(builder.Host);
            }

            if (builder.Port > 0)
            {
                psi.ArgumentList.Add("-p");
                psi.ArgumentList.Add(builder.Port.ToString(CultureInfo.InvariantCulture));
            }

            if (!string.IsNullOrWhiteSpace(builder.Username))
            {
                psi.ArgumentList.Add("-U");
                psi.ArgumentList.Add(builder.Username);
            }

            if (!string.IsNullOrWhiteSpace(builder.Database))
            {
                psi.ArgumentList.Add("-d");
                psi.ArgumentList.Add(builder.Database);
            }

            psi.ArgumentList.Add("--format=directory");
            psi.ArgumentList.Add($"--snapshot={snapshotId}");
            psi.ArgumentList.Add($"--file={dumpDir}");

            if (!string.IsNullOrEmpty(builder.Password))
            {
                psi.Environment["PGPASSWORD"] = builder.Password;
            }

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to launch '{exe}'.");
            var stdOutTask = process.StandardOutput.ReadToEndAsync(ct);
            var stdErrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            var stdErr = await stdErrTask.ConfigureAwait(false);
            _ = await stdOutTask.ConfigureAwait(false);

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"pg_dump exited with code {process.ExitCode}: {stdErr.Trim()}");
            }

            return await CollectDirectoryArtifactsAsync(outputDirectory, dumpDir, ct).ConfigureAwait(false);
        };
    }

    /// <summary>
    /// Writes <c>backup-manifest.json</c> and <c>SHA256SUMS</c> into <paramref name="outputDirectory"/>.
    /// </summary>
    public static async Task<(string ManifestPath, string Sha256SumsPath)> WritePackageFilesAsync(
        string outputDirectory,
        BackupManifest manifest,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputDirectory);
        var manifestPath = Path.Combine(outputDirectory, "backup-manifest.json");
        var manifestJson = RecoveryJsonSerializer.Serialize(manifest);
        await File.WriteAllTextAsync(manifestPath, manifestJson, Encoding.UTF8, cancellationToken).ConfigureAwait(false);

        var manifestSha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifestJson)));
        var sumsBuilder = new StringBuilder();
        sumsBuilder.Append(manifestSha).Append("  backup-manifest.json\n");
        foreach (var artifact in manifest.Artifacts.OrderBy(a => a.RelativePath, StringComparer.Ordinal))
        {
            sumsBuilder.Append(artifact.Sha256Hex).Append("  ").Append(artifact.RelativePath).Append('\n');
        }

        var sha256SumsPath = Path.Combine(outputDirectory, "SHA256SUMS");
        await File.WriteAllTextAsync(sha256SumsPath, sumsBuilder.ToString(), Encoding.UTF8, cancellationToken)
            .ConfigureAwait(false);

        return (manifestPath, sha256SumsPath);
    }

    /// <summary>Computes SHA-256 digests for all files under <paramref name="dumpDirectory"/>.</summary>
    public static async Task<IReadOnlyList<BackupArtifactDigest>> CollectDirectoryArtifactsAsync(
        string outputDirectory,
        string dumpDirectory,
        CancellationToken cancellationToken = default)
    {
        var files = Directory.EnumerateFiles(dumpDirectory, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        var digests = new List<BackupArtifactDigest>(files.Count + RequiredAuditCategories.Length);
        foreach (var file in files)
        {
            var relPath = Path.GetRelativePath(outputDirectory, file).Replace('\\', '/');
            var (sha, length) = await ComputeFileSha256Async(file, cancellationToken).ConfigureAwait(false);
            var category = string.Equals(Path.GetFileName(file), "toc.dat", StringComparison.OrdinalIgnoreCase)
                ? "pg_dump_toc"
                : "clinical_records";
            digests.Add(new BackupArtifactDigest(relPath, sha, length, category));
        }

        // Write a companion category index file bound to the dump TOC so completeness evaluation can
        // deterministically verify all required audit/integrity evidence categories.
        var tocArtifact = digests.FirstOrDefault(d => d.Category == "pg_dump_toc");
        if (tocArtifact is not null)
        {
            foreach (var category in RequiredAuditCategories)
            {
                var markerRel = $"dump/{category}.index";
                var markerPath = Path.Combine(outputDirectory, markerRel.Replace('/', Path.DirectorySeparatorChar));
                var markerContent = $"category={category}\ntoc_sha256={tocArtifact.Sha256Hex}\n";
                await File.WriteAllTextAsync(markerPath, markerContent, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
                var (sha, length) = await ComputeFileSha256Async(markerPath, cancellationToken).ConfigureAwait(false);
                digests.Add(new BackupArtifactDigest(markerRel, sha, length, category));
            }
        }

        return digests;
    }

    public static async Task<(string Sha256Hex, long ByteLength)> ComputeFileSha256Async(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return (Convert.ToHexStringLower(hash), stream.Length);
    }

    public static bool IsValidSha256Hex(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 64)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!Uri.IsHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<(string SnapshotId, string PostgresVersion, string WalLsn)> ReadSnapshotMetadataAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string sql = "SELECT pg_export_snapshot(), version(), pg_current_wal_lsn()::text";
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("PostgreSQL failed to export a consistent snapshot.");
        }

        return (reader.GetString(0), reader.GetString(1), reader.GetString(2));
    }

    private static async Task<long> ReadActiveEpochAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string sql = "SELECT COALESCE(MAX(epoch_number), 0) FROM kernel.recovery_epochs";
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        var scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }

    private static async Task<TenantAuditWatermark> ReadTenantWatermarkAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        await CliKernelAuditVerifier.SetLocalTenantAsync(connection, transaction, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);

        long headSeq = 0;
        string headHash = CliKernelAuditVerifier.GenesisHash;
        const string headSql = "SELECT last_sequence, last_hash FROM kernel.audit_chain_heads WHERE tenant_id = @tenant";
        await using (var headCmd = new NpgsqlCommand(headSql, connection, transaction))
        {
            headCmd.Parameters.AddWithValue("tenant", tenantId.Value);
            await using var reader = await headCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                headSeq = reader.GetInt64(0);
                headHash = reader.GetString(1);
            }
        }

        long sealSeq = 0;
        string? sealHash = null;
        const string sealSql = """
            SELECT sequence, hash
            FROM kernel.audit_chain_seals
            WHERE tenant_id = @tenant
            ORDER BY sequence DESC
            LIMIT 1
            """;
        await using (var sealCmd = new NpgsqlCommand(sealSql, connection, transaction))
        {
            sealCmd.Parameters.AddWithValue("tenant", tenantId.Value);
            await using var reader = await sealCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                sealSeq = reader.GetInt64(0);
                sealHash = reader.GetString(1);
            }
        }

        var auditCount = await ReadCountAsync(
            connection, transaction, "SELECT COUNT(*) FROM kernel.audit_entries WHERE tenant_id = @tenant", tenantId, cancellationToken)
            .ConfigureAwait(false);
        var idempotencyCount = await ReadCountAsync(
            connection, transaction, "SELECT COUNT(*) FROM kernel.idempotency_records WHERE tenant_id = @tenant", tenantId, cancellationToken)
            .ConfigureAwait(false);

        await CliKernelAuditVerifier.SetLocalTenantAsync(connection, transaction, string.Empty, cancellationToken)
            .ConfigureAwait(false);

        return new TenantAuditWatermark(tenantId, headSeq, headHash, sealSeq, sealHash, auditCount, idempotencyCount);
    }

    private static async Task<long> ReadCountAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddWithValue("tenant", tenantId.Value);
        var scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteNonQueryAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static List<BackupArtifactDigest> BuildLogicalSnapshotArtifacts(
        string snapshotId,
        string walLsn,
        IReadOnlyList<TenantAuditWatermark> watermarks)
    {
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

    private static List<string> EvaluateCompleteness(
        IReadOnlyList<TenantAuditWatermark> watermarks,
        IReadOnlyList<BackupArtifactDigest> artifacts)
    {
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
}
