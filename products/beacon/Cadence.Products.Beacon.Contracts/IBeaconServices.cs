using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Beacon.Contracts;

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
    /// <returns>Capture outcome containing either the confirmation receipt or remediation/rejection metadata.</returns>
    Task<ParticipantConsentCaptureOutcome> SubmitConsentAsync(
        GxPCallerContext caller,
        ParticipantConsentSubmissionRequest request,
        CancellationToken cancellationToken = default);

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
    /// <returns>Updated participant eligibility status reflecting withdrawal.</returns>
    Task<ParticipantEligibilityStatus> WithdrawConsentAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string reason,
        CancellationToken cancellationToken = default);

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
    /// Returns all attributable offline submission receipts recorded for a participant.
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
}
