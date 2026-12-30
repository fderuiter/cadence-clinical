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
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Cadence.Products.Beacon.Consent;

/// <summary>
/// Implements Cadence Beacon multilingual eConsent, server-graded comprehension attestation,
/// cryptographic biometric liveness verification, Part 11 e-signature binding, amendment re-consent gating,
/// and consent withdrawal backed by PostgreSQL schema <c>beacon</c>.
/// </summary>
public sealed partial class BeaconConsentService(
    BeaconDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<BeaconDbContext> auditService,
    IGxPESignatureService signatureService,
    IGxPSingleUseTokenStore singleUseTokenStore,
    IGxPBiometricLivenessVerifier biometricLivenessVerifier,
    IOptions<BeaconComprehensionOptions> comprehensionOptions,
    IGxPBiometricLivenessIssuer? biometricLivenessIssuer = null,
    IBeaconBiometricLivenessEvaluator? biometricLivenessEvaluator = null) : IBeaconConsentService
{
    private readonly BeaconDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly BeaconEligibilityGate _gate = new(db ?? throw new ArgumentNullException(nameof(db)));
    private readonly BeaconStaffSiteScopeGuard _siteScopeGuard = new(db ?? throw new ArgumentNullException(nameof(db)));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<BeaconDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPSingleUseTokenStore _singleUseTokenStore = singleUseTokenStore ?? throw new ArgumentNullException(nameof(singleUseTokenStore));
    private readonly IGxPBiometricLivenessVerifier _biometricLivenessVerifier = biometricLivenessVerifier ?? throw new ArgumentNullException(nameof(biometricLivenessVerifier));
    private readonly IOptions<BeaconComprehensionOptions> _comprehensionOptions = comprehensionOptions ?? throw new ArgumentNullException(nameof(comprehensionOptions));
    private readonly IGxPBiometricLivenessIssuer? _biometricLivenessIssuer = biometricLivenessIssuer;
    private readonly IBeaconBiometricLivenessEvaluator? _biometricLivenessEvaluator = biometricLivenessEvaluator;

    public async Task<ConsentTemplateSummary> PinTemplateAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ConsentTemplateSummary template,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(template);
        ValidateAuthenticatedActor(caller);

        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            throw new ArgumentException("TenantKey and StudyKey must be non-empty.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(template.TemplateCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(template.ConsentRevision);
        ArgumentException.ThrowIfNullOrWhiteSpace(template.Locale);
        ArgumentException.ThrowIfNullOrWhiteSpace(template.DocumentDigestSha256);

        ConsentTemplateSummary normalized = template with
        {
            TemplateCode = template.TemplateCode.Trim(),
            ConsentRevision = template.ConsentRevision.Trim(),
            Locale = template.Locale.Trim(),
            ProtocolVersion = template.ProtocolVersion.Trim(),
            DocumentDigestSha256 = template.DocumentDigestSha256.Trim(),
            PublishedAtUtc = _clock.UtcNow,
        };

        await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            await StageTemplateUpsertAsync(caller, tenantKey, studyKey, normalized, ct).ConfigureAwait(false);
            return await _auditService.StageAppendAsync(_db, new GxPAuditEntryInput(
                tenantKey,
                caller.ActorId,
                "PIN_CONSENT_TEMPLATE",
                "BeaconConsentTemplate",
                $"{normalized.TemplateCode}:{normalized.ConsentRevision}:{normalized.Locale}",
                "Pin localized consent template revision",
                JsonSerializer.Serialize(new
                {
                    study_key = studyKey.Value,
                    template_code = normalized.TemplateCode,
                    revision = normalized.ConsentRevision,
                    locale = normalized.Locale,
                    digest = normalized.DocumentDigestSha256,
                    requires_reconsent = normalized.RequiresReconsent,
                }),
                _clock.UtcNow), ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        return normalized;
    }

    public async Task<IReadOnlyList<ConsentTemplateSummary>> ListTemplatesAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string? locale = null,
        CancellationToken cancellationToken = default)
    {
        List<BeaconConsentTemplate> rows = await _db.ConsentTemplates
            .AsNoTracking()
            .Where(t => t.TenantId == tenantKey && t.StudyKey == studyKey)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. rows
            .Where(t => string.IsNullOrWhiteSpace(locale) || string.Equals(t.Locale, locale.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.TemplateCode, StringComparer.Ordinal)
            .ThenBy(t => t.ConsentRevision, StringComparer.Ordinal)
            .ThenBy(t => t.Locale, StringComparer.Ordinal)
            .Select(MapTemplateSummary)];
    }

    public async Task<ParticipantConsentCaptureOutcome> SubmitConsentAsync(
        GxPCallerContext caller,
        ParticipantConsentSubmissionRequest request,
        CancellationToken cancellationToken = default,
        string? verifiedSigTokenId = null)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ValidateAuthenticatedActor(caller);

        if (caller.IsParticipant
            && (!string.Equals(caller.ParticipantSubject, request.ParticipantKey.ToString(), StringComparison.OrdinalIgnoreCase)
                || !BeaconStudyScopeGuard.IsParticipantAuthorizedForStudy(caller, request.TenantKey, request.StudyKey)))
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.SCOPE_DENIED",
                "Participant caller is not authorized for the requested study or participant record.", false);
        }

        ParticipantEligibilityStatus initialStatus = await _gate
            .EvaluateEligibilityAsync(request.TenantKey, request.StudyKey, request.ParticipantKey, acquireLock: false, cancellationToken)
            .ConfigureAwait(false);
        if (!initialStatus.IsEligible)
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.PARTICIPANT_INELIGIBLE",
                "Participant eligibility has been revoked; new consent capture is blocked.", false);
        }

        if (initialStatus.IsWithdrawn)
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.CONSENT_WITHDRAWN",
                "Consent has been withdrawn; prior signed evidence is preserved and new writes are blocked.", false);
        }

        ConsentTemplateSummary? pinned = await FindTemplateAsync(
            request.TenantKey, request.StudyKey, request.TemplateCode, request.ConsentRevision, request.Locale, cancellationToken)
            .ConfigureAwait(false);
        if (pinned is null)
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.TEMPLATE_NOT_PINNED",
                "Requested localized consent template revision is not pinned for this study.", false);
        }

        if (!string.Equals(pinned.DocumentDigestSha256, request.DocumentDigestSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.DIGEST_MISMATCH",
                "Submitted document digest does not match the pinned localized consent revision.", false);
        }

        DateTimeOffset now = _clock.UtcNow;
        byte[] comprehensionKey = _comprehensionOptions.Value.DecodeKey();
        if (!ConsentComprehensionTokenService.VerifyToken(
                request.ComprehensionAttestationToken,
                request.ParticipantKey.ToString(),
                request.TenantKey.ToString(),
                request.StudyKey.ToString(),
                pinned.TemplateCode,
                pinned.ConsentRevision,
                pinned.Locale,
                pinned.DocumentDigestSha256,
                comprehensionKey,
                now,
                out ConsentComprehensionTokenData? comprehensionData)
            || comprehensionData is null)
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.COMPREHENSION_INVALID",
                "Valid server-signed comprehension attestation token bound to the pinned consent document is required.", false);
        }

        if (comprehensionData.Score < pinned.MinimumComprehensionScore)
        {
            await AuditComprehensionFailureAsync(request.TenantKey, caller.ActorId, request.ParticipantKey, pinned, comprehensionData.Score, now, cancellationToken).ConfigureAwait(false);
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.COMPREHENSION_FAILED",
                $"Comprehension score {comprehensionData.Score} is below required minimum {pinned.MinimumComprehensionScore}. Complete remediation and retry.",
                true);
        }

        bool livenessValid = _biometricLivenessVerifier.TryVerify(
            request.LivenessAttestationToken,
            request.ParticipantKey.ToString(),
            request.TenantKey.ToString(),
            request.StudyKey.ToString(),
            request.SiteKey.ToString(),
            now,
            out GxPBiometricLivenessClaims? livenessData,
            out _);
        if (!livenessValid || livenessData is null)
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.LIVENESS_FAILED",
                "Valid biometric liveness attestation meeting anti-spoof threshold and scope bindings is required.", false);
        }

        string recordedLivenessMode = string.IsNullOrWhiteSpace(livenessData.Mode)
            ? GxPAttestationConstants.CameraLivenessMode
            : livenessData.Mode.Trim();
        bool isCoordinatorFallback = string.Equals(
            recordedLivenessMode,
            GxPAttestationConstants.CoordinatorFallbackLivenessMode,
            StringComparison.OrdinalIgnoreCase);
        string? livenessAttestedBy = isCoordinatorFallback && !string.IsNullOrWhiteSpace(livenessData.IssuerId)
            ? livenessData.IssuerId.Trim()
            : null;
        if (isCoordinatorFallback && livenessAttestedBy is null)
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.LIVENESS_FAILED",
                "Coordinator liveness fallback attestation must identify the issuing coordinator.", false);
        }

        decimal? recordedLivenessScore = isCoordinatorFallback ? null : livenessData.AntiSpoofScore;

        string livenessHash = ComputeSha256Hex(livenessData.Jti.Trim());
        string verifiedSignerDisplayName = !string.IsNullOrWhiteSpace(caller.DisplayName)
            ? caller.DisplayName.Trim()
            : caller.ActorId.Trim();
        Guid recordId = Guid.CreateVersion7();

        async Task<ParticipantConsentCaptureOutcome> StageConsentAsync(CancellationToken ct)
        {
            ParticipantEligibilityStatus lockedStatus = await _gate
                .EvaluateEligibilityAsync(request.TenantKey, request.StudyKey, request.ParticipantKey, acquireLock: true, ct)
                .ConfigureAwait(false);
            if (!lockedStatus.IsEligible)
            {
                return new ParticipantConsentCaptureOutcome(
                    false, null, "BEACON.PARTICIPANT_INELIGIBLE",
                    "Participant eligibility has been revoked; new consent capture is blocked.", false);
            }

            if (lockedStatus.IsWithdrawn)
            {
                return new ParticipantConsentCaptureOutcome(
                    false, null, "BEACON.CONSENT_WITHDRAWN",
                    "Consent has been withdrawn; prior signed evidence is preserved and new writes are blocked.", false);
            }

            await RecordAttestationUsesAsync(comprehensionData, livenessData, ct).ConfigureAwait(false);

            int revisionOrdinal = lockedStatus.PriorSignedEvidenceCount + 1;
            GxPSignatureReceipt signatureReceipt = _signatureService.Sign(new GxPSignatureRequest(
                request.TenantKey,
                caller.ActorId,
                verifiedSignerDisplayName,
                request.SigningIntent,
                "BeaconConsentRecord",
                recordId.ToString("D"),
                revisionOrdinal,
                pinned.DocumentDigestSha256,
                $"Participant consent capture for {pinned.TemplateCode} {pinned.ConsentRevision} ({pinned.Locale})"));

            string? normalizedSigTokenId = string.IsNullOrWhiteSpace(verifiedSigTokenId) ? null : verifiedSigTokenId.Trim();
            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(_db, new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                "CAPTURE_CONSENT",
                "BeaconConsentRecord",
                recordId.ToString("D"),
                $"Signed consent {pinned.TemplateCode} revision {pinned.ConsentRevision}",
                JsonSerializer.Serialize(new
                {
                    participant_key = request.ParticipantKey.Value,
                    template_code = pinned.TemplateCode,
                    revision = pinned.ConsentRevision,
                    locale = pinned.Locale,
                    signature_id = signatureReceipt.SignatureId,
                    sig_token_id = normalizedSigTokenId,
                    signer_display_name = verifiedSignerDisplayName,
                    comprehension_score = comprehensionData.Score,
                    liveness_score = recordedLivenessScore,
                    liveness_mode = recordedLivenessMode,
                    liveness_attested_by = livenessAttestedBy,
                    liveness_jti = livenessData.Jti,
                }),
                now), ct).ConfigureAwait(false);

            var record = new BeaconConsentRecord
            {
                Id = recordId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                SiteKey = request.SiteKey,
                ParticipantKey = request.ParticipantKey,
                TemplateCode = pinned.TemplateCode,
                ConsentRevision = pinned.ConsentRevision,
                Locale = pinned.Locale,
                ComprehensionScore = comprehensionData.Score,
                LivenessScore = recordedLivenessScore,
                LivenessMode = recordedLivenessMode,
                LivenessAttestedBy = livenessAttestedBy,
                LivenessTokenHash = livenessHash,
                DocumentDigestSha256 = pinned.DocumentDigestSha256,
                SignatureReceiptId = signatureReceipt.SignatureId.ToString("D"),
                AuditBlockHash = auditEntry.BlockHash,
                Status = "Active",
                SignedAtUtc = now,
                CreatedAt = now.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = "Initial participant consent capture",
                VersionIndex = 1,
            };

            _db.ConsentRecords.Add(record);
            await _gate.SatisfyReconsentAsync(
                record,
                pinned.ProtocolVersion,
                "Satisfied via signed participant consent capture",
                ct).ConfigureAwait(false);

            var confirmation = new ParticipantConsentConfirmation(
                record.Id,
                record.ParticipantKey,
                record.TemplateCode,
                record.ConsentRevision,
                record.Locale,
                record.SignatureReceiptId,
                record.AuditBlockHash,
                record.SignedAtUtc,
                record.Status);

            return new ParticipantConsentCaptureOutcome(true, confirmation, null, null, false);
        }

        try
        {
            return await _db.ExecuteGxPProductWriteAsync(StageConsentAsync, cancellationToken).ConfigureAwait(false);
        }
        catch (AttestationReplayedException replayed)
        {
            return new ParticipantConsentCaptureOutcome(false, null, replayed.FailureCode, replayed.Message, false);
        }
    }

    /// <summary>
    /// Records both attestations as used in the open consent write, so a consent that isn't stored uses neither. The
    /// refusal is thrown because returning it would commit the use of the other attestation.
    /// </summary>
    private async Task RecordAttestationUsesAsync(
        ConsentComprehensionTokenData comprehension,
        GxPBiometricLivenessClaims liveness,
        CancellationToken ct)
    {
        DateTimeOffset comprehensionRetainUntil = DateTimeOffset.FromUnixTimeSeconds(comprehension.ExpiresAtUnix) + ConsentComprehensionTokenService.ClockSkew;
        string comprehensionUseKey = $"{ConsentComprehensionTokenService.UseStoreKeyPrefix}{comprehension.Jti}";
        if (!await _singleUseTokenStore.TryRecordFirstUseInWriteAsync(_db, comprehensionUseKey, comprehensionRetainUntil, ct).ConfigureAwait(false))
        {
            throw new AttestationReplayedException(
                "BEACON.COMPREHENSION_REPLAYED",
                "Comprehension attestation token has already been consumed.");
        }

        DateTimeOffset livenessRetainUntil = DateTimeOffset.FromUnixTimeSeconds(liveness.ExpiresAtUnix) + GxPAttestationConstants.LivenessClockSkew;
        string livenessUseKey = $"{GxPAttestationConstants.LivenessUseStoreKeyPrefix}{liveness.Jti}";
        if (!await _singleUseTokenStore.TryRecordFirstUseInWriteAsync(_db, livenessUseKey, livenessRetainUntil, ct).ConfigureAwait(false))
        {
            throw new AttestationReplayedException(
                "BEACON.LIVENESS_REPLAYED",
                "Biometric liveness attestation token has already been consumed.");
        }
    }

    public async Task RequireReconsentAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string templateCode,
        string requiredRevision,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ValidateAuthenticatedActor(caller);
        await _siteScopeGuard.EnsureStaffCanAccessParticipantAsync(caller, tenantKey, studyKey, participantKey, cancellationToken).ConfigureAwait(false);
        ArgumentException.ThrowIfNullOrWhiteSpace(templateCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredRevision);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        DateTimeOffset now = _clock.UtcNow;
        string trimmedTemplate = templateCode.Trim();
        string trimmedRevision = requiredRevision.Trim();
        string trimmedReason = reason.Trim();

        await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            BeaconParticipantIdentity participant = await _gate.ResolveIdentityAsync(tenantKey, studyKey, participantKey, ct).ConfigureAwait(false);
            Guid requirementId = await _gate
                .RequireReconsentAsync(participant, trimmedTemplate, trimmedRevision, caller.ActorId, trimmedReason, now, ct)
                .ConfigureAwait(false);

            return await _auditService.StageAppendAsync(_db, new GxPAuditEntryInput(
                tenantKey,
                caller.ActorId,
                "REQUIRE_RECONSENT",
                "BeaconReconsentRequirement",
                requirementId.ToString("D"),
                trimmedReason,
                JsonSerializer.Serialize(new
                {
                    participant_key = participantKey.Value,
                    template_code = trimmedTemplate,
                    required_revision = trimmedRevision,
                }),
                now), ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ParticipantEligibilityStatus> WithdrawConsentAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string reason,
        CancellationToken cancellationToken = default,
        string? verifiedSigTokenId = null)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ValidateAuthenticatedActor(caller);
        BeaconStudyScopeGuard.EnsureParticipantAuthorizedForStudy(caller, tenantKey, studyKey, participantKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        DateTimeOffset now = _clock.UtcNow;
        string trimmedReason = reason.Trim();
        string? normalizedSigTokenId = string.IsNullOrWhiteSpace(verifiedSigTokenId) ? null : verifiedSigTokenId.Trim();

        await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            await _gate.RecordWithdrawalAsync(tenantKey, studyKey, participantKey, caller.ActorId, trimmedReason, now, ct)
                .ConfigureAwait(false);

            return await _auditService.StageAppendAsync(_db, new GxPAuditEntryInput(
                tenantKey,
                caller.ActorId,
                "WITHDRAW_CONSENT",
                "BeaconConsentRecord",
                participantKey.ToString(),
                trimmedReason,
                JsonSerializer.Serialize(new
                {
                    participant_key = participantKey.Value,
                    withdrawn_at_utc = now,
                    sig_token_id = normalizedSigTokenId,
                }),
                now), ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        return await GetEligibilityStatusAsync(tenantKey, studyKey, participantKey, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ParticipantEligibilityStatus> RevokeEligibilityAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ValidateAuthenticatedActor(caller);
        await _siteScopeGuard.EnsureStaffCanAccessParticipantAsync(caller, tenantKey, studyKey, participantKey, cancellationToken).ConfigureAwait(false);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        DateTimeOffset now = _clock.UtcNow;
        string trimmedReason = reason.Trim();

        await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            await _gate.RevokeEligibilityAsync(tenantKey, studyKey, participantKey, caller.ActorId, trimmedReason, now, ct)
                .ConfigureAwait(false);

            return await _auditService.StageAppendAsync(_db, new GxPAuditEntryInput(
                tenantKey,
                caller.ActorId,
                "REVOKE_ELIGIBILITY",
                "BeaconParticipantEligibility",
                participantKey.ToString(),
                trimmedReason,
                JsonSerializer.Serialize(new
                {
                    participant_key = participantKey.Value,
                    revoked_at_utc = now,
                }),
                now), ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        return await GetEligibilityStatusAsync(tenantKey, studyKey, participantKey, cancellationToken).ConfigureAwait(false);
    }

    public Task<ParticipantEligibilityStatus> GetEligibilityStatusAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken = default) =>
        _gate.EvaluateEligibilityAsync(tenantKey, studyKey, participantKey, acquireLock: false, cancellationToken);

    private static void ValidateAuthenticatedActor(GxPCallerContext caller)
    {
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("An authenticated non-system caller identity is required.");
        }
    }

    private static string ComputeSha256Hex(string value)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexStringLower(hash);
    }

    private sealed class AttestationReplayedException(string failureCode, string message) : InvalidOperationException(message)
    {
        public string FailureCode { get; } = failureCode;
    }
}
