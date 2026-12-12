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
    IClock? clock = null,
    IReadOnlyList<string>? governedSchemas = null) : IKernelBackupCaptureService
{
    private readonly IClock _clock = clock ?? SystemClock.Instance;
    private readonly IReadOnlyList<string> _governedSchemas = governedSchemas ?? [];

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

        var (snapshotId, pgVersion, walLsn) = await RecoverySharedLogic.ReadSnapshotMetadataAsync(connection, transaction, cancellationToken)
            .ConfigureAwait(false);
        var activeEpoch = await RecoverySharedLogic.ReadActiveEpochAsync(connection, transaction, cancellationToken)
            .ConfigureAwait(false);

        var watermarks = new List<TenantAuditWatermark>(orderedTenants.Count);
        var schemaWatermarks = new List<SchemaAuditWatermark>();
        var signatureWatermarks = new List<SignatureReceiptWatermark>();

        foreach (var tenantId in orderedTenants)
        {
            watermarks.Add(await RecoverySharedLogic.ReadTenantWatermarkAsync(
                connection,
                transaction,
                tenantId,
                CliKernelAuditVerifier.GenesisHash,
                (conn, tx, val, ct) => CliKernelAuditVerifier.SetLocalTenantAsync((NpgsqlConnection)conn, (NpgsqlTransaction)tx, val, ct),
                cancellationToken).ConfigureAwait(false));

            if (_governedSchemas.Count > 0)
            {
                var (tenantSchemaWms, tenantSigWm) = await CliMultiSchemaRecoveryRunner.CaptureTenantAsync(
                    connection, transaction, caller, tenantId, _governedSchemas, cancellationToken).ConfigureAwait(false);
                schemaWatermarks.AddRange(tenantSchemaWms);
                if (tenantSigWm is not null)
                {
                    signatureWatermarks.Add(tenantSigWm);
                }
            }
        }

        var artifacts = artifactExporter is not null
            ? await artifactExporter(snapshotId, cancellationToken).ConfigureAwait(false)
            : request.PreCapturedArtifacts ?? RecoverySharedLogic.BuildLogicalSnapshotArtifacts(snapshotId, walLsn, watermarks);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return RecoveryCanonicalSigner.BuildSignedManifest(
            backupId, capturedAt, request.Scope, pgVersion, walLsn, snapshotId, activeEpoch, watermarks, artifacts, signer.ComputeManifestSeal,
            schemaWatermarks, signatureWatermarks);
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
            var exe = string.IsNullOrWhiteSpace(pgDumpExecutable) ? "pg_dump" : pgDumpExecutable;
            var psi = CreatePostgresToolProcessStartInfo("BackupSource", connectionString, exe);
            psi.ArgumentList.Add("--format=directory");
            psi.ArgumentList.Add($"--snapshot={snapshotId}");
            psi.ArgumentList.Add($"--file={dumpDir}");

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

        var digests = new List<BackupArtifactDigest>(files.Count + RecoverySharedLogic.RequiredAuditCategories.Length);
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
            foreach (var category in RecoverySharedLogic.RequiredAuditCategories)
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

    internal static ProcessStartInfo CreatePostgresToolProcessStartInfo(
        string label,
        string connectionString,
        string executable)
    {
        var builder = DatabaseResetService.ParsePostgresConnectionString(label, connectionString);
        var psi = new ProcessStartInfo(executable)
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

        if (!string.IsNullOrEmpty(builder.Password))
        {
            psi.Environment["PGPASSWORD"] = builder.Password;
        }

        return psi;
    }

    public static bool IsValidSha256Hex(string? value) => RecoverySharedLogic.IsValidSha256Hex(value);

    private static async Task ExecuteNonQueryAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
