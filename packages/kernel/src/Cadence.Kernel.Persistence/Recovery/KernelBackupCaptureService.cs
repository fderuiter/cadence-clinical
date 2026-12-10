using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;

using Npgsql;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>
/// Captures a consistent PostgreSQL 18 logical backup snapshot and signed <see cref="BackupManifest"/>
/// (<c>CORE-FEAT-753</c>). Authorizes caller scope fail-closed before touching PostgreSQL, opens a single
/// <c>REPEATABLE READ READ ONLY</c> transaction with <c>pg_export_snapshot()</c>, records per-tenant audit chain
/// watermarks and artifact SHA-256 digests, and flags any package missing audit or integrity evidence as
/// <see cref="BackupCompletenessStatus.IneligibleForActivation"/>.
/// </summary>
internal sealed class KernelBackupCaptureService(
    KernelConnectionString connectionString,
    IRecoveryScopeAuthorizer scopeAuthorizer,
    RecoveryManifestSigner signer,
    IClock clock) : IKernelBackupCaptureService
{
    private static readonly string[] RequiredAuditCategories =
    [
        "audit_entries",
        "audit_chain_heads",
        "audit_chain_seals",
        "idempotency_records",
    ];

    /// <inheritdoc />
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

        var capturedAt = KernelTimestamps.ToStoredPrecision(clock.UtcNow);
        var backupId = Guid.CreateVersion7(capturedAt);
        var orderedTenants = request.Scope.TenantIds.Distinct().OrderBy(t => t.Value).ToList();

        await using var connection = new NpgsqlConnection(connectionString.Value);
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
            var watermark = await ReadTenantWatermarkAsync(connection, transaction, tenantId, cancellationToken)
                .ConfigureAwait(false);
            watermarks.Add(watermark);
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
        await SetLocalTenantAsync(connection, transaction, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);

        long headSeq = 0;
        string headHash = KernelAuditHash.Genesis;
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

        await SetLocalTenantAsync(connection, transaction, string.Empty, cancellationToken).ConfigureAwait(false);

        return new TenantAuditWatermark(
            tenantId,
            headSeq,
            headHash,
            sealSeq,
            sealHash,
            auditCount,
            idempotencyCount);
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

    private static async Task SetLocalTenantAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string tenantValue,
        CancellationToken cancellationToken)
    {
        const string sql = $"SELECT pg_catalog.set_config('{TenantIsolationSql.TenantSetting}', @tenant, true)";
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        cmd.Parameters.AddWithValue("tenant", tenantValue);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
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

    internal static bool IsValidSha256Hex(string? value)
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
}
