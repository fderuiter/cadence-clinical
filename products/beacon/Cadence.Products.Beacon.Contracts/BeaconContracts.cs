using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

using Cadence.Core.GxP.Identity;
using Cadence.Kernel;

namespace Cadence.Products.Beacon.Contracts;

/// <summary>
/// A localized clause within a pinned electronic informed consent document.
/// </summary>
/// <param name="ClauseId">Stable clause identifier.</param>
/// <param name="Title">Plain-language clause heading.</param>
/// <param name="Text">Approved localized clause body text.</param>
/// <param name="VersionIndex">Clause revision number.</param>
public sealed record ConsentClause(
    string ClauseId,
    string Title,
    string Text,
    int VersionIndex = 1);

/// <summary>
/// A comprehension check question presented to a participant without exposing the server-held expected answer key.
/// </summary>
/// <param name="Id">Stable question identifier.</param>
/// <param name="Text">Localized question prompt.</param>
/// <param name="Options">Allowed selectable answer options.</param>
public sealed record ConsentComprehensionQuestion(
    string Id,
    string Text,
    IReadOnlyList<string> Options);

/// <summary>
/// Pinned summary of a localized electronic informed consent template version.
/// </summary>
/// <param name="TemplateCode">Canonical template identifier.</param>
/// <param name="ConsentRevision">Version identifier pinned at signing time.</param>
/// <param name="Locale">BCP-47 locale tag presented to the participant.</param>
/// <param name="ProtocolVersion">Protocol version bound to the consent document.</param>
/// <param name="DocumentDigestSha256">SHA-256 digest of the canonical localized consent text.</param>
/// <param name="MinimumComprehensionScore">Minimum required comprehension score between 0 and 100.</param>
/// <param name="RequiresReconsent">Indicates whether this revision gates clinical workflows pending re-consent.</param>
/// <param name="PublishedAtUtc">UTC timestamp when this revision was published.</param>
/// <param name="ComprehensionAnswerKey">Optional server-held comprehension quiz answer key (question ID to expected answer).</param>
/// <param name="TemplateTitle">Optional participant-facing localized consent title.</param>
/// <param name="Clauses">Optional localized consent clauses presented to the participant.</param>
/// <param name="ComprehensionQuestions">Optional localized comprehension questions (without answer keys).</param>
/// <param name="ChangeSummary">Optional plain-language protocol amendment summary for re-consent.</param>
public sealed record ConsentTemplateSummary(
    string TemplateCode,
    string ConsentRevision,
    string Locale,
    string ProtocolVersion,
    string DocumentDigestSha256,
    int MinimumComprehensionScore,
    bool RequiresReconsent,
    DateTimeOffset PublishedAtUtc,
    IReadOnlyDictionary<string, string>? ComprehensionAnswerKey = null,
    string? TemplateTitle = null,
    IReadOnlyList<ConsentClause>? Clauses = null,
    IReadOnlyList<ConsentComprehensionQuestion>? ComprehensionQuestions = null,
    string? ChangeSummary = null);

/// <summary>
/// Participant-safe localized consent template returned by the isolated participant edge (excludes server answer keys).
/// </summary>
/// <param name="TemplateCode">Canonical template identifier.</param>
/// <param name="TemplateTitle">Participant-facing localized document title.</param>
/// <param name="ConsentRevision">Pinned consent revision identifier.</param>
/// <param name="Locale">Resolved BCP-47 locale tag.</param>
/// <param name="ProtocolVersion">Protocol version bound to the consent document.</param>
/// <param name="DocumentDigestSha256">Canonical SHA-256 digest of the localized consent document.</param>
/// <param name="MinimumComprehensionScore">Minimum required comprehension score (0-100).</param>
/// <param name="RequiresReconsent">Indicates whether this revision requires amendment re-consent.</param>
/// <param name="PublishedAtUtc">UTC timestamp when this revision was published.</param>
/// <param name="SupportedLocales">BCP-47 locales available for this study's consent template.</param>
/// <param name="Clauses">Localized consent clauses.</param>
/// <param name="Questions">Localized comprehension questions (answer keys excluded).</param>
/// <param name="ChangeSummary">Optional plain-language summary of amendment changes.</param>
/// <param name="TenantKey">Authoritative server-derived tenant GUID.</param>
/// <param name="StudyKey">Authoritative server-derived study GUID.</param>
/// <param name="SiteKey">Optional authoritative server-derived site GUID when resolved from participant scope or enrollment.</param>
public sealed record ParticipantConsentTemplate(
    string TemplateCode,
    string TemplateTitle,
    string ConsentRevision,
    string Locale,
    string ProtocolVersion,
    string DocumentDigestSha256,
    int MinimumComprehensionScore,
    bool RequiresReconsent,
    DateTimeOffset PublishedAtUtc,
    IReadOnlyList<string> SupportedLocales,
    IReadOnlyList<ConsentClause> Clauses,
    IReadOnlyList<ConsentComprehensionQuestion> Questions,
    string? ChangeSummary = null,
    [property: JsonPropertyName("tenant_id")] TenantId? TenantKey = null,
    [property: JsonPropertyName("study_id")] StudyId? StudyKey = null,
    [property: JsonPropertyName("site_id")] SiteId? SiteKey = null);

