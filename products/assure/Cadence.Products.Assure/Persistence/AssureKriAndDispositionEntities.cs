using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Assure.Persistence;

/// <summary>
/// Persisted command idempotency record in schema <c>assure</c> guaranteeing replay-safe HTTP mutations.
/// </summary>
public sealed class AssureIdempotencyRecord : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public string EndpointKey { get; init; } = string.Empty;

    public string IdempotencyKey { get; init; } = string.Empty;

    public int StatusCode { get; init; }

    public string ResponseBodyJson { get; init; } = "{}";

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted KRI monitoring policy (<c>bc-01-monitoring-policy</c>) in schema <c>assure</c>.
/// </summary>
public sealed class AssureKriPolicy : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public string PolicyCode { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string MeasureType { get; init; } = string.Empty;

    public string DenominatorUnit { get; init; } = string.Empty;

    public string GroupingLevel { get; init; } = string.Empty;

    public string ComparisonMethod { get; init; } = string.Empty;

    public decimal WarningThreshold { get; init; }

    public decimal SevereThreshold { get; init; }

    public decimal MinimumAccrualSupport { get; init; }

    public decimal Weight { get; init; } = 1.0m;

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted KRI input-domain measure mapping (<c>bc-02-monitoring-inputs-and-measures</c>) in schema <c>assure</c>.
/// </summary>
public sealed class AssureKriMeasureMapping : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid PolicyId { get; init; }

    public AssureKriPolicy? Policy { get; init; }

    public string MappingCode { get; init; } = string.Empty;

    public string InputDomain { get; init; } = string.Empty;

    public string ParticipantIdField { get; init; } = string.Empty;

    public string GroupField { get; init; } = string.Empty;

    public string NumeratorExpression { get; init; } = string.Empty;

    public string DenominatorExpression { get; init; } = string.Empty;

    public string FieldTransformationsJson { get; init; } = "{}";

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted deterministic KRI signal evaluation snapshot (<c>bc-03-signal-evaluation-and-review</c>) in schema <c>assure</c>.
/// </summary>
public sealed class AssureKriSignalEvaluation : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid PolicyId { get; init; }

    public AssureKriPolicy? Policy { get; init; }

    public string SnapshotLabel { get; init; } = string.Empty;

    public decimal StudyMeanRate { get; init; }

    public decimal CompositeRiskScore { get; init; }

    public int WarningGroupCount { get; init; }

    public int SevereGroupCount { get; init; }

    public int InsufficientAccrualGroupCount { get; init; }

    public decimal? DeltaFromPriorCompositeScore { get; init; }

    public string GroupResultsJson { get; init; } = "[]";

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset EvaluatedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted auditable review of a KRI signal evaluation (<c>bc-03-signal-evaluation-and-review</c>) in schema <c>assure</c>.
/// </summary>
public sealed class AssureKriSignalReview : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid EvaluationId { get; init; }

    public AssureKriSignalEvaluation? Evaluation { get; init; }

    public string GroupCode { get; init; } = string.Empty;

    public string Decision { get; init; } = string.Empty;

    public string Rationale { get; init; } = string.Empty;

    public Guid? LinkedCapaId { get; init; }

    public AssureCapaRecord? LinkedCapa { get; init; }

    public string ReviewedBy { get; init; } = string.Empty;

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset ReviewedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted signed residual-risk release disposition (<c>bc-09-release-disposition</c>) in schema <c>assure</c>.
/// </summary>
public sealed class AssureReleaseDisposition : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public string UseRevision { get; init; } = string.Empty;

    public string RiskLevel { get; init; } = string.Empty;

    public string DispositionStatus { get; init; } = string.Empty;

    public bool ReleaseApproved { get; init; }

    public int OpenBlockingCapaCount { get; init; }

    public int UnresolvedSevereKriCount { get; init; }

    public string? ControlEvidenceSummary { get; init; }

    public string ResidualRiskRationale { get; init; } = string.Empty;

    public string? HoldOrPendingBasis { get; init; }

    public string LinkedEvidenceJson { get; init; } = "{}";

    public string ApproverDisplayName { get; init; } = string.Empty;

    public string? SignatureReceiptId { get; init; }

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset DecidedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
