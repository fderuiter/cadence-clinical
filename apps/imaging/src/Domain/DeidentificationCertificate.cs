using System;

namespace Cadence.Apps.Imaging.Domain;

public class DeidentificationCertificate
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string? StudyEnvelopeId { get; set; }
    public string SourceSha256 { get; set; } = string.Empty;
    public string TargetSha256 { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string OriginalStudyInstanceUidHash { get; set; } = string.Empty;
    public string OriginalSopInstanceUidHash { get; set; } = string.Empty;
    public string AnonymizedStudyInstanceUid { get; set; } = string.Empty;
    public string AnonymizedSopInstanceUid { get; set; } = string.Empty;
    public int ScrubbedTagsCount { get; set; }
    public string ScrubbedTagsJson { get; set; } = "[]";
    public bool PixelMaskApplied { get; set; }
    public string PixelMasksJson { get; set; } = "[]";
    public string OperatorIdentity { get; set; } = "cadence.imaging.pipeline";
    public string Timestamp { get; set; } = string.Empty;
    public string Signature { get; set; } = string.Empty;
    public required DateTimeOffset CreatedAt { get; set; }
}
