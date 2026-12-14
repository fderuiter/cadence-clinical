using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;

namespace Cadence.Products.Beacon.Consent;

public sealed partial class BeaconConsentService
{
    public async Task<ParticipantLivenessVerificationOutcome> IssueCoordinatorLivenessFallbackAsync(
        GxPCallerContext caller,
        CoordinatorLivenessFallbackRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ValidateAuthenticatedActor(caller);

        if (caller.IsParticipant)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.SCOPE_DENIED",
                "Participant callers cannot issue coordinator liveness fallback tokens.");
        }

        if (request.TenantKey.IsEmpty
            || request.StudyKey.IsEmpty
            || request.SiteKey.IsEmpty
            || request.ParticipantKey.IsEmpty)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.LIVENESS_FALLBACK_INVALID",
                "TenantKey, StudyKey, SiteKey, and ParticipantKey must be non-empty.");
        }

        if (request.TenantKey != caller.TenantId)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.SCOPE_DENIED",
                "Coordinator fallback request tenant does not match the authenticated staff tenant.");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.LIVENESS_FALLBACK_REASON_REQUIRED",
                "A documented reason is required when issuing a coordinator liveness fallback attestation.");
        }

        if (_store.IsIneligible(request.TenantKey, request.StudyKey, request.ParticipantKey))
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.PARTICIPANT_INELIGIBLE",
                "Participant eligibility has been revoked; coordinator liveness fallback is blocked.");
        }

        IReadOnlyList<BeaconConsentRecord> existing = _store.GetConsentRecords(
            request.TenantKey, request.StudyKey, request.ParticipantKey);
        if (existing.Any(static r => string.Equals(r.Status, "Withdrawn", StringComparison.Ordinal)))
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.CONSENT_WITHDRAWN",
                "Consent has been withdrawn; coordinator liveness fallback is blocked.");
        }

        if (_biometricLivenessIssuer is null)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "UNAVAILABLE", "BEACON.LIVENESS_UNAVAILABLE",
                "Biometric liveness token issuer is unavailable.");
        }

        DateTimeOffset now = _clock.UtcNow;
        string trimmedReason = request.Reason.Trim();
        const decimal CoordinatorFallbackScore = 1.0m;

        if (!_biometricLivenessIssuer.TryIssue(
                request.ParticipantKey.ToString(),
                CoordinatorFallbackScore,
                request.TenantKey.ToString(),
                caller.ActorId,
                request.StudyKey.ToString(),
                request.SiteKey.ToString(),
                now,
                out GxPBiometricLivenessIssuedToken? issuedToken,
                out string? issueError,
                mode: GxPAttestationConstants.CoordinatorFallbackLivenessMode)
            || issuedToken is null)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "UNAVAILABLE", "BEACON.LIVENESS_UNAVAILABLE",
                issueError ?? "Biometric liveness token issuer is unavailable.");
        }

        await _auditService.AppendAsync(new GxPAuditEntryInput(
            request.TenantKey,
            caller.ActorId,
            "LIVENESS_COORDINATOR_FALLBACK_ISSUED",
            "BeaconConsentAttempt",
            request.ParticipantKey.ToString(),
            trimmedReason,
            JsonSerializer.Serialize(new
            {
                study_key = request.StudyKey.Value,
                site_key = request.SiteKey.Value,
                mode = GxPAttestationConstants.CoordinatorFallbackLivenessMode,
                coordinator_actor = caller.ActorId,
                expires_at_utc = issuedToken.ExpiresAtUtc,
            }),
            now), cancellationToken).ConfigureAwait(false);

        return new ParticipantLivenessVerificationOutcome(
            true,
            CoordinatorFallbackScore,
            issuedToken.Token,
            issuedToken.ExpiresAtUtc,
            "VERIFIED");
    }
}
