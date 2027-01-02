using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Consent;

public sealed partial class BeaconConsentService
{
    private const int FallbackNonceBytes = 12;
    private const int FallbackTagBytes = 16;
    private static readonly byte[] FallbackKeyInfo = Encoding.UTF8.GetBytes("cadence.beacon.coordinator_fallback_token.v1");

    public async Task<CoordinatorLivenessFallbackIssueOutcome> IssueCoordinatorLivenessFallbackAsync(
        GxPCallerContext caller,
        CoordinatorLivenessFallbackRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ValidateAuthenticatedActor(caller);

        if (caller.IsParticipant)
        {
            return new CoordinatorLivenessFallbackIssueOutcome(
                false, null, null, null, "REJECTED", "BEACON.SCOPE_DENIED",
                "Participant callers cannot issue coordinator liveness fallback tokens.");
        }

        if (request.TenantKey.IsEmpty
            || request.StudyKey.IsEmpty
            || request.SiteKey.IsEmpty
            || request.ParticipantKey.IsEmpty)
        {
            return new CoordinatorLivenessFallbackIssueOutcome(
                false, null, null, null, "REJECTED", "BEACON.LIVENESS_FALLBACK_INVALID",
                "TenantKey, StudyKey, SiteKey, and ParticipantKey must be non-empty.");
        }

        if (request.TenantKey != caller.TenantId)
        {
            return new CoordinatorLivenessFallbackIssueOutcome(
                false, null, null, null, "REJECTED", "BEACON.SCOPE_DENIED",
                "Coordinator fallback request tenant does not match the authenticated staff tenant.");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return new CoordinatorLivenessFallbackIssueOutcome(
                false, null, null, null, "REJECTED", "BEACON.LIVENESS_FALLBACK_REASON_REQUIRED",
                "A documented reason is required when issuing a coordinator liveness fallback attestation.");
        }

        ClinicalSiteId? enrolledSite = await _gate.ResolveEnrolledSiteAsync(
            request.TenantKey,
            request.StudyKey,
            request.ParticipantKey,
            cancellationToken).ConfigureAwait(false);
        if (enrolledSite is null || enrolledSite.Value.IsEmpty)
        {
            return new CoordinatorLivenessFallbackIssueOutcome(
                false, null, null, null, "REJECTED", "BEACON.PARTICIPANT_NOT_ENROLLED",
                "Participant is not enrolled in the requested study and site.");
        }

        if (enrolledSite.Value != request.SiteKey)
        {
            return new CoordinatorLivenessFallbackIssueOutcome(
                false, null, null, null, "REJECTED", "BEACON.SCOPE_DENIED",
                "Requested site_key does not match the participant's enrolled site.");
        }

        if (!CanCallerAccessSite(caller, enrolledSite.Value))
        {
            return new CoordinatorLivenessFallbackIssueOutcome(
                false, null, null, null, "REJECTED", "BEACON.SCOPE_DENIED",
                "Staff caller is not authorized for the participant's enrolled site.");
        }

        if (_biometricLivenessIssuer is null)
        {
            return new CoordinatorLivenessFallbackIssueOutcome(
                false, null, null, null, "UNAVAILABLE", "BEACON.LIVENESS_UNAVAILABLE",
                "Biometric liveness token issuer is unavailable.");
        }

        DateTimeOffset now = _clock.UtcNow;
        string trimmedReason = request.Reason.Trim();
        ClinicalSiteId authoritativeSite = enrolledSite.Value;

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            ParticipantEligibilityStatus status = await _gate
                .EvaluateEligibilityAsync(request.TenantKey, request.StudyKey, request.ParticipantKey, acquireLock: true, ct)
                .ConfigureAwait(false);

            if (!status.IsEligible)
            {
                return new CoordinatorLivenessFallbackIssueOutcome(
                    false, null, null, null, "REJECTED", "BEACON.PARTICIPANT_INELIGIBLE",
                    "Participant eligibility has been revoked; coordinator liveness fallback is blocked.");
            }

            if (status.IsWithdrawn)
            {
                return new CoordinatorLivenessFallbackIssueOutcome(
                    false, null, null, null, "REJECTED", "BEACON.CONSENT_WITHDRAWN",
                    "Consent has been withdrawn; coordinator liveness fallback is blocked.");
            }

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
                || issuedToken is null
                || string.IsNullOrWhiteSpace(issuedToken.Jti))
            {
                return new CoordinatorLivenessFallbackIssueOutcome(
                    false, null, null, null, "UNAVAILABLE", "BEACON.LIVENESS_UNAVAILABLE",
                    issueError ?? "Biometric liveness token issuer is unavailable.");
            }

