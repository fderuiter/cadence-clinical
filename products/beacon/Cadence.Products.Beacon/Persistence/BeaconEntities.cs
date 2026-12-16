using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Beacon.Persistence;

/// <summary>
/// Persisted electronic informed consent record in schema <c>beacon</c>.
/// </summary>
public sealed class BeaconConsentRecord : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalSiteId SiteKey { get; init; }

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string TemplateCode { get; init; } = string.Empty;

    public string ConsentRevision { get; init; } = string.Empty;

    public string Locale { get; init; } = "en-US";

    public int ComprehensionScore { get; init; }

    public decimal? LivenessScore { get; init; }

    public string LivenessMode { get; init; } = "camera";

    public string? LivenessAttestedBy { get; init; }

    public string LivenessTokenHash { get; init; } = string.Empty;

    public string DocumentDigestSha256 { get; init; } = string.Empty;

    public string SignatureReceiptId { get; init; } = string.Empty;

    public string AuditBlockHash { get; init; } = string.Empty;

    public string Status { get; set; } = "Active";

    public DateTimeOffset SignedAtUtc { get; init; }

    public DateTimeOffset? WithdrawnAtUtc { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted idempotent offline eCOA/ePRO submission receipt in schema <c>beacon</c>.
/// </summary>
public sealed class BeaconOfflineSubmissionReceipt : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string IdempotencyKey { get; init; } = string.Empty;

    public string ConsentRevision { get; init; } = string.Empty;

    public string PayloadHash { get; init; } = string.Empty;

    public string Locale { get; init; } = "en-US";

    public DateTimeOffset CapturedAtUtc { get; init; }

    public DateTimeOffset ConfirmedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted amendment re-consent gate in schema <c>beacon</c>.
/// </summary>
public sealed class BeaconReconsentRequirement : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string TemplateCode { get; init; } = string.Empty;

    public string RequiredRevision { get; init; } = string.Empty;

    public bool IsSatisfied { get; set; }

    public DateTimeOffset RequestedAtUtc { get; init; }

    public DateTimeOffset? SatisfiedAtUtc { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Durable participant eligibility and withdrawal anchor in schema <c>beacon</c>.
/// Guarantees withdrawal and eligibility revocations persist even when zero prior consent records exist.
/// </summary>
public sealed class BeaconParticipantEligibility : IGxPAuditable
{
    /// <summary>Surrogate primary key.</summary>
    public Guid Id { get; init; }

    /// <summary>Tenant identifier owning this eligibility anchor.</summary>
    public ClinicalTenantId TenantId { get; init; }

    /// <summary>Study identifier scoped to this eligibility anchor.</summary>
    public ClinicalStudyId StudyKey { get; init; }

    /// <summary>Participant identifier scoped to this eligibility anchor.</summary>
    public ClinicalParticipantId ParticipantKey { get; init; }

    /// <summary>Indicates whether participant consent has been durably withdrawn.</summary>
    public bool IsWithdrawn { get; set; }

    /// <summary>UTC timestamp when consent withdrawal was recorded.</summary>
    public DateTimeOffset? WithdrawnAtUtc { get; set; }

    /// <summary>Documented reason for consent withdrawal.</summary>
    public string? WithdrawalReason { get; set; }

    /// <summary>Indicates whether the participant remains eligible for study activities.</summary>
    public bool IsEligible { get; set; } = true;

    /// <summary>UTC timestamp when participant eligibility was revoked.</summary>
    public DateTimeOffset? RevokedAtUtc { get; set; }

    /// <summary>Documented reason for eligibility revocation.</summary>
    public string? RevocationReason { get; set; }

    /// <summary>UTC creation timestamp.</summary>
    public DateTime CreatedAt { get; init; }

    /// <summary>Authenticated actor who created this record.</summary>
    public string CreatedBy { get; init; } = string.Empty;

    /// <summary>Documented clinical reason for the latest change.</summary>
    public string ReasonForChange { get; set; } = string.Empty;

    /// <summary>Optimistic concurrency version counter.</summary>
    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted localized consent template revision and server-held comprehension answer key in schema <c>beacon</c>.
/// </summary>
public sealed class BeaconConsentTemplate : IGxPAuditable
{
    /// <summary>Surrogate primary key.</summary>
    public Guid Id { get; init; }

    /// <summary>Tenant identifier owning this pinned template.</summary>
    public ClinicalTenantId TenantId { get; init; }

    /// <summary>Study identifier owning this pinned template.</summary>
    public ClinicalStudyId StudyKey { get; init; }

    /// <summary>Template code (for example, <c>ICF-MAIN</c>).</summary>
    public string TemplateCode { get; init; } = string.Empty;

    /// <summary>Consent revision identifier (for example, <c>v1.0</c>).</summary>
    public string ConsentRevision { get; init; } = string.Empty;

    /// <summary>BCP-47 locale tag (for example, <c>en-US</c>).</summary>
    public string Locale { get; init; } = "en-US";

    /// <summary>Associated protocol version tag.</summary>
    public string ProtocolVersion { get; set; } = string.Empty;

    /// <summary>SHA-256 hex digest of the pinned localized consent document.</summary>
    public string DocumentDigestSha256 { get; set; } = string.Empty;

    /// <summary>Minimum comprehension score percentage required to pass.</summary>
    public int MinimumComprehensionScore { get; set; }

    /// <summary>Indicates whether this revision mandates participant re-consent.</summary>
    public bool RequiresReconsent { get; set; }

    /// <summary>UTC timestamp when this template revision was published.</summary>
    public DateTimeOffset PublishedAtUtc { get; set; }

    /// <summary>Optional display title for the consent form.</summary>
    public string? TemplateTitle { get; set; }

    /// <summary>Optional summary of changes for protocol amendments.</summary>
    public string? ChangeSummary { get; set; }

    /// <summary>Serialized JSON array of localized consent clauses.</summary>
    public string ClausesJson { get; set; } = "[]";

    /// <summary>Serialized JSON array of comprehension questions.</summary>
    public string ComprehensionQuestionsJson { get; set; } = "[]";

    /// <summary>Serialized JSON map of server-held comprehension answer keys (never returned to participants).</summary>
    public string? ComprehensionAnswerKeyJson { get; set; }

    /// <summary>UTC creation timestamp.</summary>
    public DateTime CreatedAt { get; init; }

    /// <summary>Authenticated actor who pinned this template.</summary>
    public string CreatedBy { get; init; } = string.Empty;

    /// <summary>Documented reason for pinning or updating this template.</summary>
    public string ReasonForChange { get; set; } = string.Empty;

    /// <summary>Optimistic concurrency version counter.</summary>
    public long VersionIndex { get; set; } = 1;
}
