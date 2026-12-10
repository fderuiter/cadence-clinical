using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Infrastructure.Persistence;
using Cadence.Apps.Etmf.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cadence.Apps.Etmf.Workers;

/// <summary>
/// Background worker that drains pending eTMF completeness webhook records from
/// <see cref="EtmfDbContext.TransactionalOutbox"/> with bounded exponential backoff.
/// </summary>
public sealed class EtmfCompletenessOutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    ILogger<EtmfCompletenessOutboxDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan BasePollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxBackoffInterval = TimeSpan.FromSeconds(60);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int consecutiveFailures = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using IServiceScope scope = scopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
                var publisher = scope.ServiceProvider.GetRequiredService<IEtmfCompletenessWebhookPublisher>();
                await publisher.DispatchPendingOutboxMessagesAsync(dbContext, stoppingToken).ConfigureAwait(false);
                consecutiveFailures = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                consecutiveFailures++;
                logger.LogWarning(
                    ex,
                    "eTMF completeness outbox dispatch cycle failed (attempt {Attempt}); backing off.",
                    consecutiveFailures);
            }

            TimeSpan delay = ComputeDelay(consecutiveFailures);
            try
            {
                await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    internal static TimeSpan ComputeDelay(int consecutiveFailures)
    {
        if (consecutiveFailures <= 0)
        {
            return BasePollInterval;
        }

        int shift = Math.Min(consecutiveFailures, 4);
        double seconds = BasePollInterval.TotalSeconds * (1 << shift);
        return TimeSpan.FromSeconds(Math.Min(seconds, MaxBackoffInterval.TotalSeconds));
    }
}
