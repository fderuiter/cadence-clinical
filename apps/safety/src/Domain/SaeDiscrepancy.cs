using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

public class SaeDiscrepancy
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string RunId { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string CaseEventKey { get; set; } = string.Empty;
    public string FieldName { get; set; } = string.Empty;
    public string? ExpectedValue { get; set; }
    public string? ActualValue { get; set; }
    public string? MeddraVersion { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