            string livenessJti = issuedToken.Jti.Trim();
            string protectedPayload = ProtectFallbackToken(
                issuedToken.Token,
                request.TenantKey,
                request.StudyKey,
                authoritativeSite,
                request.ParticipantKey,
                livenessJti);

            List<BeaconCoordinatorLivenessFallback> priorPending = await _db.CoordinatorLivenessFallbacks
                .Where(f => f.TenantId == request.TenantKey
                    && f.StudyKey == request.StudyKey
                    && f.ParticipantKey == request.ParticipantKey
                    && f.ConsumedAtUtc == null
                    && f.SupersededAtUtc == null)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            foreach (BeaconCoordinatorLivenessFallback prior in priorPending)
            {
                prior.SupersededAtUtc = now;
                prior.ReasonForChange = "Superseded by newer coordinator liveness fallback attestation";
                prior.VersionIndex++;
            }

            var stagedFallback = new BeaconCoordinatorLivenessFallback
            {
                Id = Guid.CreateVersion7(),
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                SiteKey = authoritativeSite,
                ParticipantKey = request.ParticipantKey,
                LivenessJti = livenessJti,
                ProtectedTokenPayload = protectedPayload,
                CoordinatorActorId = caller.ActorId,
                IssuedAtUtc = now,
                ExpiresAtUtc = issuedToken.ExpiresAtUtc,
                CreatedAt = now.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = trimmedReason,
                VersionIndex = 1,
            };

            _db.CoordinatorLivenessFallbacks.Add(stagedFallback);

