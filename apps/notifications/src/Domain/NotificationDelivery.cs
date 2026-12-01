using System;

namespace Cadence.Apps.Notifications.Domain;

public class NotificationDelivery
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string NotificationId { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public string Status { get; set; } = "PENDING";
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? NextRetryAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public bool RetryEligible { get; set; } = true;
}
