using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

public class SafetySignalAlert
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string? DetectionRunId { get; set; }
    public string? StudyId { get; set; }
    public string TargetDrug { get; set; } = string.Empty;
    public string MeddraTerm { get; set; } = string.Empty;
    public string TermLevel { get; set; } = "PT";
    public string? MeddraSoc { get; set; }
    public int CaseCountA { get; set; }
    public double ExpectedCountE { get; set; }
    public double Prr { get; set; }
    public double PrrCiLower { get; set; }
    public double PrrCiUpper { get; set; }
    public double ChiSquareYates { get; set; }
    public double Ror { get; set; }
    public double RorCiLower { get; set; }
    public double RorCiUpper { get; set; }
    public double Ebgm { get; set; }
    public double Eb05 { get; set; }
    public double Eb95 { get; set; }
    public string Severity { get; set; } = "HIGH";
    public string Status { get; set; } = "TRIGGERED";
    public string TriageSummary { get; set; } = string.Empty;
    public string? AssignedSafetyOfficer { get; set; }
    public string? ReviewDecision { get; set; }
    public string? ReviewJustification { get; set; }
    public string? ClinicalSummary { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? EsignatureManifestId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