            await _auditService.StageAppendAsync(_db, new GxPAuditEntryInput(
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
                    liveness_jti = livenessJti,
                    expires_at_utc = issuedToken.ExpiresAtUtc,
                }),
                now), ct).ConfigureAwait(false);

            return new CoordinatorLivenessFallbackIssueOutcome(
                Issued: true,
                FallbackId: stagedFallback.Id,
                LivenessJti: livenessJti,
                ExpiresAtUtc: issuedToken.ExpiresAtUtc,
                Status: "STAGED");
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ParticipantLivenessVerificationOutcome> ClaimCoordinatorLivenessFallbackAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ValidateAuthenticatedActor(caller);

        if (!caller.IsParticipant
            || tenantKey.IsEmpty
            || studyKey.IsEmpty
            || participantKey.IsEmpty
            || tenantKey != caller.TenantId
            || !string.Equals(caller.ParticipantSubject, participantKey.ToString(), StringComparison.OrdinalIgnoreCase)
            || !BeaconStudyScopeGuard.IsParticipantAuthorizedForStudy(caller, tenantKey, studyKey))
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.SCOPE_DENIED",
                "Participant caller is not authorized to claim coordinator liveness fallback for this scope.");
        }

        ClinicalSiteId? enrolledSite = await _gate
            .ResolveEnrolledSiteAsync(tenantKey, studyKey, participantKey, cancellationToken)
            .ConfigureAwait(false);
        if (enrolledSite is null || enrolledSite.Value.IsEmpty)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.PARTICIPANT_NOT_ENROLLED",
                "Participant site enrollment is incomplete; contact your study coordinator.");
        }

        ClinicalSiteId authoritativeSite = enrolledSite.Value;
        DateTimeOffset now = _clock.UtcNow;

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            ParticipantEligibilityStatus status = await _gate
                .EvaluateEligibilityAsync(tenantKey, studyKey, participantKey, acquireLock: true, ct)
                .ConfigureAwait(false);

            if (!status.IsEligible)
            {
                return new ParticipantLivenessVerificationOutcome(
                    false, 0m, null, null, "REJECTED", "BEACON.PARTICIPANT_INELIGIBLE",
                    "Participant eligibility has been revoked; coordinator liveness fallback claim is blocked.");
            }

            if (status.IsWithdrawn)
            {
                return new ParticipantLivenessVerificationOutcome(
                    false, 0m, null, null, "REJECTED", "BEACON.CONSENT_WITHDRAWN",
                    "Consent has been withdrawn; coordinator liveness fallback claim is blocked.");
            }

            List<BeaconCoordinatorLivenessFallback> pendingCandidates = await _db.CoordinatorLivenessFallbacks
                .Where(f => f.TenantId == tenantKey
                    && f.StudyKey == studyKey
                    && f.SiteKey == authoritativeSite
                    && f.ParticipantKey == participantKey
                    && f.ConsumedAtUtc == null
                    && f.SupersededAtUtc == null)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            BeaconCoordinatorLivenessFallback? pending = pendingCandidates
                .OrderByDescending(f => f.IssuedAtUtc)
                .ThenByDescending(f => f.Id)
                .FirstOrDefault();

            if (pending is null)
            {
                bool alreadyConsumed = await _db.CoordinatorLivenessFallbacks
                    .AnyAsync(f => f.TenantId == tenantKey
                        && f.StudyKey == studyKey
                        && f.SiteKey == authoritativeSite
                        && f.ParticipantKey == participantKey
                        && f.ConsumedAtUtc != null
                        && f.SupersededAtUtc == null, ct)
                    .ConfigureAwait(false);

                if (alreadyConsumed)
                {
                    return new ParticipantLivenessVerificationOutcome(
                        false, 0m, null, null, "REJECTED", "BEACON.LIVENESS_FALLBACK_ALREADY_CONSUMED",
                        "This coordinator verification has already been claimed. Ask your study coordinator to issue a new verification if needed.");
                }

                return new ParticipantLivenessVerificationOutcome(
                    false, 0m, null, null, "REJECTED", "BEACON.LIVENESS_FALLBACK_NOT_FOUND",
                    "No pending coordinator verification was found. Ask your study coordinator to confirm your identity first.");
            }

            if (pending.ExpiresAtUtc <= now)
            {
                pending.ConsumedAtUtc = now;
                pending.ReasonForChange = "Coordinator liveness fallback attestation expired before claim";
                pending.VersionIndex++;
                return new ParticipantLivenessVerificationOutcome(
                    false, 0m, null, null, "REJECTED", "BEACON.LIVENESS_FALLBACK_EXPIRED",
                    "The coordinator verification window has expired. Please ask your study coordinator to issue a new verification.");
            }

            if (!TryUnprotectFallbackToken(
                    pending.ProtectedTokenPayload,
                    tenantKey,
                    studyKey,
                    authoritativeSite,
                    participantKey,
                    pending.LivenessJti,
                    out string? plaintextToken)
                || string.IsNullOrWhiteSpace(plaintextToken))
            {
                return new ParticipantLivenessVerificationOutcome(
                    false, 0m, null, null, "UNAVAILABLE", "BEACON.LIVENESS_UNAVAILABLE",
                    "Coordinator verification attestation could not be decrypted.");
            }

            pending.ConsumedAtUtc = now;
            pending.ReasonForChange = "Claimed by participant for informed consent signing";
            pending.VersionIndex++;

            await _auditService.StageAppendAsync(_db, new GxPAuditEntryInput(
                tenantKey,
                caller.ActorId,
                "LIVENESS_COORDINATOR_FALLBACK_CLAIMED",
                "BeaconConsentAttempt",
                participantKey.ToString(),
                "Participant claimed pending coordinator liveness fallback attestation",
                JsonSerializer.Serialize(new
                {
                    study_key = studyKey.Value,
                    site_key = authoritativeSite.Value,
                    mode = GxPAttestationConstants.CoordinatorFallbackLivenessMode,
                    coordinator_actor = pending.CoordinatorActorId,
                    liveness_jti = pending.LivenessJti,
                    expires_at_utc = pending.ExpiresAtUtc,
                }),
                now), ct).ConfigureAwait(false);

            return new ParticipantLivenessVerificationOutcome(
                true,
                0m,
                plaintextToken,
                pending.ExpiresAtUtc,
                "VERIFIED");
        }, cancellationToken).ConfigureAwait(false);
    }

    private string ProtectFallbackToken(
        string rawToken,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        ClinicalParticipantId participantKey,
        string livenessJti)
    {
        byte[] masterKey = _comprehensionOptions.Value.DecodeKey();
        byte[] key = new byte[32];
        byte[] plaintext = Encoding.UTF8.GetBytes(rawToken);
        byte[] nonce = RandomNumberGenerator.GetBytes(FallbackNonceBytes);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[FallbackTagBytes];
        byte[] aad = BuildFallbackTokenAad(tenantKey, studyKey, siteKey, participantKey, livenessJti);

        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, key, salt: [], info: FallbackKeyInfo);
            using var aes = new AesGcm(key, FallbackTagBytes);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);

            byte[] packed = new byte[FallbackNonceBytes + FallbackTagBytes + ciphertext.Length];
            nonce.CopyTo(packed, 0);
            tag.CopyTo(packed, FallbackNonceBytes);
            ciphertext.CopyTo(packed, FallbackNonceBytes + FallbackTagBytes);
            return $"v1:{Convert.ToBase64String(packed)}";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(masterKey);
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private bool TryUnprotectFallbackToken(
        string protectedPayload,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        ClinicalParticipantId participantKey,
        string livenessJti,
        out string? rawToken)
    {
        rawToken = null;
        if (string.IsNullOrWhiteSpace(protectedPayload)
            || !protectedPayload.StartsWith("v1:", StringComparison.Ordinal))
        {
            return false;
        }

        byte[] packed;
        try
        {
            packed = Convert.FromBase64String(protectedPayload[3..]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (packed.Length <= FallbackNonceBytes + FallbackTagBytes)
        {
            return false;
        }

        byte[] masterKey = _comprehensionOptions.Value.DecodeKey();
        byte[] key = new byte[32];
        byte[] plaintext = new byte[packed.Length - FallbackNonceBytes - FallbackTagBytes];
        byte[] aad = BuildFallbackTokenAad(tenantKey, studyKey, siteKey, participantKey, livenessJti);

        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, key, salt: [], info: FallbackKeyInfo);
            using var aes = new AesGcm(key, FallbackTagBytes);
            aes.Decrypt(
                packed.AsSpan(0, FallbackNonceBytes),
                packed.AsSpan(FallbackNonceBytes + FallbackTagBytes),
                packed.AsSpan(FallbackNonceBytes, FallbackTagBytes),
                plaintext,
                aad);
            rawToken = Encoding.UTF8.GetString(plaintext);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(masterKey);
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static byte[] BuildFallbackTokenAad(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        ClinicalParticipantId participantKey,
        string livenessJti) =>
        Encoding.UTF8.GetBytes(
            $"cadence.beacon.coordinator_fallback_token.v1|{tenantKey.Value:D}|{studyKey.Value:D}|{siteKey.Value:D}|{participantKey.Value:D}|{livenessJti}");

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
