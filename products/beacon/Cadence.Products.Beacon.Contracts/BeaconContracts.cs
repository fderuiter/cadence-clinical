using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Beacon.Contracts;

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
public sealed record ConsentTemplateSummary(
    string TemplateCode,
    string ConsentRevision,
    string Locale,
    string ProtocolVersion,
    string DocumentDigestSha256,
    int MinimumComprehensionScore,
    bool RequiresReconsent,
    DateTimeOffset PublishedAtUtc);

/// <summary>
/// Request payload for participant electronic consent submission with comprehension and biometric liveness checks.
/// </summary>
/// <param name="TenantKey">Typed tenant identifier.</param>
/// <param name="StudyKey">Typed study identifier.</param>
/// <param name="SiteKey">Typed site identifier.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="TemplateCode">Pinned template code.</param>
/// <param name="ConsentRevision">Pinned consent revision.</param>
/// <param name="Locale">BCP-47 locale tag signed by the participant.</param>
/// <param name="ComprehensionScore">Achieved comprehension score between 0 and 100.</param>
/// <param name="LivenessAttestationToken">Single-use biometric liveness attestation token.</param>
/// <param name="LivenessScore">Anti-spoof liveness confidence score between 0 and 1.</param>
/// <param name="SignerDisplayName">Full legal or verified display name of the signer.</param>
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
    int ComprehensionScore,
    string LivenessAttestationToken,
    decimal LivenessScore,
    string SignerDisplayName,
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
