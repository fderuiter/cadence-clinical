using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Beacon.Contracts;

/// <summary>Evaluation status returned by <see cref="IBeaconBiometricLivenessEvaluator"/>.</summary>
public enum BeaconBiometricLivenessVerdictStatus
{
    /// <summary>Anti-spoof verification passed.</summary>
    Verified,

    /// <summary>Anti-spoof verification rejected the submitted frames.</summary>
    Rejected,

    /// <summary>No anti-spoof verification provider is currently available.</summary>
    Unavailable,
}

/// <summary>Decoded ephemeral camera frame passed in temporary memory to <see cref="IBeaconBiometricLivenessEvaluator"/>.</summary>
/// <param name="MediaType">Validated image media type (image/png, image/jpeg, or image/webp).</param>
/// <param name="ImageBytes">Temporary pooled image bytes, zeroed immediately after verification.</param>
public readonly record struct BeaconBiometricFrameInput(string MediaType, ReadOnlyMemory<byte> ImageBytes);

/// <summary>Anti-spoof verification input evaluated for a participant consent liveness check.</summary>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="TenantKey">Typed tenant identifier.</param>
/// <param name="StudyKey">Typed study identifier.</param>
/// <param name="SiteKey">Typed site identifier.</param>
/// <param name="ChallengeId">Optional liveness challenge identifier.</param>
/// <param name="Frames">Decoded ephemeral camera frames.</param>
public sealed record BeaconBiometricLivenessCheck(
    ClinicalParticipantId ParticipantKey,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string? ChallengeId,
    IReadOnlyList<BeaconBiometricFrameInput> Frames);

/// <summary>Result of evaluating participant camera frames for biometric liveness.</summary>
/// <param name="Status">Evaluation verdict status.</param>
/// <param name="AntiSpoofScore">Anti-spoof confidence score between 0 and 1.</param>
/// <param name="Reason">Optional diagnostic reason when rejected or unavailable.</param>
public sealed record BeaconBiometricLivenessVerdict(
    BeaconBiometricLivenessVerdictStatus Status,
    decimal AntiSpoofScore,
    string? Reason = null)
{
    /// <summary>True when anti-spoof verification passed and meets the minimum GxP threshold.</summary>
    public bool IsVerified => Status == BeaconBiometricLivenessVerdictStatus.Verified
        && AntiSpoofScore >= GxPAttestationConstants.MinimumLivenessAntiSpoofScore;
}

