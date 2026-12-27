using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Time;
using Cadence.Products.Allocate.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cadence.Products.Allocate.Unblinding;

/// <summary>
/// Opaque sponsor/medical-monitor unblinding notification payload containing zero treatment-bearing fields.
/// </summary>
public sealed record OpaqueUnblindingNotificationMessage(
    Guid NotificationId,
    Guid UnblindingEventId,
    ClinicalTenantId TenantId,
    ClinicalStudyId StudyKey,
    string OpaqueReference,
    Guid DeliveryOperationId,
    int AttemptNumber,
    DateTimeOffset CommittedAtUtc,
    DateTimeOffset DueByUtc);

/// <summary>
/// Delivery sink for opaque emergency unblinding notifications.
/// </summary>
public interface IAllocateUnblindingNotificationSink
{
    Task DeliverAsync(OpaqueUnblindingNotificationMessage message, CancellationToken cancellationToken = default);
}

/// <summary>
/// Default structured-logging sink emitting opaque unblinding notification telemetry with zero treatment details.
/// </summary>
public sealed class LoggingAllocateUnblindingNotificationSink(
    ILogger<LoggingAllocateUnblindingNotificationSink> logger) : IAllocateUnblindingNotificationSink
{
    private readonly ILogger<LoggingAllocateUnblindingNotificationSink> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Task DeliverAsync(OpaqueUnblindingNotificationMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        _logger.LogInformation(
            "Dispatched opaque emergency unblinding notification {NotificationId} ({OpaqueReference}) for study {StudyKey} with delivery operation {DeliveryOperationId} (attempt {AttemptNumber}, due by {DueByUtc:O}).",
            message.NotificationId,
            message.OpaqueReference,
            message.StudyKey.Value,
            message.DeliveryOperationId,
            message.AttemptNumber,
            message.DueByUtc);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Dispatches pending durable <see cref="AllocateUnblindingNotification"/> records with distinct retry operation IDs
/// and surfaces delivery/SLA failures to oversight.
/// </summary>
public interface IAllocateUnblindingNotificationDispatcher
{
    Task<int> DispatchPendingAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Durable outbox dispatcher for emergency unblinding notifications (60-second SLA).
/// </summary>
public sealed class AllocateUnblindingNotificationDispatcher(
    AllocateDbContext db,
    IAllocateUnblindingNotificationSink sink,
    IGxPClock clock,
    IGxPMerkleAuditService<AllocateDbContext> auditService,
    ILogger<AllocateUnblindingNotificationDispatcher> logger) : IAllocateUnblindingNotificationDispatcher
{
    public const int MaxRetryAttempts = 5;

    private readonly AllocateDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IAllocateUnblindingNotificationSink _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AllocateDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly ILogger<AllocateUnblindingNotificationDispatcher> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public async Task<int> DispatchPendingAsync(CancellationToken cancellationToken = default)
    {
        List<Guid> pendingIds = await _db.UnblindingNotifications
            .AsNoTracking()
            .Where(n => n.Status == AllocateUnblindingNotification.StatusPending)
            .OrderBy(n => n.CommittedAtUtc)
            .Take(50)
            .Select(n => n.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int dispatchedCount = 0;
        foreach (Guid notificationId in pendingIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await TryDispatchOneAsync(notificationId, cancellationToken).ConfigureAwait(false))
            {
                dispatchedCount++;
            }
        }

        return dispatchedCount;
    }

    private async Task<bool> TryDispatchOneAsync(Guid notificationId, CancellationToken cancellationToken)
    {
        AllocateUnblindingNotification? snapshot = await _db.UnblindingNotifications
            .AsNoTracking()
            .FirstOrDefaultAsync(n => n.Id == notificationId, cancellationToken)
            .ConfigureAwait(false);

        if (snapshot is null || !string.Equals(snapshot.Status, AllocateUnblindingNotification.StatusPending, StringComparison.Ordinal))
        {
            return false;
        }

        // Distinct delivery operation ID per attempt for idempotent downstream tracking.
        Guid deliveryOperationId = Guid.CreateVersion7();
        int attemptNumber = snapshot.AttemptCount + 1;
        var message = new OpaqueUnblindingNotificationMessage(
            snapshot.Id,
            snapshot.UnblindingEventId,
            snapshot.TenantId,
            snapshot.StudyKey,
            snapshot.OpaqueReference,
            deliveryOperationId,
            attemptNumber,
            snapshot.CommittedAtUtc,
            snapshot.DueByUtc);

        try
        {
            await _sink.DeliverAsync(message, cancellationToken).ConfigureAwait(false);
            DateTimeOffset dispatchedAt = _clock.UtcNow;

            await _db.ExecuteGxPProductWriteAsync(async ct =>
            {
                AllocateUnblindingNotification? entity = await _db.UnblindingNotifications
                    .FirstOrDefaultAsync(n => n.Id == notificationId, ct)
                    .ConfigureAwait(false);
                if (entity is null)
                {
                    return false;
                }

                entity.Status = AllocateUnblindingNotification.StatusDispatched;
                entity.AttemptCount = attemptNumber;
                entity.LastDeliveryAttemptId = deliveryOperationId;
                entity.DispatchedAtUtc = dispatchedAt;
                entity.LastError = null;
                entity.ReasonForChange = $"Dispatched opaque unblinding notification (attempt {attemptNumber})";
                entity.VersionIndex += 1;
                return true;
            }, cancellationToken).ConfigureAwait(false);

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DateTimeOffset failedAt = _clock.UtcNow;
            bool terminalFailure = failedAt >= snapshot.DueByUtc || attemptNumber >= MaxRetryAttempts;
            string truncatedError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;

            await _db.ExecuteGxPProductWriteAsync(async ct =>
            {
                AllocateUnblindingNotification? entity = await _db.UnblindingNotifications
                    .FirstOrDefaultAsync(n => n.Id == notificationId, ct)
                    .ConfigureAwait(false);
                if (entity is null)
                {
                    return false;
                }

                entity.AttemptCount = attemptNumber;
                entity.LastDeliveryAttemptId = deliveryOperationId;
                entity.LastError = truncatedError;
                entity.VersionIndex += 1;

                if (terminalFailure)
                {
                    entity.Status = AllocateUnblindingNotification.StatusFailed;
                    entity.FailedAtUtc = failedAt;
                    entity.ReasonForChange = $"Opaque unblinding notification failed after {attemptNumber} attempt(s)";

                    string payloadJson = JsonSerializer.Serialize(new
                    {
                        notification_id = entity.Id,
                        unblinding_event_id = entity.UnblindingEventId,
                        opaque_reference = entity.OpaqueReference,
                        delivery_operation_id = deliveryOperationId,
                        attempt_count = attemptNumber,
                        due_by_utc = entity.DueByUtc,
                        failed_at_utc = failedAt,
                        error = truncatedError,
                    });

                    await _auditService.StageAppendAsync(
                        _db,
                        new GxPAuditEntryInput(
                            entity.TenantId,
                            entity.CreatedBy,
                            "UNBLINDING_NOTIFICATION_FAILED",
                            "AllocateUnblindingNotification",
                            entity.Id.ToString("D"),
                            entity.ReasonForChange,
                            payloadJson,
                            failedAt),
                        ct).ConfigureAwait(false);
                }
                else
                {
                    entity.ReasonForChange = $"Opaque unblinding notification retry scheduled (attempt {attemptNumber})";
                }

                return true;
            }, cancellationToken).ConfigureAwait(false);

            if (terminalFailure)
            {
                _logger.LogError(
                    ex,
                    "OVERSIGHT ALERT: Opaque unblinding notification {NotificationId} ({OpaqueReference}) breached delivery SLA or max retries (attempt {AttemptNumber}, operation {DeliveryOperationId}).",
                    snapshot.Id,
                    snapshot.OpaqueReference,
                    attemptNumber,
                    deliveryOperationId);
            }
            else
            {
                _logger.LogWarning(
                    ex,
                    "Opaque unblinding notification {NotificationId} ({OpaqueReference}) delivery attempt {AttemptNumber} (operation {DeliveryOperationId}) failed; will retry.",
                    snapshot.Id,
                    snapshot.OpaqueReference,
                    attemptNumber,
                    deliveryOperationId);
            }

            return false;
        }
    }
}

/// <summary>
/// Background worker periodically draining pending durable opaque unblinding notifications.
/// </summary>
public sealed class AllocateUnblindingNotificationWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<AllocateUnblindingNotificationWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    private readonly ILogger<AllocateUnblindingNotificationWorker> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                IAllocateUnblindingNotificationDispatcher dispatcher = scope.ServiceProvider
                    .GetRequiredService<IAllocateUnblindingNotificationDispatcher>();
                await dispatcher.DispatchPendingAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Allocate unblinding notification worker cycle failed; continuing.");
            }

            try
            {
                await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
