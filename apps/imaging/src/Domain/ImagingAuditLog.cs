using System;

namespace Cadence.Apps.Imaging.Domain;

public class ImagingAuditLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string? StudyEnvelopeId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public string? DetailsJson { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
}
