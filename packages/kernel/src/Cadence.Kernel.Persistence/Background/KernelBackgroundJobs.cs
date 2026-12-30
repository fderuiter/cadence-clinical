using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Diagnostics;
using Cadence.Kernel.Persistence.Audit;
using Cadence.Kernel.Persistence.Lineage;
using Cadence.Kernel.Persistence.Notifications;
using Cadence.Kernel.Persistence.Outbox;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cadence.Kernel.Persistence.Background;

/// <summary>Schedules for the kernel's background jobs.</summary>
public sealed class KernelBackgroundOptions
{
    /// <summary>How long the relay waits after a pass in which no tenant filled its batch.</summary>
    public TimeSpan RelayInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Messages claimed per tenant in one relay pass, so a busy tenant cannot starve the others.</summary>
    public int RelayBatchSize { get; set; } = 100;

    /// <summary>How often every tenant's audit chain is verified and sealed.</summary>
    public TimeSpan SealInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How often every tenant's lineage is checked for derived objects without inputs (K-LIN-1).</summary>
    public TimeSpan LineageCheckInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How long the activity projector waits after a pass that found nothing new (ADR-2485).</summary>
    public TimeSpan ActivityInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Events projected per tenant in one activity pass.</summary>
    public int ActivityBatchSize { get; set; } = 200;