/// <summary>Internal anti-spoof liveness verifier port invoked by the participant-edge liveness proxy.</summary>
public interface IBeaconBiometricLivenessEvaluator
{
    /// <summary>Evaluates decoded ephemeral camera frames strictly in memory and returns an anti-spoof verdict.</summary>
    Task<BeaconBiometricLivenessVerdict> EvaluateAsync(
        BeaconBiometricLivenessCheck check,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Public contract for Cadence Beacon multilingual eConsent, re-consent gating, and withdrawal workflows.
/// </summary>
public interface IBeaconConsentService
{
    /// <summary>
    /// Pins or updates a localized consent template revision for a study.
    /// </summary>
    /// <param name="caller">Authenticated staff caller context.</param>
    /// <param name="tenantKey">Typed tenant identifier.</param>
    /// <param name="studyKey">Typed study identifier.</param>
    /// <param name="template">Localized consent template summary to pin.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The pinned template summary.</returns>
    Task<ConsentTemplateSummary> PinTemplateAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ConsentTemplateSummary template,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns pinned consent templates available for the requested study and optional locale.
    /// </summary>
    /// <param name="tenantKey">Typed tenant identifier.</param>
    /// <param name="studyKey">Typed study identifier.</param>
    /// <param name="locale">Optional BCP-47 locale filter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Matching pinned consent templates.</returns>
    Task<IReadOnlyList<ConsentTemplateSummary>> ListTemplatesAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string? locale = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the participant-safe localized consent template for a study and locale without exposing answer keys.
    /// </summary>
    /// <param name="caller">Authenticated participant caller context.</param>
    /// <param name="tenantKey">Typed tenant identifier.</param>
    /// <param name="studyKey">Typed study identifier.</param>
    /// <param name="locale">Requested BCP-47 locale tag.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Localized participant consent template, or null if no template is pinned.</returns>
    Task<ParticipantConsentTemplate?> GetParticipantConsentTemplateAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string? locale = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates submitted camera frames in temporary memory, delegates anti-spoof verification,
    /// and issues a participant-bound, single-use 15-minute liveness attestation token.
    /// </summary>
    /// <param name="caller">Authenticated participant caller context.</param>
    /// <param name="request">Participant liveness verification request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Liveness verification outcome carrying a signed token or actionable failure status.</returns>
    Task<ParticipantLivenessVerificationOutcome> VerifyParticipantLivenessAsync(
        GxPCallerContext caller,
        ParticipantLivenessVerificationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stages a 15-minute, single-use, scope-bound biometric liveness attestation token in <c>coordinator_fallback</c>
    /// mode on behalf of an authorized staff coordinator after verifying participant eligibility and consent state.
    /// Returns only receipt metadata (<c>issued</c>, <c>fallback_id</c>, <c>liveness_jti</c>, <c>expires_at_utc</c>)
    /// while keeping the raw token encrypted server-side for the participant's single-use claim.
    /// </summary>
    /// <param name="caller">Authenticated staff caller context.</param>
    /// <param name="request">Coordinator fallback issuance request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Issuance outcome carrying staging receipt metadata or rejection details without exposing the raw token.</returns>
    Task<CoordinatorLivenessFallbackIssueOutcome> IssueCoordinatorLivenessFallbackAsync(
        GxPCallerContext caller,
        CoordinatorLivenessFallbackRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically verifies participant scope and eligibility, consumes a pending single-use 15-minute
    /// coordinator liveness fallback attestation staged in schema <c>beacon</c>, and returns the signed token.
    /// </summary>
    /// <param name="caller">Authenticated participant caller context.</param>
    /// <param name="tenantKey">Typed tenant identifier.</param>
    /// <param name="studyKey">Typed study identifier.</param>
    /// <param name="participantKey">Typed participant identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Liveness attestation outcome carrying the claimed token or rejection metadata.</returns>
    Task<ParticipantLivenessVerificationOutcome> ClaimCoordinatorLivenessFallbackAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Grades participant comprehension quiz answers against the pinned template's server-held answer key
    /// and mints a short-lived, single-use signed comprehension attestation token when the threshold is met.
    /// </summary>
    /// <param name="caller">Authenticated participant caller context.</param>
    /// <param name="request">Comprehension attempt submission request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Grading outcome with signed attestation token or remediation guidance.</returns>
    Task<ParticipantComprehensionAttemptOutcome> SubmitComprehensionAttemptAsync(
        GxPCallerContext caller,
        ParticipantComprehensionAttemptRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Captures participant electronic consent after enforcing template pinning, comprehension attestation,
    /// single-use biometric liveness attestation, and 21 CFR Part 11 signature binding.
    /// </summary>
    /// <param name="caller">Authenticated participant or authorized staff caller context.</param>
    /// <param name="request">Consent submission request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="verifiedSigTokenId">Optional host-verified single-use step-up signature token identifier for Part 11 audit attribution.</param>
    /// <returns>Capture outcome containing either the confirmation receipt or remediation/rejection metadata.</returns>
    Task<ParticipantConsentCaptureOutcome> SubmitConsentAsync(
        GxPCallerContext caller,
        ParticipantConsentSubmissionRequest request,
        CancellationToken cancellationToken = default,
        string? verifiedSigTokenId = null);

    /// <summary>
    /// Registers an amendment re-consent requirement gating a participant until the target revision is signed.
    /// </summary>
    /// <param name="caller">Authenticated staff caller context.</param>
    /// <param name="tenantKey">Typed tenant identifier.</param>
    /// <param name="studyKey">Typed study identifier.</param>
    /// <param name="participantKey">Typed participant identifier.</param>
    /// <param name="templateCode">Target consent template code.</param>
    /// <param name="requiredRevision">Amendment consent revision required.</param>
    /// <param name="reason">Regulatory reason for the amendment re-consent requirement.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task RequireReconsentAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string templateCode,
        string requiredRevision,
        string reason,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Withdraws participant consent while preserving all prior signed consent evidence and blocking future writes.
    /// </summary>
    /// <param name="caller">Authenticated participant or authorized staff caller context.</param>
    /// <param name="tenantKey">Typed tenant identifier.</param>
    /// <param name="studyKey">Typed study identifier.</param>
    /// <param name="participantKey">Typed participant identifier.</param>
    /// <param name="reason">Recorded reason for consent withdrawal.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="verifiedSigTokenId">Optional host-verified single-use step-up signature token identifier for Part 11 audit attribution.</param>
    /// <returns>Updated participant eligibility status reflecting withdrawal.</returns>
    Task<ParticipantEligibilityStatus> WithdrawConsentAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string reason,
        CancellationToken cancellationToken = default,
        string? verifiedSigTokenId = null);

    /// <summary>
    /// Marks a participant ineligible (e.g., screen failure or discontinuation), blocking new and replayed writes.
    /// </summary>
    /// <param name="caller">Authenticated staff caller context.</param>
    /// <param name="tenantKey">Typed tenant identifier.</param>
    /// <param name="studyKey">Typed study identifier.</param>
    /// <param name="participantKey">Typed participant identifier.</param>
    /// <param name="reason">Reason for eligibility revocation.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated participant eligibility status.</returns>
    Task<ParticipantEligibilityStatus> RevokeEligibilityAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string reason,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Evaluates current participant consent, re-consent gate, and eligibility status.
    /// </summary>
    /// <param name="tenantKey">Typed tenant identifier.</param>
    /// <param name="studyKey">Typed study identifier.</param>
    /// <param name="participantKey">Typed participant identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Current eligibility and consent status.</returns>
    Task<ParticipantEligibilityStatus> GetEligibilityStatusAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Public contract for idempotent offline eCOA/ePRO submission replay with per-request scope revalidation.
/// </summary>
public interface IBeaconOfflineReplayService
{
    /// <summary>
    /// Processes an offline submission envelope with server-side idempotency deduplication and per-request
    /// participant scope, active consent, re-consent gate, and eligibility revalidation.
    /// </summary>
    /// <param name="caller">Authenticated participant caller context.</param>
    /// <param name="tenantKey">Typed tenant identifier.</param>
    /// <param name="studyKey">Typed study identifier.</param>
    /// <param name="envelope">Offline submission envelope.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Confirmation receipt (or duplicate replay receipt) or 403/409 denial.</returns>
    Task<OfflineSubmissionResult> ProcessOfflineSubmissionAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        OfflineSubmissionEnvelope envelope,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns attributable offline submission receipts recorded for a participant (bounded to default server page size).
    /// </summary>
    /// <param name="tenantKey">Typed tenant identifier.</param>
    /// <param name="studyKey">Typed study identifier.</param>
    /// <param name="participantKey">Typed participant identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Recorded offline submission results.</returns>
    Task<IReadOnlyList<OfflineSubmissionResult>> ListReceiptsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns a bounded keyset-paginated page of attributable offline submission receipts recorded for a participant.
    /// </summary>
    /// <param name="tenantKey">Typed tenant identifier.</param>
    /// <param name="studyKey">Typed study identifier.</param>
    /// <param name="participantKey">Typed participant identifier.</param>
    /// <param name="limit">Optional page size clamped to 1..200 (default 50).</param>
    /// <param name="cursor">Optional opaque keyset pagination cursor.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Paginated slice of offline submission receipts.</returns>
    Task<BeaconPage<OfflineSubmissionResult>> ListReceiptsPageAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        int? limit = null,
        string? cursor = null,
        CancellationToken cancellationToken = default);
}
