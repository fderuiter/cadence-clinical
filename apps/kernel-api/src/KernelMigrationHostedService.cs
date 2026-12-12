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

namespace Cadence.Kernel.Host;

/// <summary>
/// Applies the kernel migrations, then each registered module's (<see cref="ModuleMigrationRegistration"/>, in
/// registration order), before the host serves traffic when <c>Database:MigrateOnStartup</c> or
/// <c>Database:MigrateOnly</c> is set, like every other service (<see cref="CadenceMigrationOptions"/>). Only for stacks
/// whose connection string is the schema owner (local development, a deployment job): a host that connects as the
/// application role leaves both settings off and has its migrations applied separately (ADR-2250).
/// Enforces startup destructive-reset refusal (<c>CORE-FEAT-752</c>) and version-overlap compatibility envelope
/// verification (<c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>) prior to applying migrations.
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
        EnsureReleaseCompatibilityEnvelope(configuration, envelopeValidator);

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

    internal static void EnsureReleaseCompatibilityEnvelope(
        IConfiguration configuration,
        IVersionOverlapEnvelopeValidator validator)
    {
        string? predecessor = configuration["RELEASE_PREDECESSOR_VERSION"] ?? configuration["Release:PredecessorVersion"];
        string? candidate = configuration["RELEASE_CURRENT_VERSION"] ?? configuration["Release:CurrentVersion"];
        string? minReader = configuration["RELEASE_MIN_COMPATIBLE_READER_VERSION"] ?? configuration["Release:MinCompatibleReaderVersion"];
        string? maxWriter = configuration["RELEASE_MAX_WRITER_VERSION"] ?? configuration["Release:MaxWriterVersion"];
        string? stateFormat = configuration["RELEASE_ACCEPTED_STATE_FORMAT"] ?? configuration["Release:AcceptedStateFormat"];

        if (string.IsNullOrWhiteSpace(predecessor)
            && string.IsNullOrWhiteSpace(candidate)
            && string.IsNullOrWhiteSpace(minReader)
            && string.IsNullOrWhiteSpace(maxWriter))
        {
            return;
        }

        var envelope = new VersionCompatibilityEnvelope(
            MinCompatibleReaderVersion: minReader ?? string.Empty,
            MaxWriterVersion: maxWriter ?? string.Empty,
            AcceptedStateFormat: stateFormat ?? "kernel-v1");

        CompatibilityValidationResult overlap = validator.ValidateOverlap(new OverlapValidationRequest(
            PredecessorVersion: predecessor ?? candidate ?? string.Empty,
            CandidateVersion: candidate ?? string.Empty,
            Envelope: envelope,
            ActiveStateFormat: stateFormat ?? "kernel-v1"));

        if (!overlap.IsCompatible)
        {
            throw new InvalidOperationException($"{overlap.Code}: {overlap.Reason}");
        }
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

    /// <summary>Registers the service when the configuration asks for migrations; does nothing otherwise.</summary>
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
    }

    [LoggerMessage(EventId = 2540, Level = LogLevel.Information, Message = "Applying the kernel migrations")]
    private static partial void LogApplying(ILogger logger);

    [LoggerMessage(EventId = 2549, Level = LogLevel.Information, Message = "Applying the {Module} module migrations to schema {Schema}")]
    private static partial void LogApplyingModule(ILogger logger, string module, string schema);

    [LoggerMessage(EventId = 2541, Level = LogLevel.Information, Message = "The kernel and module migrations are up to date; stopping because Database:MigrateOnly is set")]
    private static partial void LogMigrateOnlyComplete(ILogger logger);
}
