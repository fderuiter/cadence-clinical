using System;
using System.Linq;
using System.Threading.Tasks;

using Cadence.Apps.Notifications.Domain;
using Cadence.Apps.Notifications.Infrastructure.Persistence;
using Cadence.Contracts;
using Cadence.Database;
using Cadence.Database.Audit;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Cadence.Apps.Notifications.Infrastructure.Consumers;

/// <summary>
/// MassTransit consumer for <see cref="NotificationDispatchRequested"/> events.
/// Persists idempotent <see cref="NotificationRecord"/>, per-channel <see cref="NotificationDelivery"/>,
/// and <see cref="NotificationAuditLog"/> entries within an audited transaction.
/// @req:PRD-SYS-001
/// </summary>
public sealed class NotificationDispatchRequestedConsumer(
    NotificationsDbContext dbContext,
    ILogger<NotificationDispatchRequestedConsumer>? logger = null) : IConsumer<NotificationDispatchRequested>
{
    public async Task Consume(ConsumeContext<NotificationDispatchRequested> context)
    {
        var msg = context.Message;

        if (string.IsNullOrWhiteSpace(msg.NotificationId)
            || string.IsNullOrWhiteSpace(msg.RecipientUserId)
            || string.IsNullOrWhiteSpace(msg.MessageContent))
        {
            logger?.LogWarning(
                "Received malformed NotificationDispatchRequested event with empty NotificationId, RecipientUserId, or MessageContent.");
            return;
        }

        bool existing = await dbContext.NotificationRecords
            .AnyAsync(
                r => r.Id == msg.NotificationId
                    || (r.RelatedEntityId == msg.RelatedEntityId
                        && r.RelatedEntityType == msg.RelatedEntityType
                        && r.Category == msg.Category),
                context.CancellationToken);

        if (existing)
        {
            logger?.LogInformation(
                "Notification {NotificationId} for {RelatedEntityType}:{RelatedEntityId} already exists. Skipping duplicate dispatch.",
                msg.NotificationId,
                msg.RelatedEntityType,
                msg.RelatedEntityId);
            return;
        }

        string actor = string.IsNullOrWhiteSpace(msg.RequestedBy) ? "svc:notifications-outbox" : msg.RequestedBy;
        string reason = string.IsNullOrWhiteSpace(msg.ReasonForChange)
            ? "Automated notification dispatch via contract event."
            : msg.ReasonForChange;
        string channelsRaw = string.IsNullOrWhiteSpace(msg.Channels) ? "EMAIL" : msg.Channels;
        string[] channels = channelsRaw
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (channels.Length == 0)
        {
            channels = ["EMAIL"];
        }

        var record = new NotificationRecord
        {
            Id = msg.NotificationId,
            RecipientUserId = msg.RecipientUserId,
            RecipientRoleId = msg.RecipientRoleId,
            Category = msg.Category,
            Priority = string.IsNullOrWhiteSpace(msg.Priority) ? "HIGH" : msg.Priority,
            Channels = string.Join(",", channels),
            MessageContent = msg.MessageContent,
            RelatedEntityId = msg.RelatedEntityId,
            RelatedEntityType = msg.RelatedEntityType,
            Status = "SENT",
            DeliveryState = "COMPLETED",
            Retries = 0,
            CreatedAt = msg.RequestedAt,
            CreatedBy = actor,
            VersionIndex = 1,
            ReasonForChange = reason,
        };

        using var _ = AmbientAuditActorScope.BeginScope("svc:notifications-outbox", reason);
        await dbContext.PersistAuditedChangesAsync(
            _ =>
            {
                dbContext.NotificationRecords.Add(record);

                foreach (string channel in channels)
                {
                    dbContext.NotificationDeliveries.Add(new NotificationDelivery
                    {
                        Id = Guid.NewGuid().ToString(),
                        NotificationId = record.Id,
                        Channel = channel,
                        Status = "COMPLETED",
                        Attempts = 1,
                        CompletedAt = msg.RequestedAt,
                        RetryEligible = false,
                    });
                }

                dbContext.NotificationAuditLogs.Add(new NotificationAuditLog
                {
                    Timestamp = msg.RequestedAt,
                    UserId = actor,
                    UserRole = "System",
                    Action = "NOTIFICATION_DISPATCH",
                    Details = $"Dispatched notification {record.Id} ({record.Category}) via {record.Channels} for {record.RelatedEntityType}:{record.RelatedEntityId}.",
                });

                return Task.FromResult(0);
            },
            context.CancellationToken);

        logger?.LogInformation(
            "Successfully persisted NotificationRecord {NotificationId} ({Category}) for {RelatedEntityType}:{RelatedEntityId}.",
            record.Id,
            record.Category,
            record.RelatedEntityType,
            record.RelatedEntityId);
    }
}
