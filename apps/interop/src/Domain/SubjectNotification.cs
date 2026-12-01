using System;

namespace Cadence.Apps.Interop.Domain;

public class SubjectNotification
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SubjectId { get; set; } = string.Empty;
    public string? AssignmentId { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public string Channel { get; set; } = string.Empty;
    public string DeliveryStatus { get; set; } = "PENDING";
    public bool IsRead { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
