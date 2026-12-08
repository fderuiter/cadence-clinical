using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Lens.Toxicity;

/// <summary>
/// Persisted Grade 3/4 laboratory toxicity event staged for Investigator review in schema <c>lens</c>.
/// </summary>
public sealed class StagedAdverseEventReview : IGxPAuditable
{
    public Guid Id { get; set; }

    public ClinicalTenantId TenantId { get; set; }

    public ClinicalStudyId StudyKey { get; set; }

    public ClinicalSiteId? SiteKey { get; set; }

    public ClinicalParticipantId ParticipantKey { get; set; }

    public string? VisitKey { get; set; }

    public Guid? ObservationRevisionId { get; set; }

    public string TestCode { get; set; } = string.Empty;

    public string TestName { get; set; } = string.Empty;

    public double LabValue { get; set; }

    public string Unit { get; set; } = string.Empty;

    public int CtcaeGrade { get; set; }

    public string GradingScale { get; set; } = "CTCAE_V5";

    public string ToxicityTerm { get; set; } = string.Empty;

    public string ClinicalDescription { get; set; } = string.Empty;

    public bool IsHysLawWarning { get; set; }

    public bool IsDeltaCheckAlert { get; set; }

    public double? DeltaPercentage { get; set; }

    public string ReviewStatus { get; set; } = "STAGED_FOR_INVESTIGATOR_REVIEW";

    public string? ReviewedBy { get; set; }

    public DateTimeOffset? ReviewedAt { get; set; }

    public string? InvestigatorNotes { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime CreatedAt { get; set; }

    public string CreatedBy { get; set; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;

    /// <summary>Creates a new staged toxicity review bound to tenant, study, and participant identity.</summary>
    public static StagedAdverseEventReview Create(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string testCode,
        string testName,
        double labValue,
        string unit,
        int ctcaeGrade,
        string toxicityTerm,
        string clinicalDescription,
        bool isHysLawWarning,
        bool isDeltaCheckAlert,
        double? deltaPercentage,
        string createdBy,
        string reasonForChange,
        DateTime createdAtUtc,
        ClinicalSiteId? siteKey = null,
        string? visitKey = null,
        Guid? observationRevisionId = null,
        string gradingScale = "CTCAE_V5")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(testCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(createdBy);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);

        return new StagedAdverseEventReview
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            StudyKey = studyKey,
            SiteKey = siteKey,
            ParticipantKey = participantKey,
            VisitKey = visitKey,
            ObservationRevisionId = observationRevisionId,
            TestCode = testCode.Trim(),
            TestName = testName.Trim(),
            LabValue = labValue,
            Unit = unit.Trim(),
            CtcaeGrade = ctcaeGrade,
            GradingScale = string.IsNullOrWhiteSpace(gradingScale) ? "CTCAE_V5" : gradingScale.Trim(),
            ToxicityTerm = toxicityTerm.Trim(),
            ClinicalDescription = clinicalDescription.Trim(),
            IsHysLawWarning = isHysLawWarning,
            IsDeltaCheckAlert = isDeltaCheckAlert,
            DeltaPercentage = deltaPercentage,
            ReviewStatus = "STAGED_FOR_INVESTIGATOR_REVIEW",
            IsDeleted = false,
            CreatedAt = createdAtUtc,
            CreatedBy = createdBy.Trim(),
            ReasonForChange = reasonForChange.Trim(),
            VersionIndex = 1,
        };
    }

    public void Confirm(string reviewedBy, string? notes, string reasonForChange, DateTimeOffset reviewedAt)
    {
        ReviewStatus = "CONFIRMED";
        ReviewedBy = reviewedBy;
        InvestigatorNotes = notes;
        ReviewedAt = reviewedAt;
        ReasonForChange = reasonForChange;
        VersionIndex++;
    }

    public void Dismiss(string reviewedBy, string? notes, string reasonForChange, DateTimeOffset reviewedAt)
    {
        ReviewStatus = "DISMISSED";
        ReviewedBy = reviewedBy;
        InvestigatorNotes = notes;
        ReviewedAt = reviewedAt;
        ReasonForChange = reasonForChange;
        VersionIndex++;
    }

    public void Escalate(string reviewedBy, string? notes, string reasonForChange, DateTimeOffset reviewedAt)
    {
        ReviewStatus = "ESCALATED_SAE";
        ReviewedBy = reviewedBy;
        InvestigatorNotes = notes;
        ReviewedAt = reviewedAt;
        ReasonForChange = reasonForChange;
        VersionIndex++;
    }
}
