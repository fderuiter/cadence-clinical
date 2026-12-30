using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Diagnostics;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Cadence.Kernel.Persistence.Notifications;

/// <summary>Outcome summary of one deferred notification dispatch pass across all tenants.</summary>
internal sealed record NotificationDispatchBatchResult(int Delivered, int Retried, int FailedTerminal, bool MoreDue)
{
    public int Claimed => Delivered + Retried + FailedTerminal;
}

/// <summary>
/// Default <see cref="INotificationChannelDispatcher"/> implementation. Succeeds for <see cref="NotificationChannelKind.InProcess"/>
/// handoffs and fails closed with a sanitized transient error for external channels until a host-specific transport is registered.
/// </summary>
internal sealed class DefaultNotificationChannelDispatcher : INotificationChannelDispatcher
{
    public Task<NotificationDispatchResult> DispatchAsync(
        EligibleNotificationDelivery delivery,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        return delivery.ChannelKind switch
        {
            NotificationChannelKind.InProcess => Task.FromResult(NotificationDispatchResult.Delivered()),
            _ => Task.FromResult(NotificationDispatchResult.TransientFailure(
                $"No external transport adapter configured for channel '{delivery.ChannelKind}'.")),
        };
    }
}

/// <summary>
/// Background dispatcher for <c>kernel.eligible_notification_deliveries</c> (<c>WORK-FEAT-776</c>).
/// Claims due rows per tenant with <c>FOR UPDATE SKIP LOCKED</c>, dispatches each recipient independently via
/// <see cref="INotificationChannelDispatcher"/>, applies exponential backoff on transient failures using
/// <see cref="IClock"/>, and records terminal <see cref="NotificationDeliveryStatus.FailedTerminal"/> once
/// <c>max_attempts</c> is exhausted.
/// </summary>
internal sealed partial class KernelNotificationDispatcher(
    KernelTenantDbContextFactory contextFactory,
    INotificationChannelDispatcher channelDispatcher,
    IClock clock,
    ILogger<KernelNotificationDispatcher> logger)
{
    /// <summary>Maximum exponential backoff between retries of a single recipient delivery.</summary>
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromHours(1);

    /// <summary>Lease duration for a claimed delivery row before another worker may reclaim it.</summary>
    public static readonly TimeSpan ClaimLeaseDuration = TimeSpan.FromMinutes(5);

    private const int MaxErrorLength = 2000;
    private readonly string _workerId = $"kernel-notification-dispatcher:{Environment.MachineName}:{Guid.CreateVersion7():N}";

    /// <summary>Claims and dispatches up to <paramref name="batchSize"/> due deliveries per tenant.</summary>
    public async Task<NotificationDispatchBatchResult> DispatchBatchAsync(
        int batchSize,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        int delivered = 0, retried = 0, failedTerminal = 0;
        var moreDue = false;
        foreach (var tenant in await contextFactory.ListTenantsAsync(cancellationToken).ConfigureAwait(false))
        {
            var result = await DispatchTenantAsync(tenant, batchSize, _workerId, cancellationToken).ConfigureAwait(false);
            delivered += result.Delivered;
            retried += result.Retried;
            failedTerminal += result.FailedTerminal;
            moreDue |= result.MoreDue;
        }

        return new NotificationDispatchBatchResult(delivered, retried, failedTerminal, moreDue);
    }

    /// <summary>Claims and dispatches up to <paramref name="batchSize"/> due deliveries for a single tenant.</summary>
    public async Task<NotificationDispatchBatchResult> DispatchTenantAsync(
        TenantId tenant,
        int batchSize,
        string? workerId,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        var effectiveWorkerId = string.IsNullOrWhiteSpace(workerId) ? _workerId : workerId.Trim();
        var claimed = await ClaimDueDeliveriesAsync(tenant, batchSize, effectiveWorkerId, cancellationToken)
            .ConfigureAwait(false);
        if (claimed.Count == 0)
        {
            return new NotificationDispatchBatchResult(0, 0, 0, MoreDue: false);
        }

        int delivered = 0, retried = 0, failedTerminal = 0;
        foreach (var delivery in claimed)
        {
            var outcome = await DispatchSingleAsync(delivery, effectiveWorkerId, cancellationToken)
                .ConfigureAwait(false);
            switch (outcome)
            {
                case NotificationDeliveryStatus.Delivered:
                    delivered++;
                    break;
                case NotificationDeliveryStatus.RetryScheduled:
                    retried++;
                    break;
                case NotificationDeliveryStatus.FailedTerminal:
                    failedTerminal++;
                    break;
            }
        }

        return new NotificationDispatchBatchResult(
            delivered,
            retried,
            failedTerminal,
            MoreDue: claimed.Count == batchSize);
    }

    /// <summary>
    /// Atomically claims due deliveries for <paramref name="tenant"/> with <c>FOR UPDATE SKIP LOCKED</c> and a bounded
    /// lease so competing workers never double-claim the same delivery row.
    /// </summary>
    internal async Task<IReadOnlyList<EligibleNotificationDelivery>> ClaimDueDeliveriesAsync(
        TenantId tenant,
        int batchSize,
        string workerId,
        CancellationToken cancellationToken)
    {
        var now = KernelTimestamps.ToStoredPrecision(clock.UtcNow);
        var leaseUntil = KernelTimestamps.ToStoredPrecision(now + ClaimLeaseDuration);

        await using var db = contextFactory.Create(tenant);
        using var writes = db.PermitPipelineWrites();
#pragma warning disable RS0030 // Kernel contexts register no retrying execution strategy (KernelDatabase.UseKernelNpgsql).
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
#pragma warning restore RS0030

        var dueRows = await db.EligibleNotificationDeliveries
            .FromSql(
                $"""
                SELECT d.* FROM kernel.eligible_notification_deliveries d
                WHERE d.tenant_id = {tenant.Value}
                  AND (
                        (d.status IN ('Pending', 'RetryScheduled')
                         AND (d.next_attempt_at IS NULL OR d.next_attempt_at <= {now}))
                     OR (d.status = 'Claimed'
                         AND d.claimed_until IS NOT NULL
                         AND d.claimed_until <= {now})
                  )
                ORDER BY COALESCE(d.next_attempt_at, d.eligible_at), d.delivery_id
                LIMIT {batchSize}
                FOR UPDATE OF d SKIP LOCKED
                """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in dueRows)
        {
            row.Status = NotificationDeliveryStatus.Claimed;
            row.ClaimedBy = workerId;
            row.ClaimedUntil = leaseUntil;
        }

        if (dueRows.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return [.. dueRows.Select(KernelEligibleNotificationStore.ToModel)];
    }

    private async Task<NotificationDeliveryStatus> DispatchSingleAsync(
        EligibleNotificationDelivery delivery,
        string workerId,
        CancellationToken cancellationToken)
    {
        using var activity = KernelTelemetryDiagnostics.ActivitySource.StartActivity(
            "kernel.notification.dispatch",
            ActivityKind.Client);
        activity?.SetTag("cadence.tenant_id", delivery.TenantId.ToString());
        activity?.SetTag("cadence.notification.delivery_id", delivery.DeliveryId.ToString("D"));
        activity?.SetTag("cadence.notification.subscription_id", delivery.SubscriptionId.ToString());
        activity?.SetTag("cadence.notification.channel", delivery.ChannelKind.ToString());
        activity?.SetTag("cadence.event.type", delivery.EventType);

        NotificationDispatchResult dispatchResult;
        try
        {
            dispatchResult = await channelDispatcher
                .DispatchAsync(delivery, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var sanitized = KernelTelemetryDiagnostics.SanitizeErrorSummary(ex, MaxErrorLength);
            activity?.SetTag("error.type", ex.GetType().Name);
            activity?.SetStatus(ActivityStatusCode.Error, sanitized);
            dispatchResult = NotificationDispatchResult.TransientFailure(sanitized);
        }

        var now = KernelTimestamps.ToStoredPrecision(clock.UtcNow);
        await using var db = contextFactory.Create(delivery.TenantId);
        using var writes = db.PermitPipelineWrites();

        var record = await db.EligibleNotificationDeliveries
            .SingleOrDefaultAsync(
                d => d.TenantId == delivery.TenantId
                    && d.DeliveryId == delivery.DeliveryId
                    && d.Status == NotificationDeliveryStatus.Claimed
                    && d.ClaimedBy == workerId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return NotificationDeliveryStatus.Claimed;
        }

        record.Attempts++;
        record.ClaimedBy = null;
        record.ClaimedUntil = null;

        if (dispatchResult.Succeeded)
        {
            record.Status = NotificationDeliveryStatus.Delivered;
            record.DeliveredAt = now;
            record.NextAttemptAt = null;
            record.FailedAt = null;
            record.LastError = null;
        }
        else
        {
            var errorSummary = SanitizeMessage(dispatchResult.ErrorSummary);
            record.LastError = errorSummary;
            activity?.SetStatus(ActivityStatusCode.Error, errorSummary);

            var maxAttempts = record.MaxAttempts > 0 ? record.MaxAttempts : 5;
            if (dispatchResult.IsTerminal || record.Attempts >= maxAttempts)
            {
                record.Status = NotificationDeliveryStatus.FailedTerminal;
                record.FailedAt = now;
                record.NextAttemptAt = null;
                LogDeliveryFailedTerminal(
                    logger,
                    record.DeliveryId,
                    record.EventType,
                    record.ChannelKind,
                    record.Attempts,
                    maxAttempts,
                    errorSummary);
            }
            else
            {
                record.Status = NotificationDeliveryStatus.RetryScheduled;
                record.NextAttemptAt = KernelTimestamps.ToStoredPrecision(now + Backoff(record.Attempts));
                LogDeliveryRetryScheduled(
                    logger,
                    record.DeliveryId,
                    record.EventType,
                    record.ChannelKind,
                    record.Attempts,
                    record.NextAttemptAt.Value,
                    errorSummary);
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return record.Status;
    }

    /// <summary>2^attempts seconds, capped at <see cref="MaxBackoff"/>.</summary>
    internal static TimeSpan Backoff(int attempts) =>
        attempts >= 12 ? MaxBackoff : TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempts), MaxBackoff.TotalSeconds));

    private static string SanitizeMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "Notification channel delivery failed.";
        }

        return KernelTelemetryDiagnostics.SanitizeErrorSummary(
            new InvalidOperationException(message),
            MaxErrorLength);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Deferred notification delivery {DeliveryId} ({EventType}, {ChannelKind}) failed on attempt {Attempts}; retry scheduled at {NextAttemptAt}. Error: {ErrorSummary}")]
    private static partial void LogDeliveryRetryScheduled(
        ILogger logger,
        Guid deliveryId,
        string eventType,
        NotificationChannelKind channelKind,
        int attempts,
        DateTimeOffset nextAttemptAt,
        string errorSummary);

    [LoggerMessage(Level = LogLevel.Error, Message = "Deferred notification delivery {DeliveryId} ({EventType}, {ChannelKind}) failed terminally after {Attempts}/{MaxAttempts} attempt(s). Error: {ErrorSummary}")]
    private static partial void LogDeliveryFailedTerminal(
        ILogger logger,
        Guid deliveryId,
        string eventType,
        NotificationChannelKind channelKind,
        int attempts,
        int maxAttempts,
        string errorSummary);
}
