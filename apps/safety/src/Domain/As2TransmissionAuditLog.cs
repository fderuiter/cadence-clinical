using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

public class As2TransmissionAuditLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string TransmissionId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? FromStatus { get; set; }
    public string? ToStatus { get; set; }
    public string Details { get; set; } = string.Empty;
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
