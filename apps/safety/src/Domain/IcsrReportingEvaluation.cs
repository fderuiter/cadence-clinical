using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

public class IcsrReportingEvaluation
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string CaseId { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public DateTimeOffset ReceiptDate { get; set; }
    public bool SeriousnessDeath { get; set; }
    public bool SeriousnessLifeThreatening { get; set; }
    public bool SeriousnessHospitalization { get; set; }
    public bool SeriousnessDisability { get; set; }
    public bool SeriousnessCongenitalAnomaly { get; set; }
    public bool SeriousnessOther { get; set; }
    public string Causality { get; set; } = string.Empty;
    public string Expectedness { get; set; } = string.Empty;
    public bool IsSerious { get; set; }
    public bool IsUnexpected { get; set; }
    public bool IsCausal { get; set; }
    public bool IsSusar { get; set; }
    public bool AnyExpedited { get; set; }
    public int? ShortestTimeframeDays { get; set; }
    public string EvaluationsJson { get; set; } = "[]";
    public string ApprovalStatus { get; set; } = "DRAFT";
    public string? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? EsignatureManifestId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
