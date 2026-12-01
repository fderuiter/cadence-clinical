using System;

namespace Cadence.Apps.Interop.Domain;

public class EproSubmission
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SubjectId { get; set; } = string.Empty;
    public string DiaryId { get; set; } = string.Empty;
    public required DateTimeOffset DeviceTimestamp { get; set; }
    public required DateTimeOffset ServerTimestamp { get; set; }
    public string AnswersJson { get; set; } = "{}";
    public string OfflineSyncMarkersJson { get; set; } = "{}";
    public string SyncStatus { get; set; } = "RESOLVED";
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public string ReasonForChange { get; set; } = "ePRO mobile submission";
    public int VersionIndex { get; set; } = 1;
}
