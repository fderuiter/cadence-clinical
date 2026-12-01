using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

public class SafetySignalDetectionRun
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string? StudyId { get; set; }
    public string TargetDrug { get; set; } = string.Empty;
    public string BenchmarkDataset { get; set; } = "INTERNAL_TRIAL_POOL";
    public int TotalCasesAnalyzed { get; set; }
    public int SignalsDetectedCount { get; set; }
    public string SummaryMetricsJson { get; set; } = "[]";
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
