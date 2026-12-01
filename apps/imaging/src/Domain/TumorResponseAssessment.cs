using System;

namespace Cadence.Apps.Imaging.Domain;

public class TumorResponseAssessment
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string TimepointName { get; set; } = string.Empty;
    public string AssessmentCriteria { get; set; } = "RECIST_1_1";
    public double? BaselineSldMm { get; set; }
    public double? NadirSldMm { get; set; }
    public double? CurrentSldMm { get; set; }
    public double? PctChangeBaseline { get; set; }
    public double? PctChangeNadir { get; set; }
    public double? AbsoluteChangeNadirMm { get; set; }
    public double? BaselineSpdMm2 { get; set; }
    public double? NadirSpdMm2 { get; set; }
    public double? CurrentSpdMm2 { get; set; }
    public double? PctChangeSpdBaseline { get; set; }
    public double? PctChangeSpdNadir { get; set; }
    public string TargetResponse { get; set; } = "SD";
    public string NonTargetStatus { get; set; } = "NON_CR_NON_PD";
    public bool NewLesionsPresent { get; set; }
    public int NewLesionsCount { get; set; }
    public int? MaxDeauvilleScore { get; set; }
    public string OverallResponse { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public DateTimeOffset? LockedAt { get; set; }
    public string? LockedBy { get; set; }
    public required string ReaderId { get; set; }
    public string ManifestSha256 { get; set; } = string.Empty;
    public string Signature { get; set; } = string.Empty;
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
