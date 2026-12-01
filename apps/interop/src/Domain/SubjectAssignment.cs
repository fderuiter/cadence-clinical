using System;

namespace Cadence.Apps.Interop.Domain;

public class SubjectAssignment
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SubjectId { get; set; } = string.Empty;
    public string InstrumentId { get; set; } = string.Empty;
    public DateTimeOffset StartDate { get; set; }
    public DateTimeOffset EndDate { get; set; }
    public string? RecurrencePattern { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public DateTimeOffset? LastMissedAlertAt { get; set; }
    public DateTimeOffset? LastMissedAlertNotifiedAt { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
