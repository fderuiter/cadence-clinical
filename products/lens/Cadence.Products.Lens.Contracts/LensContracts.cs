using System;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Lens.Contracts;

/// <summary>A study-specific laboratory reference interval and optional site or demographic constraints.</summary>
public sealed record LensReferenceRangeRequest(
    ClinicalStudyId StudyKey,
    ClinicalSiteId? SiteKey,
    string TestCode,
    string Unit,
    decimal? Low,
    decimal? High,
    decimal? CriticalLow,
    decimal? CriticalHigh,
    string ReasonForChange,
    string? LoincCode = null,
    string? Sex = null,
    decimal? MinimumAgeYears = null,
    decimal? MaximumAgeYears = null,
    string? TestName = null,
    string? Source = null,
    string? NormalizedUnit = null);

/// <summary>Applies published reference-range bounds to a central lab observation.</summary>
public sealed record LensLabFlagRequest(
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    ClinicalParticipantId ParticipantKey,
    Guid ObservationRevisionId,
    Guid ReferenceRangeId,
    string TestCode,
    string Unit,
    decimal Value,
    string ReasonForChange,
    string? Sex = null,
    decimal? AgeYears = null);

/// <summary>A reference-range revision or deactivation scoped to the original interval.</summary>
public sealed record LensReferenceRangeRevisionRequest(
    ClinicalStudyId StudyKey,
    ClinicalSiteId? SiteKey,
    long ExpectedVersion,
    string ReasonForChange,
    LensReferenceRangeRequest? Replacement);

/// <summary>Identifies the stored reference interval and its current revision.</summary>
public sealed record LensReferenceRangeSummary(
    Guid Id, long Version, bool IsActive, LensReferenceRangeRequest Interval);

/// <summary>A reproducible classification tied to a specific observation revision and reference range.</summary>
public sealed record LensLabFlag(
    Guid ObservationRevisionId, Guid ReferenceRangeId, LensLabClassification Classification, long RangeVersion);

/// <summary>Reference-range and critical-bound classification.</summary>
public enum LensLabClassification
{
    /// <summary>The result is within the reference interval.</summary>
    Normal,
    /// <summary>The result is below the reference interval.</summary>
    Low,
    /// <summary>The result is above the reference interval.</summary>
    High,
    /// <summary>The result is at or below the critical lower threshold.</summary>
    CriticalLow,
    /// <summary>The result is at or above the critical upper threshold.</summary>
    CriticalHigh,
}

/// <summary>Measurements from one authenticated independent blinded imaging reader.</summary>
public sealed record LensImagingReader(
    string ReaderId,
    decimal SumLongestDiametersMm,
    string OverallResponse,
    bool NewLesionsPresent);

/// <summary>Composes de-identified DICOM source evidence with two independent imaging assessments.</summary>
public sealed record LensImagingReviewRequest(
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    ClinicalParticipantId ParticipantKey,
    Guid ArtifactRevisionId,
    Guid DeidentificationCertificateId,
    Guid AdjudicationSessionId,
    string ReasonForChange);

/// <summary>Resolved immutable imaging evidence and two existing blinded reader assessments.</summary>
public sealed record LensImagingEvidence(
    string ArtifactSha256,
    LensImagingReader ReaderOne,
    LensImagingReader ReaderTwo);

/// <summary>Host-owned port for resolving authorized, verified imaging evidence from the imaging service.</summary>
public interface ILensImagingEvidenceSource
{
    /// <summary>Resolves one scope-checked artifact revision and verifies the certificate and assessment bindings.</summary>
    System.Threading.Tasks.Task<LensImagingEvidence?> FindEvidenceAsync(
        ClinicalTenantId tenantKey,
        LensImagingReviewRequest request,
        System.Threading.CancellationToken cancellationToken);
}

/// <summary>Derived adjudication status and traceable distance from the concordance threshold.</summary>
public sealed record LensImagingReview(Guid ReviewId, bool RequiresChairReview, decimal DiameterDifferencePercent);

/// <summary>References a device measurement revision recorded in Core without duplicating the clinical reading.</summary>
public sealed record LensTelemetryRequest(
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    ClinicalParticipantId ParticipantKey,
    Guid ObservationRevisionId,
    string DeviceIdentifier,
    string Channel,
    DateTimeOffset RecordedAt,
    string ReasonForChange);

/// <summary>Receipt identifying the Lens record and its server-side record time.</summary>
public sealed record LensRecordReceipt(Guid Id, DateTimeOffset RecordedAt);