    /// <summary>
    /// How far before the newest projected event the projector looks again, so events whose transactions committed
    /// out of order are still picked up; already-projected events are skipped.
    /// </summary>
    public TimeSpan ActivityLookBack { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How long the deferred notification dispatcher waits after a pass with no remaining backlog.</summary>
    public TimeSpan NotificationDispatchInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Eligible notification deliveries claimed per tenant in one dispatch pass.</summary>
    public int NotificationDispatchBatchSize { get; set; } = 100;
}

/// <summary>
/// Runs <see cref="KernelOutboxRelay"/> continuously on the replica that holds its leader lock: back to back while there
/// is a backlog, then on an interval.
/// </summary>
internal sealed partial class KernelOutboxRelayService(
    KernelOutboxRelay relay,
    KernelLeaderLock leader,
    KernelBackgroundOptions options,
    ILogger<KernelOutboxRelayService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var backlog = false;
            using System.Diagnostics.Activity? activity = KernelTelemetryDiagnostics.ActivitySource.StartActivity(
                "kernel.background.outbox-relay",
                ActivityKind.Internal);
            activity?.SetTag("cadence.background.job", "outbox-relay");
            try
            {
                await leader.TryRunAsync(
                    "outbox-relay",
                    async ct => backlog = (await relay.RelayBatchAsync(options.RelayBatchSize, ct).ConfigureAwait(false)).MoreDue,
                    stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Host shutdown.
                break;
            }
            catch (Exception ex)
            {
                string errorSummary = KernelTelemetryDiagnostics.SanitizeErrorSummary(ex, 512);
                activity?.SetTag("error.type", ex.GetType().Name);
                activity?.SetStatus(ActivityStatusCode.Error, errorSummary);
                LogPassFailed(logger, errorSummary);
                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }

            if (!backlog)
            {
                await Delay(options.RelayInterval, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    internal static async Task Delay(TimeSpan interval, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Kernel outbox relay pass failed; retrying after the relay interval. Error: {ErrorSummary}")]
    private static partial void LogPassFailed(ILogger logger, string errorSummary);
}

/// <summary>Runs <see cref="KernelAuditChainSealer.SealAllAsync"/> on <see cref="KernelBackgroundOptions.SealInterval"/>.</summary>
internal sealed partial class KernelAuditSealingService(
    KernelAuditChainSealer sealer,
    KernelLeaderLock leader,
    KernelBackgroundOptions options,
    ILogger<KernelAuditSealingService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            using System.Diagnostics.Activity? activity = KernelTelemetryDiagnostics.ActivitySource.StartActivity(
                "kernel.background.audit-sealing",
                ActivityKind.Internal);
            activity?.SetTag("cadence.background.job", "audit-sealing");
            try
            {
                await leader.TryRunAsync("audit-sealing", sealer.SealAllAsync, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Host shutdown.
                break;
            }
            catch (Exception ex)
            {
                string errorSummary = KernelTelemetryDiagnostics.SanitizeErrorSummary(ex, 512);
                activity?.SetTag("error.type", ex.GetType().Name);
                activity?.SetStatus(ActivityStatusCode.Error, errorSummary);
                LogPassFailed(logger, errorSummary);
                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }

            await KernelOutboxRelayService.Delay(options.SealInterval, stoppingToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Kernel audit sealing pass failed; retrying after the seal interval. Error: {ErrorSummary}")]
    private static partial void LogPassFailed(ILogger logger, string errorSummary);
}

/// <summary>Runs <see cref="KernelLineageOrphanCheck.CheckAllAsync"/> on <see cref="KernelBackgroundOptions.LineageCheckInterval"/>.</summary>
internal sealed partial class KernelLineageCheckService(
    KernelLineageOrphanCheck check,
    KernelLeaderLock leader,
    KernelBackgroundOptions options,
    ILogger<KernelLineageCheckService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            using System.Diagnostics.Activity? activity = KernelTelemetryDiagnostics.ActivitySource.StartActivity(
                "kernel.background.lineage-check",
                ActivityKind.Internal);
            activity?.SetTag("cadence.background.job", "lineage-check");
            try
            {
                await leader.TryRunAsync("lineage-check", check.CheckAllAsync, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Host shutdown.
                break;
            }
            catch (Exception ex)
            {
                string errorSummary = KernelTelemetryDiagnostics.SanitizeErrorSummary(ex, 512);
                activity?.SetTag("error.type", ex.GetType().Name);
                activity?.SetStatus(ActivityStatusCode.Error, errorSummary);
                LogPassFailed(logger, errorSummary);
                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }

            await KernelOutboxRelayService.Delay(options.LineageCheckInterval, stoppingToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Kernel lineage check pass failed; retrying after the check interval. Error: {ErrorSummary}")]
    private static partial void LogPassFailed(ILogger logger, string errorSummary);
}

/// <summary>
/// Runs <see cref="KernelNotificationDispatcher"/> continuously on the replica that holds its leader lock:
/// back to back while there is a due backlog, then on <see cref="KernelBackgroundOptions.NotificationDispatchInterval"/>
/// (<c>WORK-FEAT-776</c>).
/// </summary>
internal sealed partial class KernelNotificationDispatchService(
    KernelNotificationDispatcher dispatcher,
    KernelLeaderLock leader,
    KernelBackgroundOptions options,
    ILogger<KernelNotificationDispatchService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var backlog = false;
            using System.Diagnostics.Activity? activity = KernelTelemetryDiagnostics.ActivitySource.StartActivity(
                "kernel.background.notification-dispatch",
                ActivityKind.Internal);
            activity?.SetTag("cadence.background.job", "notification-dispatch");
            try
            {
                await leader.TryRunAsync(
                    "notification-dispatch",
                    async ct => backlog = (await dispatcher.DispatchBatchAsync(options.NotificationDispatchBatchSize, ct).ConfigureAwait(false)).MoreDue,
                    stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Host shutdown.
                break;
            }
            catch (Exception ex)
            {
                string errorSummary = KernelTelemetryDiagnostics.SanitizeErrorSummary(ex, 512);
                activity?.SetTag("error.type", ex.GetType().Name);
                activity?.SetStatus(ActivityStatusCode.Error, errorSummary);
                LogPassFailed(logger, errorSummary);
                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }

            if (!backlog)
            {
                await KernelOutboxRelayService.Delay(options.NotificationDispatchInterval, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Kernel notification dispatch pass failed; retrying after the dispatch interval. Error: {ErrorSummary}")]
    private static partial void LogPassFailed(ILogger logger, string errorSummary);
}
