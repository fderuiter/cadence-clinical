using System;

namespace Cadence.Apps.Interop.Domain;

public class EproSubmissionDefeated
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SubjectId { get; set; } = string.Empty;
    public string DiaryId { get; set; } = string.Empty;
    public DateTimeOffset DeviceTimestamp { get; set; }
    public string AnswersJson { get; set; } = "{}";
    public string OfflineSyncMarkersJson { get; set; } = "{}";
    public string Status { get; set; } = "Defeated by online-merge conflict resolution";
    public required DateTimeOffset CreatedAt { get; set; }
}
