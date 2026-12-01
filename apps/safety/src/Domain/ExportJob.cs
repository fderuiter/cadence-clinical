using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

public class ExportJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string JobName { get; set; } = string.Empty;
    public string Status { get; set; } = "PENDING";
    public string? Output { get; set; }
    public string? Error { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
