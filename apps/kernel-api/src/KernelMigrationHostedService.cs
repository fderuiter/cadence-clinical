using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Database;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Runtime;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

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
    IRuntimeReleaseStateReader releaseStateReader,
    IEnumerable<ModuleMigrationRegistration> modules,
    IHostApplicationLifetime lifetime,
    ILogger<KernelMigrationHostedService> logger) : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        EnsureNoRoutineDestructiveResetRequested(configuration);
        await KernelRuntimeStartupGuard.EnsureReleaseCompatibilityEnvelopeAsync(
            configuration,
            envelopeValidator,
            releaseStateReader,
            cancellationToken).ConfigureAwait(false);

        LogApplying(logger);
        await KernelDatabase.MigrateAsync(connectionString, cancellationToken).ConfigureAwait(false);
        foreach (var module in modules)
        {
            LogApplyingModule(logger, module.Module, module.Schema);
            await module.MigrateAsync(connectionString, cancellationToken).ConfigureAwait(false);
        }

        LogInstallingFencingTriggers(logger);
        await MultiSchemaRecoveryFencingSql.EnsureInstalledAsync(connectionString, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        FencingTriggerVerificationResult fencing = await MultiSchemaRecoveryFencingSql
            .VerifyInstalledAsync(connectionString, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (!fencing.AllPresentTablesFenced)
        {
            throw new InvalidOperationException(
                $"Post-migration KF001 write-authority fencing trigger verification failed; missing triggers on: {string.Join(", ", fencing.MissingTables)}.");
        }

        LogVerifiedFencingTriggers(logger, fencing.FencedTables.Count);
    }

    internal static void EnsureNoRoutineDestructiveResetRequested(IConfiguration configuration) =>
        KernelRuntimeStartupGuard.EnsureNoRoutineDestructiveResetRequested(configuration);

    internal static Task EnsureReleaseCompatibilityEnvelopeAsync(
        string connectionString,
        IConfiguration configuration,
        IVersionOverlapEnvelopeValidator validator,
        CancellationToken cancellationToken = default) =>
        KernelRuntimeStartupGuard.EnsureReleaseCompatibilityEnvelopeAsync(
            configuration,
            validator,
            new PostgresRuntimeReleaseStateReader(connectionString, configuration),
            cancellationToken);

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
        services.TryAddSingleton<IRuntimeReleaseStateReader>(
            _ => new PostgresRuntimeReleaseStateReader(connectionString, configuration));

        var options = configuration.GetSection(CadenceMigrationOptions.SectionName).Get<CadenceMigrationOptions>()
            ?? new CadenceMigrationOptions();
        if (options.MigrateOnStartup || options.MigrateOnly)
        {
            services.AddHostedService(sp => new KernelMigrationHostedService(
                connectionString,
                options,
                configuration,
                sp.GetService<IVersionOverlapEnvelopeValidator>() ?? VersionOverlapEnvelopeValidator.Instance,
                sp.GetRequiredService<IRuntimeReleaseStateReader>(),
                sp.GetServices<ModuleMigrationRegistration>(),
                sp.GetRequiredService<IHostApplicationLifetime>(),
                sp.GetRequiredService<ILogger<KernelMigrationHostedService>>()));
        }
        else
        {
            services.AddHostedService(sp => new KernelRuntimeStartupGuardHostedService(
                configuration,
                sp.GetService<IVersionOverlapEnvelopeValidator>() ?? VersionOverlapEnvelopeValidator.Instance,
                sp.GetRequiredService<IRuntimeReleaseStateReader>()));
        }
    }

    [LoggerMessage(EventId = 2540, Level = LogLevel.Information, Message = "Applying the kernel migrations")]
    private static partial void LogApplying(ILogger logger);

    [LoggerMessage(EventId = 2549, Level = LogLevel.Information, Message = "Applying the {Module} module migrations to schema {Schema}")]
    private static partial void LogApplyingModule(ILogger logger, string module, string schema);

    [LoggerMessage(EventId = 2550, Level = LogLevel.Information, Message = "Ensuring KF001 multi-schema write-authority fencing triggers are installed across governed tables")]
    private static partial void LogInstallingFencingTriggers(ILogger logger);

    [LoggerMessage(EventId = 2551, Level = LogLevel.Information, Message = "Verified KF001 write-authority fencing triggers on {FencedTableCount} present governed table(s)")]
    private static partial void LogVerifiedFencingTriggers(ILogger logger, int fencedTableCount);

    [LoggerMessage(EventId = 2541, Level = LogLevel.Information, Message = "The kernel and module migrations are up to date; stopping because Database:MigrateOnly is set")]
    private static partial void LogMigrateOnlyComplete(ILogger logger);
}

/// <summary>
/// Always-on startup guard verifying destructive-reset refusal and database-backed compatibility envelope alignment
/// even on production hosts that do not run migrations on startup (<c>CORE-FEAT-752</c>, <c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>).
/// </summary>
internal sealed class KernelRuntimeStartupGuardHostedService(
    IConfiguration configuration,
    IVersionOverlapEnvelopeValidator envelopeValidator,
    IRuntimeReleaseStateReader releaseStateReader) : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        KernelRuntimeStartupGuard.EnsureNoRoutineDestructiveResetRequested(configuration);
        await KernelRuntimeStartupGuard.EnsureReleaseCompatibilityEnvelopeAsync(
            configuration,
            envelopeValidator,
            releaseStateReader,
            cancellationToken).ConfigureAwait(false);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
