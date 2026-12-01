using System;

namespace Cadence.Apps.Eisf.Domain;

public class EisfDocumentRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string SiteId { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string SectionCode { get; set; } = string.Empty;
    public string Filename { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string Sha256Checksum { get; set; } = string.Empty;
    public int VersionMajor { get; set; } = 1;
    public int VersionMinor { get; set; } = 0;
    public string Status { get; set; } = "DRAFT";
    public DateTimeOffset? ExpirationDate { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = "Initial Document Ingestion";
    public int VersionIndex { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; } = false;
}
