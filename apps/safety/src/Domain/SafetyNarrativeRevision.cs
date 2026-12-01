using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

public class SafetyNarrativeRevision
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SafetyNarrativeId { get; set; } = string.Empty;
    public int RevisionNumber { get; set; }
    public string Title { get; set; } = string.Empty;
    public string SectionsJson { get; set; } = "[]";
    public string RawNarrativeText { get; set; } = string.Empty;
    public string TimelineEventsJson { get; set; } = "[]";
    public string GroundedClaimsJson { get; set; } = "[]";
    public string ReviewStatus { get; set; } = "DRAFT_AI";
    public string? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? EsignatureManifestId { get; set; }
    public required DateTimeOffset RecordedAt { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;

    public static SafetyNarrativeRevision FromNarrative(SafetyNarrative narrative, DateTimeOffset recordedAt, string recordedBy) =>
        new()
        {
            SafetyNarrativeId = narrative.Id,
            RevisionNumber = narrative.VersionIndex,
            Title = narrative.Title,
            SectionsJson = narrative.SectionsJson,
            RawNarrativeText = narrative.RawNarrativeText,
            TimelineEventsJson = narrative.TimelineEventsJson,
            GroundedClaimsJson = narrative.GroundedClaimsJson,
            ReviewStatus = narrative.ReviewStatus,
            ApprovedByUserId = narrative.ApprovedByUserId,
            ApprovedAt = narrative.ApprovedAt,
            EsignatureManifestId = narrative.EsignatureManifestId,
            RecordedAt = recordedAt,
            RecordedBy = recordedBy,
            ReasonForChange = narrative.ReasonForChange,
        };
}
