using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Governance;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cadence.Database.Signatures;

/// <summary>
/// Configuration options for <see cref="PostgresSigTokenUseStore{TContext}"/> retention and background pruning
/// (<c>PLAT-FEAT-703</c> Req 8).
/// </summary>
public sealed class SigTokenRetentionOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Cadence:SignatureTokens";

    /// <summary>Environment variable configuring the minimum audit-retention floor in days for consumed signature tokens.</summary>
    public const string AuditRetentionFloorDaysEnvironmentVariable = "CADENCE_SIG_TOKEN_AUDIT_RETENTION_FLOOR_DAYS";

    /// <summary>
    /// Minimum retention floor for consumed signature token rows (<c>Audit retention &gt;= subject record retention</c>).
    /// When set, rows consumed more recently than <c>now - AuditRetentionFloor</c> are never pruned even after their
    /// short replay window (<c>RetainUntil</c>) expires.
    /// </summary>
    public TimeSpan? AuditRetentionFloor { get; set; }

    /// <summary>Interval between background prune passes (defaults to 1 hour).</summary>
    public TimeSpan PruneInterval { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>
/// Exposes whether durable signature-token pruning is enabled. Pruning requires an <see cref="ILegalHoldGuard"/>
/// (and an <see cref="ITenantDirectory"/> for background sweeps) so expired rows are never physically deleted
/// without confirming no active legal hold covers <see cref="ConsumedSignatureToken"/> (<c>PLAT-FEAT-703</c> Req 8).
/// </summary>
public interface ISigTokenPruneStatus
{
    /// <summary><c>true</c> when an <see cref="ILegalHoldGuard"/> is configured for hold-checked pruning.</summary>
    bool HasLegalHoldGuard { get; }

    /// <summary><c>true</c> when an <see cref="ITenantDirectory"/> is configured for cross-tenant pruning.</summary>
    bool HasTenantDirectory { get; }

    /// <summary><c>true</c> when background pruning has both <see cref="ILegalHoldGuard"/> and <see cref="ITenantDirectory"/>.</summary>
    bool IsBackgroundPruningEnabled { get; }
}

/// <summary>
/// Periodic background pruner for <see cref="PostgresSigTokenUseStore{TContext}"/>, keeping cross-tenant legal-hold
/// evaluation and retention-floor pruning off the hot electronic-signature consumption path.
/// </summary>
internal sealed partial class SigTokenPruneBackgroundService<TContext>(
    ISigTokenUseStore store,
    IOptions<SigTokenRetentionOptions> options,
    ILogger<SigTokenPruneBackgroundService<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (store is not PostgresSigTokenUseStore<TContext> durableStore)
        {
            return;
        }

        if (!durableStore.IsBackgroundPruningEnabled)
        {
            LogPruneDisabledFailClosed(
                logger,
                typeof(TContext).Name,
                durableStore.HasLegalHoldGuard,
                durableStore.HasTenantDirectory);
            return;
        }

        TimeSpan interval = options.Value.PruneInterval > TimeSpan.Zero
            ? options.Value.PruneInterval
            : TimeSpan.FromHours(1);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
                await durableStore.PruneExpiredTokensAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogPruneFailed(logger, typeof(TContext).Name, ex);
            }
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Background prune of consumed signature tokens for {ContextName} is disabled (fail-closed): HasLegalHoldGuard={HasLegalHoldGuard}, HasTenantDirectory={HasTenantDirectory}.")]
    private static partial void LogPruneDisabledFailClosed(
        ILogger logger,
        string contextName,
        bool hasLegalHoldGuard,
        bool hasTenantDirectory);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Background prune of consumed signature tokens for {ContextName} failed; will retry on next interval.")]
    private static partial void LogPruneFailed(ILogger logger, string contextName, Exception exception);
}

/// <summary>Registration of the durable e-signature single-use store.</summary>
public static class SigTokenUseStoreServiceCollectionExtensions
{
    /// <summary>
    /// Replaces the process-local <see cref="ReplayCache"/> that <c>AddCadenceSecurity</c> registers with
    /// <see cref="PostgresSigTokenUseStore{TContext}"/>, binds <see cref="SigTokenRetentionOptions"/> from
    /// configuration, and registers background hold-checked pruning so a signature token is single use across every
    /// instance and restart of this host (ADR-2515, #5434, <c>PLAT-FEAT-703</c> Req 8).
    /// </summary>
    public static IServiceCollection AddCadenceDurableSigTokenStore<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IClock>(SystemClock.Instance);
        services.AddOptions<SigTokenRetentionOptions>()
            .Configure<IServiceProvider>((opts, sp) =>
            {
                IConfiguration? cfg = sp.GetService<IConfiguration>();
                if (cfg is null)
                {
                    return;
                }

                cfg.GetSection(SigTokenRetentionOptions.SectionName).Bind(opts);
                string? floorDaysRaw = cfg[SigTokenRetentionOptions.AuditRetentionFloorDaysEnvironmentVariable];
                if (opts.AuditRetentionFloor is null
                    && !string.IsNullOrWhiteSpace(floorDaysRaw)
                    && double.TryParse(floorDaysRaw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double floorDays)
                    && floorDays > 0)
                {
                    opts.AuditRetentionFloor = TimeSpan.FromDays(floorDays);
                }
            });
        services.RemoveAll<ISigTokenUseStore>();
        services.AddSingleton<ISigTokenUseStore, PostgresSigTokenUseStore<TContext>>();
        services.AddHostedService<SigTokenPruneBackgroundService<TContext>>();
        return services;
    }
}
