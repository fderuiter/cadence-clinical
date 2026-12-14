using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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

        ClinicalSiteId? enrolledSite = await ResolveEnrolledSiteAsync(
            request.TenantKey,
            request.StudyKey,
            request.ParticipantKey,
            cancellationToken).ConfigureAwait(false);
        if (enrolledSite is null || enrolledSite.Value.IsEmpty)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.PARTICIPANT_NOT_ENROLLED",
                "Participant is not enrolled in the requested study and site.");
        }

        if (enrolledSite.Value != request.SiteKey)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.SCOPE_DENIED",
                "Requested site_key does not match the participant's enrolled site.");
        }

        if (!CanCallerAccessSite(caller, enrolledSite.Value))
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.SCOPE_DENIED",
                "Staff caller is not authorized for the participant's enrolled site.");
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
        ClinicalSiteId authoritativeSite = enrolledSite.Value;

        if (!_biometricLivenessIssuer.TryIssue(
                request.ParticipantKey.ToString(),
                GxPAttestationConstants.MinimumLivenessAntiSpoofScore,
                request.TenantKey.ToString(),
                caller.ActorId,
                request.StudyKey.ToString(),
                authoritativeSite.ToString(),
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
                site_key = authoritativeSite.Value,
                mode = GxPAttestationConstants.CoordinatorFallbackLivenessMode,
                coordinator_actor = caller.ActorId,
                expires_at_utc = issuedToken.ExpiresAtUtc,
            }),
            now), cancellationToken).ConfigureAwait(false);

        return new ParticipantLivenessVerificationOutcome(
            true,
            0m,
            issuedToken.Token,
            issuedToken.ExpiresAtUtc,
            "VERIFIED");
    }

    private async Task<ClinicalSiteId?> ResolveEnrolledSiteAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken)
    {
        if (_serviceScopeFactory is not null)
        {
            using IServiceScope scope = _serviceScopeFactory.CreateScope();
            BeaconDbContext? db = scope.ServiceProvider.GetService<BeaconDbContext>();
            if (db is not null)
            {
                var subjectId = new BeaconSubjectId(participantKey.Value);
                ClinicalSubject? subject = await db.ClinicalSubjects
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        s => s.TenantId == tenantKey && s.Id == subjectId,
                        cancellationToken)
                    .ConfigureAwait(false);

                subject ??= await db.ClinicalSubjects
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        s => s.TenantId == tenantKey && s.KernelEnrollmentId == participantKey.Value,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (subject is not null)
                {
                    if (!string.Equals(subject.StudyCode.Value, studyKey.ToString(), StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }

                    if (subject.SiteCode is { } siteCode
                        && Guid.TryParse(siteCode.Value, out Guid parsedSiteId)
                        && parsedSiteId != Guid.Empty)
                    {
                        return new ClinicalSiteId(parsedSiteId);
                    }

                    return null;
                }
            }
        }

        return _store.TryResolveEnrolledSite(tenantKey, studyKey, participantKey, out ClinicalSiteId workflowSite)
            ? workflowSite
            : null;
    }

    // Coordinator fallback is an in-person, site-level attestation and intentionally requires an
    // explicit site assignment (enrolled site ID or "*"). Unlike BeaconSubjectService.CanAccessSite
    // and IGxPScopeGuard.CanAccessSite, empty AssignedSites with AssignedStudies = ["*"] is denied.
    private static bool CanCallerAccessSite(GxPCallerContext caller, ClinicalSiteId siteKey)
    {
        if (caller.AssignedSites.Count == 0)
        {
            return false;
        }

        if (caller.AssignedSites.Contains("*"))
        {
            return true;
        }

        return caller.AssignedSites.Contains(siteKey.ToString());
    }
}