/// <summary>
/// Request payload for an authorized staff coordinator to issue a single-use, 15-minute scope-bound
/// biometric liveness fallback token when a participant cannot complete live camera verification.
/// </summary>
/// <param name="TenantKey">Authoritative staff caller tenant identifier.</param>
/// <param name="StudyKey">Typed study identifier.</param>
/// <param name="SiteKey">Typed site identifier.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="Reason">Mandatory regulatory reason documented for coordinator fallback issuance.</param>
public sealed record CoordinatorLivenessFallbackRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    ClinicalParticipantId ParticipantKey,
    string Reason);

/// <summary>
/// Service-layer result of staff coordinator liveness fallback issuance carrying only staging receipt metadata.
/// The raw single-use liveness token is encrypted and stored server-side for participant claiming and is never returned to staff callers.
/// </summary>
/// <param name="Issued">True when the single-use fallback attestation was staged for participant claiming.</param>
/// <param name="FallbackId">Unique identifier of the staged fallback record when <paramref name="Issued"/> is true.</param>
/// <param name="LivenessJti">Unique liveness token identifier (<c>jti</c>) for 1:1 audit correlation when <paramref name="Issued"/> is true.</param>
/// <param name="ExpiresAtUtc">UTC expiry timestamp (15 minutes from issue) when <paramref name="Issued"/> is true.</param>
/// <param name="Status">Machine-readable issuance status (STAGED, REJECTED, or UNAVAILABLE).</param>
/// <param name="FailureCode">Optional machine-readable failure code when rejected or unavailable.</param>
/// <param name="FailureDetail">Optional human-readable guidance when rejected or unavailable.</param>
public sealed record CoordinatorLivenessFallbackIssueOutcome(
    bool Issued,
    Guid? FallbackId,
    string? LivenessJti,
    DateTimeOffset? ExpiresAtUtc,
    string Status,
    string? FailureCode = null,
    string? FailureDetail = null);

/// <summary>
/// HTTP response receipt returned to staff coordinators after staging a single-use liveness fallback attestation.
/// Intentionally excludes the raw liveness token so it remains server-side until claimed once by the participant.
/// </summary>
/// <param name="Issued">True when the fallback attestation was staged for participant claiming.</param>
/// <param name="FallbackId">Unique identifier of the staged fallback record.</param>
/// <param name="LivenessJti">Unique liveness token identifier (<c>jti</c>) recorded on the GxP audit trail.</param>
/// <param name="ExpiresAtUtc">UTC expiry timestamp (15 minutes from issue).</param>
/// <param name="Status">Machine-readable issuance status (STAGED).</param>
public sealed record CoordinatorLivenessFallbackIssueReceipt(
    bool Issued,
    Guid FallbackId,
    string LivenessJti,
    DateTimeOffset ExpiresAtUtc,
    string Status);

/// <summary>
/// Request payload for participant-scoped camera liveness verification on the isolated participant edge.
/// </summary>
/// <param name="TenantKey">Typed tenant identifier.</param>
/// <param name="StudyKey">Typed study identifier.</param>
/// <param name="SiteKey">Typed site identifier.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="VideoFrames">Base64-encoded PNG, JPEG, or WebP frames processed strictly in temporary memory.</param>
/// <param name="ChallengeId">Optional liveness challenge identifier.</param>
public sealed record ParticipantLivenessVerificationRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    ClinicalParticipantId ParticipantKey,
    IReadOnlyList<string> VideoFrames,
    string? ChallengeId = null);

