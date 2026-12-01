using System;

namespace Cadence.Apps.Imaging.Domain;

public class ImagingAnnotation
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string? StudyEnvelopeId { get; set; }
    public string? SeriesEnvelopeId { get; set; }
    public string? SopInstanceUid { get; set; }
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string TimepointName { get; set; } = string.Empty;
    public string LesionId { get; set; } = string.Empty;
    public string LesionType { get; set; } = "TARGET";
    public string OrganSite { get; set; } = string.Empty;
    public string MeasurementCriteria { get; set; } = "RECIST_1_1";
    public string MeasurementType { get; set; } = "1D_RECIST";
    public double LongestDiameterMm { get; set; }
    public double? PerpendicularDiameterMm { get; set; }
    public double? ProductPerpendicularMm2 { get; set; }
    public double? VolumeMm3 { get; set; }
    public int? SliceIndex { get; set; }
    public double? SliceLocation { get; set; }
    public int? DeauvilleScore { get; set; }
    public string PointsJson { get; set; } = "[]";
    public string? HounsfieldStatsJson { get; set; }
    public required string ReaderId { get; set; }
    public string? Notes { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
