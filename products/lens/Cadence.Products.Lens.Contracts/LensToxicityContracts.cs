using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Lens.Contracts;

/// <summary>Request to stage a Grade 3/4 laboratory toxicity finding for Investigator review.</summary>
public sealed record StageAdverseEventReviewRequest(
    [property: JsonPropertyName("study_key")] ClinicalStudyId StudyKey,
    [property: JsonPropertyName("site_key")] ClinicalSiteId? SiteKey,
    [property: JsonPropertyName("participant_key")] ClinicalParticipantId ParticipantKey,
    [property: JsonPropertyName("visit_key")] string? VisitKey,
    [property: JsonPropertyName("observation_revision_id")] Guid? ObservationRevisionId,
    [property: JsonPropertyName("test_code")] string TestCode,
    [property: JsonPropertyName("test_name")] string TestName,
    [property: JsonPropertyName("lab_value")] double LabValue,
    [property: JsonPropertyName("unit")] string Unit,
    [property: JsonPropertyName("ctcae_grade")] int CtcaeGrade,
    [property: JsonPropertyName("grading_scale")] string GradingScale,
    [property: JsonPropertyName("toxicity_term")] string ToxicityTerm,
    [property: JsonPropertyName("clinical_description")] string ClinicalDescription,
    [property: JsonPropertyName("is_hys_law_warning")] bool IsHysLawWarning,
    [property: JsonPropertyName("is_delta_check_alert")] bool IsDeltaCheckAlert,
    [property: JsonPropertyName("delta_percentage")] double? DeltaPercentage,
    [property: JsonPropertyName("reason_for_change")] string ReasonForChange);

/// <summary>Staged Grade 3/4 laboratory toxicity finding awaiting or resolved by Investigator review.</summary>
public sealed record StagedAdverseEventReviewResponse(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("study_key")] ClinicalStudyId StudyKey,
    [property: JsonPropertyName("site_key")] ClinicalSiteId? SiteKey,
    [property: JsonPropertyName("participant_key")] ClinicalParticipantId ParticipantKey,
    [property: JsonPropertyName("visit_key")] string? VisitKey,
    [property: JsonPropertyName("observation_revision_id")] string? ObservationRevisionId,
    [property: JsonPropertyName("test_code")] string TestCode,
    [property: JsonPropertyName("test_name")] string TestName,
    [property: JsonPropertyName("lab_value")] double LabValue,
    [property: JsonPropertyName("unit")] string Unit,
    [property: JsonPropertyName("ctcae_grade")] int CtcaeGrade,
    [property: JsonPropertyName("grading_scale")] string GradingScale,
    [property: JsonPropertyName("toxicity_term")] string ToxicityTerm,
    [property: JsonPropertyName("clinical_description")] string ClinicalDescription,
    [property: JsonPropertyName("is_hys_law_warning")] bool IsHysLawWarning,
    [property: JsonPropertyName("is_delta_check_alert")] bool IsDeltaCheckAlert,
    [property: JsonPropertyName("delta_percentage")] double? DeltaPercentage,
    [property: JsonPropertyName("review_status")] string ReviewStatus,
    [property: JsonPropertyName("reviewed_by")] string? ReviewedBy,
    [property: JsonPropertyName("reviewed_at")] DateTimeOffset? ReviewedAt,
    [property: JsonPropertyName("investigator_notes")] string? InvestigatorNotes,
    [property: JsonPropertyName("version_index")] long VersionIndex,
    [property: JsonPropertyName("is_deleted")] bool IsDeleted,
    [property: JsonPropertyName("created_at")] DateTime CreatedAt);

/// <summary>Investigator workflow action on a staged Grade 3/4 laboratory toxicity review.</summary>
public sealed record StagedAdverseEventActionRequest(
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("reason_for_change")] string ReasonForChange,
    [property: JsonPropertyName("investigator_notes")] string? InvestigatorNotes = null);

/// <summary>Audited outcome of an Investigator workflow action on a staged laboratory toxicity review.</summary>
public sealed record StagedAdverseEventActionResponse(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("review_status")] string ReviewStatus,
    [property: JsonPropertyName("action_taken")] string ActionTaken,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("timestamp")] DateTimeOffset Timestamp);

