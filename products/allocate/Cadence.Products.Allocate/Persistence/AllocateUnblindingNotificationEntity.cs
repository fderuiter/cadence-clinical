using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>
/// Durable opaque outbox record committed atomically with an <see cref="AllocateUnblindingEvent"/>
/// before treatment arm disclosure. Never stores treatment arm codes, labels, or participant treatment details.
/// </summary>
public sealed class AllocateUnblindingNotification : IGxPAuditable
{
    public const string StatusPending = "Pending";
    public const string StatusDispatched = "Dispatched";
    public const string StatusFailed = "Failed";

    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid UnblindingEventId { get; init; }

    public AllocateUnblindingEvent? UnblindingEvent { get; init; }

    public string OpaqueReference { get; init; } = string.Empty;

    public string Status { get; set; } = StatusPending;

    public int AttemptCount { get; set; }

    public Guid? LastDeliveryAttemptId { get; set; }

    public DateTimeOffset CommittedAtUtc { get; init; }

    public DateTimeOffset DueByUtc { get; init; }

    public DateTimeOffset? DispatchedAtUtc { get; set; }

    public DateTimeOffset? FailedAtUtc { get; set; }

    public string? LastError { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
