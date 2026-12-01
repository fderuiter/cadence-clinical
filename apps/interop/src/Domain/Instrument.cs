using System;

namespace Cadence.Apps.Interop.Domain;

public class Instrument
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string ItemsJson { get; set; } = "{}";
    public string ResponseTypesJson { get; set; } = "{}";
    public string ScoringMetadataJson { get; set; } = "{}";
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