/// <summary>Real-time CTCAE v5.0, Hy's Law, and delta-check evaluation request for a laboratory observation.</summary>
public sealed record LabToxicityEvaluateRequest(
    [property: JsonPropertyName("test_code")] string TestCode,
    [property: JsonPropertyName("value")] double Value,
    [property: JsonPropertyName("unit")] string Unit,
    [property: JsonPropertyName("ref_low")] double? RefLow = null,
    [property: JsonPropertyName("ref_high")] double? RefHigh = null,
    [property: JsonPropertyName("baseline_value")] double? BaselineValue = null,
    [property: JsonPropertyName("evaluated_at")] DateTimeOffset? EvaluatedAt = null,
    [property: JsonPropertyName("study_key")] ClinicalStudyId? StudyKey = null);

/// <summary>CTCAE v5.0, Hy's Law, and delta-check evaluation output.</summary>
public sealed record LabToxicityEvaluateResponse(
    [property: JsonPropertyName("test_code")] string TestCode,
    [property: JsonPropertyName("test_name")] string TestName,
    [property: JsonPropertyName("observed_value")] double ObservedValue,
    [property: JsonPropertyName("unit")] string Unit,
    [property: JsonPropertyName("ctcae_grade")] int CtcaeGrade,
    [property: JsonPropertyName("grading_scale")] string GradingScale,
    [property: JsonPropertyName("toxicity_description")] string ToxicityDescription,
    [property: JsonPropertyName("is_critical_ae_trigger")] bool IsCriticalAeTrigger,
    [property: JsonPropertyName("is_hys_law_warning")] bool IsHysLawWarning,
    [property: JsonPropertyName("is_delta_check_alert")] bool IsDeltaCheckAlert,
    [property: JsonPropertyName("delta_percentage")] double? DeltaPercentage);

/// <summary>Contract notification raised when a staged Grade 3/4 toxicity review is confirmed or escalated to SAE.</summary>
public sealed record LensGrade3ToxicityDetected(
    Guid ReviewId,
    ClinicalStudyId StudyKey,
    ClinicalParticipantId ParticipantKey,
    ClinicalSiteId? SiteKey,
    string TestCode,
    string TestName,
    double LabValue,
    string Unit,
    int CtcaeGrade,
    string ToxicityTerm,
    bool IsHysLawWarning,
    DateTimeOffset DetectedAt);

/// <summary>Host-provided event sink for confirmed or escalated Lens laboratory toxicity findings.</summary>
public interface ILensToxicityEventPublisher
{
    /// <summary>Publishes a confirmed or SAE-escalated toxicity notification.</summary>
    Task PublishGrade3ToxicityDetectedAsync(LensGrade3ToxicityDetected notification, CancellationToken cancellationToken = default);
}

/// <summary>Service contract governing Lens CTCAE toxicity evaluation and staged adverse-event review workflows.</summary>
public interface ILabToxicityGovernanceService
{
    /// <summary>Lists staged laboratory toxicity reviews within the caller's tenant and scope.</summary>
    Task<Result<IReadOnlyList<StagedAdverseEventReviewResponse>>> ListQueueAsync(
        GxPCallerContext caller,
        ClinicalStudyId? studyKey = null,
        ClinicalSiteId? siteKey = null,
        string? reviewStatus = "STAGED_FOR_INVESTIGATOR_REVIEW",
        CancellationToken cancellationToken = default);

    /// <summary>Finds a single staged laboratory toxicity review by identifier within the caller's tenant.</summary>
    Task<StagedAdverseEventReviewResponse?> GetReviewByIdAsync(
        GxPCallerContext caller,
        string reviewId,
        CancellationToken cancellationToken = default);

    /// <summary>Stages a new Grade 3/4 laboratory toxicity review inside the caller's tenant and writable clinical scope.</summary>
    Task<Result<StagedAdverseEventReviewResponse>> StageReviewAsync(
        GxPCallerContext caller,
        StageAdverseEventReviewRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Executes an Investigator workflow action (<c>CONFIRM</c>, <c>DISMISS</c>, or <c>ESCALATE_SAE</c>) on a staged review.</summary>
    Task<Result<StagedAdverseEventActionResponse>> ExecuteActionAsync(
        GxPCallerContext caller,
        string reviewId,
        StagedAdverseEventActionRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Evaluates CTCAE v5.0 grade, Hy's Law criteria, and delta checks for a single laboratory observation.</summary>
    Task<Result<LabToxicityEvaluateResponse>> EvaluateAsync(
        LabToxicityEvaluateRequest request,
        CancellationToken cancellationToken = default);
}
