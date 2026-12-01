using System;

namespace Cadence.Apps.Notifications.Domain;

public class NotificationRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string? RecipientUserId { get; set; }
    public string? RecipientRoleId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Priority { get; set; } = string.Empty;
    public string Channels { get; set; } = "IN_APP";
    public string MessageContent { get; set; } = string.Empty;
    public string? RelatedEntityId { get; set; }
    public string? RelatedEntityType { get; set; }
    public string Status { get; set; } = "OPEN";
    public string DeliveryState { get; set; } = "PENDING";
    public int Retries { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
    public string ReasonForChange { get; set; } = string.Empty;
}
