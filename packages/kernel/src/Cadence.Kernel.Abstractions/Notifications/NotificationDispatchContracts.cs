using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Notifications;

/// <summary>Outcome returned by <see cref="INotificationChannelDispatcher"/> for a single recipient delivery attempt.</summary>
/// <param name="Succeeded">True when the recipient channel accepted the delivery.</param>
/// <param name="ErrorSummary">Sanitized failure summary when <paramref name="Succeeded"/> is false.</param>
/// <param name="IsTerminal">True when the failure is non-retryable and should immediately transition to <see cref="NotificationDeliveryStatus.FailedTerminal"/>.</param>
public sealed record NotificationDispatchResult(
    bool Succeeded,
    string? ErrorSummary = null,
    bool IsTerminal = false)
{
    /// <summary>Represents a successful recipient channel delivery.</summary>
    public static NotificationDispatchResult Delivered() => new(Succeeded: true);

    /// <summary>Represents a transient failure eligible for exponential backoff retry.</summary>
    public static NotificationDispatchResult TransientFailure(string errorSummary) =>
        new(Succeeded: false, ErrorSummary: errorSummary, IsTerminal: false);

    /// <summary>Represents a terminal failure that must not be retried.</summary>
    public static NotificationDispatchResult TerminalFailure(string errorSummary) =>
        new(Succeeded: false, ErrorSummary: errorSummary, IsTerminal: true);
}

/// <summary>
/// Port for dispatching a single eligible clinical notification delivery to its configured recipient channel
/// (<c>WORK-FEAT-776</c>, <c>K-XS-2</c>).
/// </summary>
public interface INotificationChannelDispatcher
{
    /// <summary>Attempts delivery for a single recipient row without affecting other recipients of the same event.</summary>
    Task<NotificationDispatchResult> DispatchAsync(
        EligibleNotificationDelivery delivery,
        CancellationToken cancellationToken);
}

/// <summary>Bounded operational query over tenant-scoped per-recipient notification deliveries (<c>WORK-FEAT-776</c>).</summary>
public sealed record NotificationDeliveryQuery(
    NotificationDeliveryStatus? Status = null,
    NotificationChannelKind? ChannelKind = null,
    string? EventType = null,
    int Limit = 50,
    int Offset = 0);

/// <summary>Bounded page of tenant-scoped per-recipient notification deliveries.</summary>
public sealed record NotificationDeliveryPage(
    IReadOnlyList<EligibleNotificationDelivery> Items,
    int TotalCount,
    int Limit,
    int Offset);

/// <summary>Bounded operational query over tenant-scoped quarantined outbox messages (<c>WORK-FEAT-777</c>).</summary>
public sealed record OutboxQuarantineQuery(
    bool IncludeRequeued = false,
    string? StreamKey = null,
    string? EventType = null,
    int Limit = 50,
    int Offset = 0);

/// <summary>Read model of a quarantined outbox message holding back an aggregate stream (<c>WORK-FEAT-777</c>).</summary>
public sealed record OutboxQuarantineItem(
    Guid QuarantineId,
    Guid OutboxMessageId,
    Guid EventId,
    TenantId TenantId,
    string StreamKey,
    string EventType,
    int Attempts,
    string Reason,
    string? LastError,
    DateTimeOffset EnqueuedAt,
    DateTimeOffset QuarantinedAt,
    DateTimeOffset? RequeuedAt,
    string? RequeuedBy,
    string? RequeueReason);

/// <summary>Bounded page of tenant-scoped quarantined outbox messages.</summary>
public sealed record OutboxQuarantinePage(
    IReadOnlyList<OutboxQuarantineItem> Items,
    int TotalCount,
    int Limit,
    int Offset);

/// <summary>Outcome of an atomic manual outbox quarantine requeue operation (<c>WORK-FEAT-777</c>).</summary>
public enum OutboxRequeueStatus
{
    /// <summary>Quarantined message was atomically returned to pending and its stream unblocked.</summary>
    Requeued,

    /// <summary>No quarantine record with the requested identifier exists in the caller's tenant.</summary>
    NotFound,

    /// <summary>The quarantine record was already requeued or is concurrently claimed by another worker/operator.</summary>
    Conflict,
}

/// <summary>Result of attempting to atomically requeue a quarantined outbox message (<c>WORK-FEAT-777</c>).</summary>
public sealed record OutboxRequeueResult(
    OutboxRequeueStatus Status,
    OutboxQuarantineItem? Item = null,
    string? ConflictDetail = null);

/// <summary>
/// Authorized tenant-RLS-scoped service for inspecting quarantined outbox messages and atomically requeuing them
/// back to pending (<c>WORK-FEAT-777</c>).
/// </summary>
public interface IOutboxQuarantineService
{
    /// <summary>Lists quarantined outbox messages in <paramref name="tenant"/> with bounded pagination and filters.</summary>
    Task<OutboxQuarantinePage> ListAsync(
        TenantId tenant,
        OutboxQuarantineQuery query,
        CancellationToken cancellationToken);

    /// <summary>
    /// Atomically returns a quarantined outbox message to pending inside a single database transaction using
    /// <c>FOR UPDATE SKIP LOCKED</c> and optimistic state validation, recording audit attribution.
    /// </summary>
    Task<OutboxRequeueResult> RequeueAsync(
        TenantId tenant,
        Guid quarantineId,
        string actorId,
        string reason,
        CancellationToken cancellationToken);
}