/// <summary>
/// Result of participant-scoped camera liveness verification carrying a single-use 15-minute attestation token when verified.
/// </summary>
/// <param name="IsLive">True when anti-spoof verification passed.</param>
/// <param name="AntiSpoofScore">Anti-spoof confidence score between 0 and 1.</param>
/// <param name="LivenessToken">Single-use HMAC-SHA256 liveness attestation token when verified.</param>
/// <param name="ExpiresAtUtc">UTC expiry timestamp (15 minutes from issue) when verified.</param>
/// <param name="Status">Machine-readable verification status (VERIFIED, REJECTED, or UNAVAILABLE).</param>
/// <param name="FailureCode">Optional machine-readable failure code.</param>
/// <param name="FailureDetail">Optional human-readable guidance when rejected or unavailable.</param>
public sealed record ParticipantLivenessVerificationOutcome(
    bool IsLive,
    decimal AntiSpoofScore,
    string? LivenessToken,
    DateTimeOffset? ExpiresAtUtc,
    string Status,
    string? FailureCode = null,
    string? FailureDetail = null);

/// <summary>
/// Request payload for server-graded participant consent comprehension quiz attempts.
/// </summary>
/// <param name="TenantKey">Typed tenant identifier.</param>
/// <param name="StudyKey">Typed study identifier.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="TemplateCode">Pinned template code.</param>
/// <param name="ConsentRevision">Pinned consent revision.</param>
/// <param name="Locale">BCP-47 locale tag presented to the participant.</param>
/// <param name="DocumentDigestSha256">SHA-256 digest of the exact consent document presented.</param>
/// <param name="Answers">Submitted comprehension answers keyed by question identifier.</param>
public sealed record ParticipantComprehensionAttemptRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalParticipantId ParticipantKey,
    string TemplateCode,
    string ConsentRevision,
    string Locale,
    string DocumentDigestSha256,
    IReadOnlyDictionary<string, string> Answers);

/// <summary>
/// Server-graded comprehension attempt result carrying a signed attestation token when the threshold is met.
/// </summary>
/// <param name="Passed">True when the server-computed score met or exceeded the template minimum.</param>
/// <param name="Score">Server-computed comprehension score between 0 and 100.</param>
/// <param name="MinimumRequiredScore">Minimum score required by the pinned consent template.</param>
/// <param name="AttestationToken">Short-lived single-use HMAC-SHA256 comprehension attestation token when <paramref name="Passed"/> is true.</param>
/// <param name="ExpiresAtUtc">UTC expiry timestamp of <paramref name="AttestationToken"/> when issued.</param>
/// <param name="FailureCode">Machine-readable failure code when rejected.</param>
/// <param name="FailureDetail">Human-readable remediation detail when rejected.</param>
/// <param name="RemediationRequired">True when the participant can remediate and retry the comprehension quiz.</param>
public sealed record ParticipantComprehensionAttemptOutcome(
    bool Passed,
    int Score,
    int MinimumRequiredScore,
    string? AttestationToken,
    DateTimeOffset? ExpiresAtUtc,
    string? FailureCode,
    string? FailureDetail,
    bool RemediationRequired);

/// <summary>
/// Request payload for participant electronic consent submission with server-signed comprehension and biometric liveness attestations.
/// </summary>
/// <param name="TenantKey">Typed tenant identifier.</param>
/// <param name="StudyKey">Typed study identifier.</param>
/// <param name="SiteKey">Typed site identifier.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="TemplateCode">Pinned template code.</param>
/// <param name="ConsentRevision">Pinned consent revision.</param>
/// <param name="Locale">BCP-47 locale tag signed by the participant.</param>
/// <param name="ComprehensionAttestationToken">Single-use server-signed comprehension attestation token.</param>
/// <param name="LivenessAttestationToken">Single-use HMAC-SHA256 biometric liveness attestation token.</param>
/// <param name="SigningIntent">Explicit 21 CFR Part 11 signing meaning.</param>
/// <param name="DocumentDigestSha256">SHA-256 digest of the exact consent document presented.</param>
public sealed record ParticipantConsentSubmissionRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    ClinicalParticipantId ParticipantKey,
    string TemplateCode,
    string ConsentRevision,
    string Locale,
    string ComprehensionAttestationToken,
    string LivenessAttestationToken,
    string SigningIntent,
    string DocumentDigestSha256);

