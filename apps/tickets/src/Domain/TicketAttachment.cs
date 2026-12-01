using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Tickets.Domain;

public class TicketAttachment
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string TicketId { get; set; } = string.Empty;
    public string Filename { get; set; } = string.Empty;
    public int FileSizeBytes { get; set; }
    public string MimeType { get; set; } = "application/octet-stream";
    public string StorageUri { get; set; } = string.Empty;
    public string Sha256Hash { get; set; } = string.Empty;
    public string UploadedBy { get; set; } = string.Empty;
    public required DateTimeOffset UploadedAt { get; set; }
    public bool DeidScrubbed { get; set; } = true;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
