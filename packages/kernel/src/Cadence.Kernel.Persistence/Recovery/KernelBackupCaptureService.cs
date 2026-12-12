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
    IClock clock,
    IEnumerable<IRecoverySchemaParticipant>? schemaParticipants = null) : IKernelBackupCaptureService
{
    private readonly IRecoverySchemaParticipant[] _schemaParticipants = (schemaParticipants ?? [])
        .GroupBy(static p => p.SchemaName, StringComparer.Ordinal)
        .Select(static g => g.First())
        .OrderBy(static p => p.SchemaName, StringComparer.Ordinal)
        .ToArray();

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

        var (snapshotId, pgVersion, walLsn) = await RecoverySharedLogic.ReadSnapshotMetadataAsync(connection, transaction, cancellationToken)
            .ConfigureAwait(false);
        var activeEpoch = await RecoverySharedLogic.ReadActiveEpochAsync(connection, transaction, cancellationToken)
            .ConfigureAwait(false);

        var watermarks = new List<TenantAuditWatermark>(orderedTenants.Count);
        var schemaWatermarks = new List<SchemaAuditWatermark>();
        var signatureWatermarks = new List<SignatureReceiptWatermark>();

        foreach (var tenantId in orderedTenants)
        {
            var watermark = await RecoverySharedLogic.ReadTenantWatermarkAsync(
                connection,
                transaction,
                tenantId,
                KernelAuditHash.Genesis,
                (conn, tx, val, ct) => SetLocalTenantAsync((NpgsqlConnection)conn, (NpgsqlTransaction)tx, val, ct),
                cancellationToken).ConfigureAwait(false);
            watermarks.Add(watermark);

            foreach (var participant in _schemaParticipants)
            {
                var sigWatermark = await participant
                    .CaptureSignatureWatermarkAsync(connection, transaction, caller, tenantId, cancellationToken)
                    .ConfigureAwait(false);
                if (sigWatermark is not null)
                {
                    signatureWatermarks.Add(sigWatermark);
                    continue;
                }

                var schemaWatermark = await participant
                    .CaptureWatermarkAsync(connection, transaction, caller, tenantId, cancellationToken)
                    .ConfigureAwait(false);
                schemaWatermarks.Add(schemaWatermark);
            }
        }

        var artifacts = artifactExporter is not null
            ? await artifactExporter(snapshotId, cancellationToken).ConfigureAwait(false)
            : request.PreCapturedArtifacts
                ?? RecoverySharedLogic.BuildLogicalSnapshotArtifacts(snapshotId, walLsn, watermarks);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return RecoveryCanonicalSigner.BuildSignedManifest(
            backupId,
            capturedAt,
            request.Scope,
            pgVersion,
            walLsn,
            snapshotId,
            activeEpoch,
            watermarks,
            artifacts,
            signer.ComputeManifestSeal,
            schemaWatermarks,
            signatureWatermarks);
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

    internal static bool IsValidSha256Hex(string? value) => RecoverySharedLogic.IsValidSha256Hex(value);
}
