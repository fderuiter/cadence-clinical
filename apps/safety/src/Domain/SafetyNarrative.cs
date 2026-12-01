using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

public class SafetyNarrative
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string CaseId { get; set; } = string.Empty;
    public string SaeEventKey { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string SectionsJson { get; set; } = "[]";
    public string RawNarrativeText { get; set; } = string.Empty;
    public string TimelineEventsJson { get; set; } = "[]";
    public string GroundedClaimsJson { get; set; } = "[]";
    public string ModelIdentifier { get; set; } = string.Empty;
    public string PromptHash { get; set; } = string.Empty;
    public double ConfidenceScore { get; set; } = 1.0;
    public string ReviewStatus { get; set; } = "DRAFT_AI";
    public string? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? EsignatureManifestId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
