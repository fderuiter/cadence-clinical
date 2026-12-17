using System;

namespace Cadence.Contracts;

/// <summary>
/// Domain event published when a service requests asynchronous notification dispatch
/// (e.g., finalized CTMS monitoring visit letter email notifications).
/// Written to the transactional outbox for at-least-once delivery to <c>apps/notifications</c>.
/// @req:PRD-SYS-001
/// </summary>
/// <param name="NotificationId">Unique idempotency identifier for the notification record.</param>
/// <param name="RecipientUserId">Recipient email address or user identifier.</param>
/// <param name="RecipientRoleId">Canonical role identifier of the recipient.</param>
/// <param name="Category">Notification category (e.g. <c>VISIT_LETTER_DISPATCH</c>).</param>
/// <param name="Priority">Notification priority (e.g. <c>HIGH</c>, <c>URGENT</c>).</param>
/// <param name="Channels">Comma-separated delivery channels (e.g. <c>EMAIL,IN_APP</c>).</param>
/// <param name="MessageContent">Rendered notification body text.</param>
/// <param name="RelatedEntityId">Identifier of the originating domain record.</param>
/// <param name="RelatedEntityType">Type discriminator of the originating domain record.</param>
/// <param name="RequestedBy">Actor or service identifier requesting dispatch.</param>
/// <param name="RequestedAt">UTC timestamp when dispatch was requested.</param>
/// <param name="ReasonForChange">Audit reason recorded for the dispatch.</param>
public sealed record NotificationDispatchRequested(
    string NotificationId,
    string RecipientUserId,
    string RecipientRoleId,
    string Category,
    string Priority,
    string Channels,
    string MessageContent,
    string RelatedEntityId,
    string RelatedEntityType,
    string RequestedBy,
    DateTimeOffset RequestedAt,
    string ReasonForChange
);
