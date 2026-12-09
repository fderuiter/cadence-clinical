using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Assure.Contracts;

/// <summary>Request to register or version a Key Risk Indicator (KRI) monitoring policy (<c>bc-01-monitoring-policy</c>).</summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="PolicyCode">Unique KRI policy code within the study (e.g. <c>KRI-AE-RATE</c>).</param>
/// <param name="Title">Human-readable policy title.</param>
/// <param name="MeasureType">Qualifying measure type (<c>EventCount</c> or <c>BinaryParticipant</c>).</param>
/// <param name="DenominatorUnit">Denominator unit (e.g. <c>ParticipantDays</c>, <c>EligibleParticipants</c>, <c>Visits</c>).</param>
/// <param name="GroupingLevel">Analytical grouping level (<c>Site</c>, <c>Country</c>, or <c>Study</c>).</param>
/// <param name="ComparisonMethod">Comparison method (<c>Standardized</c>, <c>CountIdentity</c>, <c>ExactBinary</c>, or <c>ExposureModel</c>).</param>
/// <param name="WarningThreshold">Warning threshold in comparison score units.</param>
/// <param name="SevereThreshold">Severe threshold in comparison score units.</param>
/// <param name="MinimumAccrualSupport">Minimum denominator required before flagging directional risk.</param>
/// <param name="Weight">Indicator weight used when combining composite risk scores.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for creating the policy.</param>
public sealed record KriPolicyRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string PolicyCode,
    string Title,
    string MeasureType,
    string DenominatorUnit,
    string GroupingLevel,
    string ComparisonMethod,
    decimal WarningThreshold,
    decimal SevereThreshold,
    decimal MinimumAccrualSupport,
    decimal Weight,
    string ReasonForChange);

/// <summary>Summary of a persisted KRI monitoring policy.</summary>
public sealed record KriPolicySummary(
    Guid PolicyId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string PolicyCode,
    string Title,
    string MeasureType,
    string DenominatorUnit,
    string GroupingLevel,
    string ComparisonMethod,
    decimal WarningThreshold,
    decimal SevereThreshold,
    decimal MinimumAccrualSupport,
    decimal Weight,
    string AuditBlockHash,
    DateTimeOffset CreatedAtUtc);

/// <summary>Request to register an input-domain measure mapping for a KRI policy (<c>bc-02-monitoring-inputs-and-measures</c>).</summary>
public sealed record KriMeasureMappingRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid PolicyId,
    string MappingCode,
    string InputDomain,
    string ParticipantIdField,
    string GroupField,
    string NumeratorExpression,
    string DenominatorExpression,
    string FieldTransformationsJson,
    string ReasonForChange);

/// <summary>Summary of a persisted KRI measure mapping.</summary>
public sealed record KriMeasureMappingSummary(
    Guid MappingId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid PolicyId,
    string MappingCode,
    string InputDomain,
    string ParticipantIdField,
    string GroupField,
    string NumeratorExpression,
    string DenominatorExpression,
    string FieldTransformationsJson,
    string AuditBlockHash,
    DateTimeOffset CreatedAtUtc);

/// <summary>Normalized observation input contributed to a KRI signal evaluation.</summary>
/// <param name="ParticipantKey">Participant identifier for binary deduplication and cohort evidence.</param>
/// <param name="GroupCode">Analytical group identifier (e.g. Site code or Country code).</param>
/// <param name="Qualifies">True when the observation meets the qualifying criterion.</param>
/// <param name="NumeratorContribution">Numeric event contribution when <paramref name="Qualifies"/> is true.</param>
/// <param name="DenominatorContribution">Exposure or eligible participant denominator contribution.</param>
public sealed record KriObservationInput(
    string ParticipantKey,
    string GroupCode,
    bool Qualifies,
    decimal NumeratorContribution,
    decimal DenominatorContribution);

