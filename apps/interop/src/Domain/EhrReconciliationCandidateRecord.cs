using System;

namespace Cadence.Apps.Interop.Domain;

public class EhrReconciliationCandidateRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string SubjectPseudonym { get; set; } = string.Empty;
    public string EhrSystemId { get; set; } = string.Empty;
    public string FhirResourceType { get; set; } = string.Empty;
    public string FhirResourceId { get; set; } = string.Empty;
    public DateTimeOffset? SourceTimestamp { get; set; }
    public string? SourceTimestampRaw { get; set; }
    public string? SourceTimestampPrecision { get; set; }
    public short? SourceOffsetMinutes { get; set; }
    public string? SourceTimeZone { get; set; }
    public string TargetDomain { get; set; } = string.Empty;
    public string TargetVariable { get; set; } = string.Empty;
    public string? CdashTestcd { get; set; }
    public string? CdashTest { get; set; }
    public string CandidateValueJson { get; set; } = "{}";
    public string? CandidateUnit { get; set; }
    public string? CurrentEcrfValueJson { get; set; }
    public DateTimeOffset? CurrentEcrfUpdatedAt { get; set; }
    public string DiscrepancyType { get; set; } = "NEW_FIELD";
    public double ConfidenceScore { get; set; } = 1.0;
    public string MappingProvenance { get; set; } = string.Empty;
    public string RawFhirResourceJson { get; set; } = "{}";
    public string Status { get; set; } = "PENDING_REVIEW";
    public string? ResolutionAction { get; set; }
    public string? ResolutionReason { get; set; }
    public string? ResolvedBy { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? ElectronicSignatureJson { get; set; }
    public string? ClinicalQueryId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = "esource_ingestion_pipeline";
    public string ReasonForChange { get; set; } = "Automated SMART on FHIR eSource Ingestion";
    public int VersionIndex { get; set; } = 1;
}
