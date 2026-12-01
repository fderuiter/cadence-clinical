using System;

namespace Cadence.Apps.Eisf.Domain;

public class IsfDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string BinderClassification { get; set; } = string.Empty;
    public string Filename { get; set; } = string.Empty;
    public string? ObjectKey { get; set; }
    public string? Content { get; set; }
    public string MimeType { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
    public DateTimeOffset? IssueDate { get; set; }
    public DateTimeOffset? ExpirationDate { get; set; }
    public string? DocumentOwnerId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? MetadataJson { get; set; }
    public string? CorrelationKey { get; set; }
    public string? ContentChecksum { get; set; }
    public string SyncStatus { get; set; } = "PENDING";
    public string SourceSystem { get; set; } = "eISF";
}