/// <summary>Request to evaluate KRI signals for a policy across supplied study observations (<c>bc-02</c> / <c>bc-03</c>).</summary>
public sealed record KriSignalEvaluationRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid PolicyId,
    string SnapshotLabel,
    IReadOnlyList<KriObservationInput> Observations,
    string ReasonForChange);

/// <summary>Deterministic per-group KRI signal evaluation result.</summary>
public sealed record KriGroupSignalResult(
    string GroupCode,
    int EligibleParticipantCount,
    decimal Numerator,
    decimal Denominator,
    decimal Rate,
    decimal ComparisonScore,
    string RiskClassification,
    bool MeetsMinimumAccrual,
    decimal WeightedContribution,
    IReadOnlyList<string> EvidenceCohortParticipants);

/// <summary>Summary of a persisted KRI signal evaluation snapshot.</summary>
public sealed record KriSignalEvaluationSummary(
    Guid EvaluationId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid PolicyId,
    string SnapshotLabel,
    decimal StudyMeanRate,
    decimal CompositeRiskScore,
    int WarningGroupCount,
    int SevereGroupCount,
    int InsufficientAccrualGroupCount,
    decimal? DeltaFromPriorCompositeScore,
    IReadOnlyList<KriGroupSignalResult> GroupResults,
    string AuditBlockHash,
    DateTimeOffset EvaluatedAtUtc);

/// <summary>Request to record an auditable review of a KRI signal evaluation (<c>bc-03-signal-evaluation-and-review</c>).</summary>
public sealed record KriSignalReviewRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid EvaluationId,
    string GroupCode,
    string Decision,
    string Rationale,
    Guid? LinkedCapaId,
    string ReasonForChange);

/// <summary>Summary of a persisted KRI signal review decision.</summary>
public sealed record KriSignalReviewSummary(
    Guid ReviewId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid EvaluationId,
    string GroupCode,
    string Decision,
    string Rationale,
    Guid? LinkedCapaId,
    string ReviewedBy,
    string AuditBlockHash,
    DateTimeOffset ReviewedAtUtc);

/// <summary>
/// Public contract for Cadence Assure Risk-Based Quality Management (RBQM) KRI monitoring policies,
/// measure mappings, deterministic signal evaluation, and auditable review workflows (<c>bc-01</c>..`bc-03`).
/// </summary>
public interface IAssureKriMonitoringService
{
    /// <summary>Registers a new KRI monitoring policy for a study.</summary>
    Task<KriPolicySummary> CreatePolicyAsync(
        GxPCallerContext caller,
        KriPolicyRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists KRI monitoring policies for a study.</summary>
    Task<IReadOnlyList<KriPolicySummary>> ListPoliciesAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);

    /// <summary>Registers an input-domain measure mapping linked to a KRI policy.</summary>
    Task<KriMeasureMappingSummary> CreateMeasureMappingAsync(
        GxPCallerContext caller,
        KriMeasureMappingRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists KRI measure mappings for a study.</summary>
    Task<IReadOnlyList<KriMeasureMappingSummary>> ListMeasureMappingsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid? policyId = null,
        CancellationToken cancellationToken = default);

    /// <summary>Evaluates KRI signals deterministically across observations and persists an immutable snapshot.</summary>
    Task<KriSignalEvaluationSummary> EvaluateSignalsAsync(
        GxPCallerContext caller,
        KriSignalEvaluationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists persisted KRI signal evaluation snapshots for a study.</summary>
    Task<IReadOnlyList<KriSignalEvaluationSummary>> ListSignalEvaluationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid? policyId = null,
        CancellationToken cancellationToken = default);

    /// <summary>Records an auditable review decision for a flagged KRI signal, optionally linked to a CAPA.</summary>
    Task<KriSignalReviewSummary> RecordSignalReviewAsync(
        GxPCallerContext caller,
        KriSignalReviewRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists signal reviews recorded for an evaluation.</summary>
    Task<IReadOnlyList<KriSignalReviewSummary>> ListSignalReviewsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid evaluationId,
        CancellationToken cancellationToken = default);
}
