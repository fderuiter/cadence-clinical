using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Infrastructure.Persistence;
using Cadence.Apps.Etmf.Services;
using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cadence.Apps.Etmf.Workers;

/// <summary>
/// Background worker that drains pending eTMF completeness webhook records from
/// <see cref="EtmfDbContext.TransactionalOutbox"/> with bounded exponential backoff.
/// </summary>
/// <remarks>
/// Row-level security shows a connection only its bound tenant's rows, and a background worker has no request to
/// bind one. Each pass therefore asks <c>etmf.pending_completeness_tenant_ids()</c> which tenants have work, then
/// drains each in a scope bound to it. One tenant's failure does not stop the others.
/// </remarks>
public sealed class EtmfCompletenessOutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    ILogger<EtmfCompletenessOutboxDispatcher> logger) : BackgroundService
{
    private const string PendingTenantsSql = "SELECT \"etmf\".\"pending_completeness_tenant_ids\"() AS \"Value\"";

    private static readonly TimeSpan BasePollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxBackoffInterval = TimeSpan.FromSeconds(60);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int consecutiveFailures = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchPendingAsync(stoppingToken).ConfigureAwait(false);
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

    private async Task DispatchPendingAsync(CancellationToken stoppingToken)
    {
        List<Guid>? tenantIds = null;
        await using (AsyncServiceScope discovery = scopeFactory.CreateAsyncScope())
        {
            var dbContext = discovery.ServiceProvider.GetRequiredService<EtmfDbContext>();
            if (dbContext.Database.IsNpgsql())
            {
                using (discovery.ServiceProvider.GetRequiredService<ITenantScope>().Suppress())
                {
                    tenantIds = await dbContext.Database
                        .SqlQueryRaw<Guid>(PendingTenantsSql)
                        .ToListAsync(stoppingToken)
                        .ConfigureAwait(false);
                }
            }
        }

        if (tenantIds is null)
        {
            // The in-memory provider of unit-test hosts has neither row-level security nor the directory function.
            await DispatchTenantAsync(tenantId: null, stoppingToken).ConfigureAwait(false);
            return;
        }

        List<Exception> failures = [];
        foreach (Guid tenantId in tenantIds)
        {
            try
            {
                await DispatchTenantAsync(tenantId, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                failures.Add(ex);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException(
                $"eTMF completeness outbox dispatch failed for {failures.Count} of {tenantIds.Count} tenants.",
                failures);
        }
    }

    private async Task DispatchTenantAsync(Guid? tenantId, CancellationToken stoppingToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        using IDisposable? bound = tenantId is { } id
            ? scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(id)
            : null;
        await scope.ServiceProvider.GetRequiredService<IEtmfCompletenessWebhookPublisher>()
            .DispatchPendingOutboxMessagesAsync(scope.ServiceProvider.GetRequiredService<EtmfDbContext>(), stoppingToken)
            .ConfigureAwait(false);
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
