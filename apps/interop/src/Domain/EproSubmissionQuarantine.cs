using System;

namespace Cadence.Apps.Interop.Domain;

public class EproSubmissionQuarantine
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SubjectId { get; set; } = string.Empty;
    public string DiaryId { get; set; } = string.Empty;
    public DateTimeOffset DeviceTimestamp { get; set; }
    public string AnswersJson { get; set; } = "{}";
    public string OriginalAnswersJson { get; set; } = "{}";
    public string OfflineSyncMarkersJson { get; set; } = "{}";
    public string ValidationErrorsJson { get; set; } = "[]";
    public string Status { get; set; } = "QUARANTINED";
    public string TriageHistoryJson { get; set; } = "[]";
    public required DateTimeOffset CreatedAt { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
}