/// <summary>
/// Confirmed electronic consent capture receipt bound to a 21 CFR Part 11 electronic signature.
/// </summary>
/// <param name="ConsentRecordId">Unique Beacon consent record identifier.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="TemplateCode">Signed template code.</param>
/// <param name="ConsentRevision">Signed consent revision.</param>
/// <param name="Locale">Signed BCP-47 locale.</param>
/// <param name="SignatureReceiptId">Electronic signature receipt identifier.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash proving tamper-evident persistence.</param>
/// <param name="SignedAtUtc">UTC timestamp recorded via the clinical clock.</param>
/// <param name="Status">Current consent lifecycle status (Active or Withdrawn).</param>
public sealed record ParticipantConsentConfirmation(
    Guid ConsentRecordId,
    ClinicalParticipantId ParticipantKey,
    string TemplateCode,
    string ConsentRevision,
    string Locale,
    string SignatureReceiptId,
    string AuditBlockHash,
    DateTimeOffset SignedAtUtc,
    string Status);

/// <summary>
/// Outcome of attempting to capture participant consent, including comprehension remediation guidance.
/// </summary>
/// <param name="Succeeded">True when consent was captured and cryptographically bound.</param>
/// <param name="Confirmation">Confirmation receipt when <paramref name="Succeeded"/> is true.</param>
/// <param name="FailureCode">Machine-readable failure code when rejected.</param>
/// <param name="FailureDetail">Human-readable remediation detail when rejected.</param>
/// <param name="RemediationRequired">True when the participant can retry after comprehension remediation.</param>
public sealed record ParticipantConsentCaptureOutcome(
    bool Succeeded,
    ParticipantConsentConfirmation? Confirmation,
    string? FailureCode,
    string? FailureDetail,
    bool RemediationRequired);

/// <summary>
/// Envelope representing an offline eCOA/ePRO or consent submission replayed by the participant portal.
/// </summary>
/// <param name="IdempotencyKey">Client-generated stable idempotency key for deduplication.</param>
/// <param name="ConsentRevision">Consent revision under which the offline payload was captured.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="CapturedAtUtc">UTC timestamp when the offline entry was captured on device.</param>
/// <param name="PayloadHash">Deterministic hash of the canonical clinical payload.</param>
/// <param name="Locale">BCP-47 locale tag active during capture.</param>
public sealed record OfflineSubmissionEnvelope(
    string IdempotencyKey,
    string ConsentRevision,
    ClinicalParticipantId ParticipantKey,
    DateTimeOffset CapturedAtUtc,
    string PayloadHash,
    string Locale);

/// <summary>
/// Server confirmation or rejection result for a replayed offline submission envelope.
/// </summary>
/// <param name="Accepted">True when the submission was recorded or matched an existing idempotent receipt.</param>
/// <param name="WasDuplicateReplay">True when an existing attributable receipt was returned without creating a duplicate.</param>
/// <param name="ReceiptId">Unique receipt identifier for the attributable record.</param>
/// <param name="IdempotencyKey">Echoed idempotency key.</param>
/// <param name="ConsentRevision">Echoed consent revision.</param>
/// <param name="ConfirmedAtUtc">UTC timestamp when the server confirmed the submission.</param>
/// <param name="StatusCode">HTTP status semantic (200, 201, 403, or 409).</param>
/// <param name="DenialCode">Machine-readable denial reason when <paramref name="Accepted"/> is false.</param>
/// <param name="DenialDetail">Human-readable denial explanation when <paramref name="Accepted"/> is false.</param>
public sealed record OfflineSubmissionResult(
    bool Accepted,
    bool WasDuplicateReplay,
    Guid? ReceiptId,
    string IdempotencyKey,
    string ConsentRevision,
    DateTimeOffset ConfirmedAtUtc,
    int StatusCode,
    string? DenialCode,
    string? DenialDetail);

/// <summary>
/// Current participant consent and eligibility status evaluated per request.
/// </summary>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="IsEligible">True when the participant remains eligible for study participation.</param>
/// <param name="HasActiveConsent">True when an active non-withdrawn consent exists.</param>
/// <param name="IsWithdrawn">True when consent has been withdrawn.</param>
/// <param name="ActiveConsentRevision">Latest signed consent revision, if any.</param>
/// <param name="PendingReconsentRevisions">Amendment revisions requiring re-consent before further clinical writes.</param>
/// <param name="PriorSignedEvidenceCount">Count of preserved historical signed consent records.</param>
public sealed record ParticipantEligibilityStatus(
    ClinicalParticipantId ParticipantKey,
    bool IsEligible,
    bool HasActiveConsent,
    bool IsWithdrawn,
    string? ActiveConsentRevision,
    IReadOnlyList<string> PendingReconsentRevisions,
    int PriorSignedEvidenceCount);
