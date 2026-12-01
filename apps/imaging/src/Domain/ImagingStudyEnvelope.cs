using System;

namespace Cadence.Apps.Imaging.Domain;

public class ImagingStudyEnvelope
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyInstanceUid { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string ModalitiesJson { get; set; } = "[]";
    public string? StudyDate { get; set; }
    public string? StudyDescription { get; set; }
    public int SeriesCount { get; set; }
    public int InstanceCount { get; set; }
    public string? StoragePrefix { get; set; }
    public string Status { get; set; } = "STORED";
    public string AdjudicationStatus { get; set; } = "UNASSIGNED";
    public string TenantId { get; set; } = string.Empty;
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
