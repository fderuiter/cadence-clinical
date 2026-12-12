using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Database;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Runtime;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Npgsql;

namespace Cadence.Kernel.Host;

/// <summary>
/// Applies the kernel migrations, then each registered module's (<see cref="ModuleMigrationRegistration"/>, in
/// registration order), before the host serves traffic when <c>Database:MigrateOnStartup</c> or
/// <c>Database:MigrateOnly</c> is set, like every other service (<see cref="CadenceMigrationOptions"/>). Only for stacks
/// whose connection string is the schema owner (local development, a deployment job): a host that connects as the
/// application role leaves both settings off and has its migrations applied separately (ADR-2250).
/// Enforces startup destructive-reset refusal (<c>CORE-FEAT-752</c>) and database-backed version-overlap compatibility
/// envelope verification (<c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>) on every host startup.
/// </summary>
internal sealed partial class KernelMigrationHostedService(
    string connectionString,
    CadenceMigrationOptions options,
    IConfiguration configuration,
    IVersionOverlapEnvelopeValidator envelopeValidator,
    IEnumerable<ModuleMigrationRegistration> modules,
    IHostApplicationLifetime lifetime,
    ILogger<KernelMigrationHostedService> logger) : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        EnsureNoRoutineDestructiveResetRequested(configuration);
        await EnsureReleaseCompatibilityEnvelopeAsync(connectionString, configuration, envelopeValidator, cancellationToken)
            .ConfigureAwait(false);

        LogApplying(logger);
        await KernelDatabase.MigrateAsync(connectionString, cancellationToken).ConfigureAwait(false);
        foreach (var module in modules)
        {
            LogApplyingModule(logger, module.Module, module.Schema);
            await module.MigrateAsync(connectionString, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static void EnsureNoRoutineDestructiveResetRequested(IConfiguration configuration)
    {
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

    internal static async Task EnsureReleaseCompatibilityEnvelopeAsync(
        string connectionString,
        IConfiguration configuration,
        IVersionOverlapEnvelopeValidator validator,
        CancellationToken cancellationToken = default)
    {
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

        (string? dbLastWriterVersion, string? dbStateFormat) =
            await TryReadActiveReleaseStateAsync(connectionString, configuration, cancellationToken).ConfigureAwait(false);

        string effectivePredecessor = dbLastWriterVersion ?? configuredPredecessor ?? string.Empty;
        string effectiveActiveStateFormat = dbStateFormat ?? acceptedFormat ?? "kernel-v1";

        var envelope = new VersionCompatibilityEnvelope(
            MinCompatibleReaderVersion: minReader ?? string.Empty,
            MaxWriterVersion: maxWriter ?? string.Empty,
            AcceptedStateFormat: acceptedFormat ?? "kernel-v1");

        CompatibilityValidationResult overlap = validator.ValidateOverlap(new OverlapValidationRequest(
            PredecessorVersion: effectivePredecessor,
            CandidateVersion: candidate ?? string.Empty,
            Envelope: envelope,
            ActiveStateFormat: effectiveActiveStateFormat));

        if (!overlap.IsCompatible)
        {
            throw new InvalidOperationException($"{overlap.Code}: {overlap.Reason}");
        }
    }

    internal static async Task<(string? LastWriterVersion, string? StateFormat)> TryReadActiveReleaseStateAsync(
        string connectionString,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return (null, null);
        }

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            (string? directWriter, string? directFormat, DateTimeOffset? _) =
                await QueryLatestPromotionOnConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
            if (directWriter is not null || directFormat is not null)
            {
                return (directWriter, directFormat);
            }

            // Under forced Tenant RLS (app role), set app.current_tenant_id across configured or registered tenants.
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

            string? bestWriter = null;
            string? bestFormat = null;
            DateTimeOffset bestTimestamp = DateTimeOffset.MinValue;
            foreach (string tid in tenantIds)
            {
                await using (var setCmd = new NpgsqlCommand("SELECT pg_catalog.set_config('cadence.tenant_id', @tid, false);", connection))
                {
                    setCmd.Parameters.AddWithValue("tid", tid);
                    await setCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                (string? writer, string? format, DateTimeOffset? recordedAt) =
                    await QueryLatestPromotionOnConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
                if ((writer is not null || format is not null) && (recordedAt ?? DateTimeOffset.MinValue) >= bestTimestamp)
                {
                    bestWriter = writer;
                    bestFormat = format;
                    bestTimestamp = recordedAt ?? DateTimeOffset.MinValue;
                }
            }

            return (bestWriter, bestFormat);
        }
        catch (PostgresException ex) when (string.Equals(ex.SqlState, "42P01", StringComparison.Ordinal))
        {
            // Table not yet created (initial bootstrap before first migration).
            return (null, null);
        }
    }

    private static async Task<(string? LastWriterVersion, string? StateFormat, DateTimeOffset? RecordedAtUtc)> QueryLatestPromotionOnConnectionAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            SELECT release_tag, accepted_state_format, recorded_at_utc
            FROM kernel.release_promotions
            WHERE status = 'Promoted'
            ORDER BY recorded_at_utc DESC
            LIMIT 1;
            """,
            connection);
        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            string? lastWriter = await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false)
                ? null
                : reader.GetString(0);
            string? stateFormat = await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false)
                ? null
                : reader.GetString(1);
            DateTimeOffset? recordedAt = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false)
                ? null
                : await reader.GetFieldValueAsync<DateTimeOffset>(2, cancellationToken).ConfigureAwait(false);
            return (lastWriter, stateFormat, recordedAt);
        }

        return (null, null, null);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        if (options.MigrateOnly)
        {
            LogMigrateOnlyComplete(logger);
            lifetime.StopApplication();
        }

        return Task.CompletedTask;
    }

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Registers the startup destructive-reset and compatibility-envelope guard on every host, plus the migration
    /// service when <c>Database:MigrateOnStartup</c> or <c>Database:MigrateOnly</c> is set.
    /// </summary>
    public static void Register(IServiceCollection services, IConfiguration configuration, string connectionString)
    {
        EnsureNoRoutineDestructiveResetRequested(configuration);

        var options = configuration.GetSection(CadenceMigrationOptions.SectionName).Get<CadenceMigrationOptions>()
            ?? new CadenceMigrationOptions();
        if (options.MigrateOnStartup || options.MigrateOnly)
        {
            services.AddHostedService(sp => new KernelMigrationHostedService(
                connectionString,
                options,
                configuration,
                sp.GetService<IVersionOverlapEnvelopeValidator>() ?? VersionOverlapEnvelopeValidator.Instance,
                sp.GetServices<ModuleMigrationRegistration>(),
                sp.GetRequiredService<IHostApplicationLifetime>(),
                sp.GetRequiredService<ILogger<KernelMigrationHostedService>>()));
        }
        else
        {
            services.AddHostedService(sp => new KernelRuntimeStartupGuardHostedService(
                connectionString,
                configuration,
                sp.GetService<IVersionOverlapEnvelopeValidator>() ?? VersionOverlapEnvelopeValidator.Instance));
        }
    }

    [LoggerMessage(EventId = 2540, Level = LogLevel.Information, Message = "Applying the kernel migrations")]
    private static partial void LogApplying(ILogger logger);

    [LoggerMessage(EventId = 2549, Level = LogLevel.Information, Message = "Applying the {Module} module migrations to schema {Schema}")]
    private static partial void LogApplyingModule(ILogger logger, string module, string schema);

    [LoggerMessage(EventId = 2541, Level = LogLevel.Information, Message = "The kernel and module migrations are up to date; stopping because Database:MigrateOnly is set")]
    private static partial void LogMigrateOnlyComplete(ILogger logger);
}

/// <summary>
/// Always-on startup guard verifying destructive-reset refusal and database-backed compatibility envelope alignment
/// even on production hosts that do not run migrations on startup (<c>CORE-FEAT-752</c>, <c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>).
/// </summary>
internal sealed class KernelRuntimeStartupGuardHostedService(
    string connectionString,
    IConfiguration configuration,
    IVersionOverlapEnvelopeValidator envelopeValidator) : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        KernelMigrationHostedService.EnsureNoRoutineDestructiveResetRequested(configuration);
        await KernelMigrationHostedService.EnsureReleaseCompatibilityEnvelopeAsync(
            connectionString,
            configuration,
            envelopeValidator,
            cancellationToken).ConfigureAwait(false);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
