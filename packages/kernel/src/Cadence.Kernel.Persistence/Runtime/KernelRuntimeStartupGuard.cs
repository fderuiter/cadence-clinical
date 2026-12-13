using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Runtime;

using Microsoft.Extensions.Configuration;

using Npgsql;

namespace Cadence.Kernel.Persistence.Runtime;

/// <summary>
/// Recorded active release state read from PostgreSQL (<c>kernel.release_promotions</c>) at host startup
/// (<c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>).
/// </summary>
public sealed record RuntimeReleaseState(
    string? LastWriterVersion,
    string? StateFormat,
    VersionCompatibilityEnvelope? RecordedEnvelope = null);

/// <summary>
/// Reads the last promoted writer version, recorded state format, and compatibility envelope from durable storage
/// at host startup so hosts never validate configuration only against itself (<c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>).
/// </summary>
public interface IRuntimeReleaseStateReader
{
    /// <summary>
    /// Reads the latest promoted release state, or <see langword="null"/> when no promotion has been recorded yet.
    /// </summary>
    Task<RuntimeReleaseState?> ReadLatestPromotedStateAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// PostgreSQL implementation of <see cref="IRuntimeReleaseStateReader"/> querying <c>kernel.release_promotions</c>
/// while honoring forced Tenant RLS (<c>cadence.tenant_id</c>) when running as the application role.
/// </summary>
public sealed class PostgresRuntimeReleaseStateReader(
    string connectionString,
    IConfiguration configuration) : IRuntimeReleaseStateReader
{
    /// <inheritdoc />
    public async Task<RuntimeReleaseState?> ReadLatestPromotedStateAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            (RuntimeReleaseState? directState, DateTimeOffset? _) =
                await QueryLatestPromotionOnConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
            if (directState is not null)
            {
                return directState;
            }

            // Under forced Tenant RLS (application role), set cadence.tenant_id across configured or registered tenants.
            var tenantIds = new List<string>();
            string? configuredTenant = configuration["RELEASE_TENANT_ID"] ?? configuration["Release:TenantId"];
            if (Guid.TryParse(configuredTenant, out Guid configuredGuid) && configuredGuid != Guid.Empty)
            {
                tenantIds.Add(configuredGuid.ToString("D"));
            }

            try
            {
                await using var tenantCmd = new NpgsqlCommand("SELECT id FROM kernel.tenants LIMIT 200;", connection);
                await using NpgsqlDataReader tenantReader = await tenantCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await tenantReader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    if (!await tenantReader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false))
                    {
                        string tid = tenantReader.GetGuid(0).ToString("D");
                        if (!tenantIds.Contains(tid, StringComparer.OrdinalIgnoreCase))
                        {
                            tenantIds.Add(tid);
                        }
                    }
                }
            }
            catch (PostgresException ex) when (string.Equals(ex.SqlState, "42P01", StringComparison.Ordinal))
            {
                // kernel.tenants not yet created.
            }

            RuntimeReleaseState? bestState = null;
            DateTimeOffset bestTimestamp = DateTimeOffset.MinValue;
            foreach (string tid in tenantIds)
            {
                await using (var setCmd = new NpgsqlCommand("SELECT pg_catalog.set_config('cadence.tenant_id', @tid, false);", connection))
                {
                    setCmd.Parameters.AddWithValue("tid", tid);
                    await setCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                (RuntimeReleaseState? state, DateTimeOffset? recordedAt) =
                    await QueryLatestPromotionOnConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
                if (state is not null && (recordedAt ?? DateTimeOffset.MinValue) >= bestTimestamp)
                {
                    bestState = state;
                    bestTimestamp = recordedAt ?? DateTimeOffset.MinValue;
                }
            }

            return bestState;
        }
        catch (PostgresException ex) when (string.Equals(ex.SqlState, "42P01", StringComparison.Ordinal))
        {
            // Table not yet created (initial bootstrap before first migration).
            return null;
        }
    }

    private static async Task<(RuntimeReleaseState? State, DateTimeOffset? RecordedAtUtc)> QueryLatestPromotionOnConnectionAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            SELECT release_tag, accepted_state_format, min_compatible_reader_version, max_writer_version, recorded_at_utc
            FROM kernel.release_promotions
            WHERE status = 'Promoted'
            ORDER BY recorded_at_utc DESC
            LIMIT 1;
            """,
            connection);
        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return (null, null);
        }

        string? lastWriter = await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false)
            ? null
            : reader.GetString(0);
        string? stateFormat = await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false)
            ? null
            : reader.GetString(1);
        string? minReader = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false)
            ? null
            : reader.GetString(2);
        string? maxWriter = await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false)
            ? null
            : reader.GetString(3);
        DateTimeOffset? recordedAt = await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false)
            ? null
            : await reader.GetFieldValueAsync<DateTimeOffset>(4, cancellationToken).ConfigureAwait(false);

        if (lastWriter is null && stateFormat is null)
        {
            return (null, recordedAt);
        }

        VersionCompatibilityEnvelope? recordedEnvelope =
            !string.IsNullOrWhiteSpace(minReader)
            && !string.IsNullOrWhiteSpace(maxWriter)
            && !string.IsNullOrWhiteSpace(stateFormat)
                ? new VersionCompatibilityEnvelope(minReader, maxWriter, stateFormat)
                : null;

        return (new RuntimeReleaseState(lastWriter, stateFormat, recordedEnvelope), recordedAt);
    }
}

/// <summary>
/// Shared startup guard enforcing routine destructive-reset refusal (<c>CORE-FEAT-752</c>) and database-backed
/// version-overlap / rollback-readability envelope verification (<c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>)
/// across every runtime host.
/// </summary>
public static class KernelRuntimeStartupGuard
{
    /// <summary>
    /// Refuses routine startup when destructive database reset flags are set.
    /// </summary>
    public static void EnsureNoRoutineDestructiveResetRequested(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        bool resetOnStartup = configuration.GetValue("Database:ResetOnStartup", defaultValue: false);
        bool envReset = string.Equals(
            configuration["CADENCE_DESTRUCTIVE_RESET"],
            "true",
            StringComparison.OrdinalIgnoreCase)
            || string.Equals(configuration["CADENCE_DESTRUCTIVE_RESET"], "1", StringComparison.Ordinal);

        if (resetOnStartup || envReset)
        {
            throw new InvalidOperationException(
                "K.Disposition.RoutineResetBlocked: Destructive database reset flags (Database:ResetOnStartup / CADENCE_DESTRUCTIVE_RESET) are prohibited during routine startup or restart. Use an independent, dual-authorized, Part 11 e-signed disposition workflow.");
        }
    }

    /// <summary>
    /// Validates the booting host's declared release compatibility envelope against the last promoted writer version,
    /// state format, and compatibility envelope recorded in PostgreSQL, stopping startup on incompatibility.
    /// </summary>
    public static async Task EnsureReleaseCompatibilityEnvelopeAsync(
        IConfiguration configuration,
        IVersionOverlapEnvelopeValidator validator,
        IRuntimeReleaseStateReader stateReader,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(stateReader);

        string? configuredPredecessor = configuration["RELEASE_PREDECESSOR_VERSION"] ?? configuration["Release:PredecessorVersion"];
        string? candidate = configuration["RELEASE_CURRENT_VERSION"] ?? configuration["Release:CurrentVersion"];
        string? minReader = configuration["RELEASE_MIN_COMPATIBLE_READER_VERSION"] ?? configuration["Release:MinCompatibleReaderVersion"];
        string? maxWriter = configuration["RELEASE_MAX_WRITER_VERSION"] ?? configuration["Release:MaxWriterVersion"];
        string? acceptedFormat = configuration["RELEASE_ACCEPTED_STATE_FORMAT"] ?? configuration["Release:AcceptedStateFormat"];

        if (string.IsNullOrWhiteSpace(configuredPredecessor)
            && string.IsNullOrWhiteSpace(candidate)
            && string.IsNullOrWhiteSpace(minReader)
            && string.IsNullOrWhiteSpace(maxWriter)
            && string.IsNullOrWhiteSpace(acceptedFormat))
        {
            return;
        }

        RuntimeReleaseState? dbState = await stateReader
            .ReadLatestPromotedStateAsync(cancellationToken)
            .ConfigureAwait(false);

        string effectivePredecessor = dbState?.LastWriterVersion ?? configuredPredecessor ?? string.Empty;
        string effectiveActiveStateFormat = dbState?.StateFormat ?? acceptedFormat ?? "kernel-v1";

        var hostEnvelope = new VersionCompatibilityEnvelope(
            MinCompatibleReaderVersion: minReader ?? string.Empty,
            MaxWriterVersion: maxWriter ?? string.Empty,
            AcceptedStateFormat: acceptedFormat ?? "kernel-v1");

        CompatibilityValidationResult overlap = validator.ValidateOverlap(new OverlapValidationRequest(
            PredecessorVersion: effectivePredecessor,
            CandidateVersion: candidate ?? string.Empty,
            Envelope: hostEnvelope,
            ActiveStateFormat: effectiveActiveStateFormat));

        if (!overlap.IsCompatible)
        {
            throw new InvalidOperationException($"{overlap.Code}: {overlap.Reason}");
        }

        if (dbState?.RecordedEnvelope is not null)
        {
            CompatibilityValidationResult rollbackReadability = validator.ValidateRollbackReadability(
                new RollbackReadabilityRequest(
                    TargetRollbackVersion: candidate ?? string.Empty,
                    CurrentAcceptedStateFormat: hostEnvelope.AcceptedStateFormat,
                    ActiveEnvelope: dbState.RecordedEnvelope));

            if (!rollbackReadability.IsCompatible)
            {
                throw new InvalidOperationException($"{rollbackReadability.Code}: {rollbackReadability.Reason}");
            }
        }
    }
}
