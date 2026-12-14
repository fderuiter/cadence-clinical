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
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Cadence.Products.Beacon.Consent;

/// <summary>
/// Implements Cadence Beacon multilingual eConsent, server-graded comprehension attestation,
/// cryptographic biometric liveness verification, Part 11 e-signature binding, amendment re-consent gating,
/// and consent withdrawal.
/// </summary>
public sealed partial class BeaconConsentService(
    BeaconWorkflowStore store,
    IGxPClock clock,
    IGxPMerkleAuditService<BeaconDbContext> auditService,
    IGxPESignatureService signatureService,
    IGxPSingleUseTokenStore singleUseTokenStore,
    IGxPBiometricLivenessVerifier biometricLivenessVerifier,
    IOptions<BeaconComprehensionOptions> comprehensionOptions,
    IGxPBiometricLivenessIssuer? biometricLivenessIssuer = null,
    IBeaconBiometricLivenessEvaluator? biometricLivenessEvaluator = null,
    IServiceScopeFactory? serviceScopeFactory = null) : IBeaconConsentService
{
    private readonly BeaconWorkflowStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<BeaconDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPSingleUseTokenStore _singleUseTokenStore = singleUseTokenStore ?? throw new ArgumentNullException(nameof(singleUseTokenStore));
    private readonly IGxPBiometricLivenessVerifier _biometricLivenessVerifier = biometricLivenessVerifier ?? throw new ArgumentNullException(nameof(biometricLivenessVerifier));
    private readonly IOptions<BeaconComprehensionOptions> _comprehensionOptions = comprehensionOptions ?? throw new ArgumentNullException(nameof(comprehensionOptions));
    private readonly IGxPBiometricLivenessIssuer? _biometricLivenessIssuer = biometricLivenessIssuer;
    private readonly IBeaconBiometricLivenessEvaluator? _biometricLivenessEvaluator = biometricLivenessEvaluator;
    private readonly IServiceScopeFactory? _serviceScopeFactory = serviceScopeFactory;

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

        _store.PinTemplate(tenantKey, studyKey, normalized);
        await _auditService.AppendAsync(new GxPAuditEntryInput(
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
            }),
            _clock.UtcNow), cancellationToken).ConfigureAwait(false);

        return normalized;
    }

    public Task<IReadOnlyList<ConsentTemplateSummary>> ListTemplatesAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string? locale = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_store.ListTemplates(tenantKey, studyKey, locale));

    public async Task<ParticipantConsentCaptureOutcome> SubmitConsentAsync(
        GxPCallerContext caller,
        ParticipantConsentSubmissionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ValidateAuthenticatedActor(caller);

        if (caller.IsParticipant
            && !string.Equals(caller.ParticipantSubject, request.ParticipantKey.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.SCOPE_DENIED",
                "Participant caller may only submit consent for their own participant record.", false);
        }

        if (_store.IsIneligible(request.TenantKey, request.StudyKey, request.ParticipantKey))
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.PARTICIPANT_INELIGIBLE",
                "Participant eligibility has been revoked; new consent capture is blocked.", false);
        }

        IReadOnlyList<BeaconConsentRecord> existing = _store.GetConsentRecords(
            request.TenantKey, request.StudyKey, request.ParticipantKey);
        if (existing.Any(static r => string.Equals(r.Status, "Withdrawn", StringComparison.Ordinal)))
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.CONSENT_WITHDRAWN",
                "Consent has been withdrawn; prior signed evidence is preserved and new writes are blocked.", false);
        }

        ConsentTemplateSummary? pinned = _store.FindTemplate(
            request.TenantKey, request.StudyKey, request.TemplateCode, request.ConsentRevision, request.Locale);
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

        DateTimeOffset comprehensionRetainUntil = DateTimeOffset.FromUnixTimeSeconds(comprehensionData.ExpiresAtUnix) + ConsentComprehensionTokenService.ClockSkew;
        string comprehensionUseKey = $"{ConsentComprehensionTokenService.UseStoreKeyPrefix}{comprehensionData.Jti}";
        if (!await _singleUseTokenStore.TryRecordFirstUseAsync(comprehensionUseKey, comprehensionRetainUntil, cancellationToken).ConfigureAwait(false))
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.COMPREHENSION_REPLAYED",
                "Comprehension attestation token has already been consumed.", false);
        }

        DateTimeOffset livenessRetainUntil = DateTimeOffset.FromUnixTimeSeconds(livenessData.ExpiresAtUnix) + GxPAttestationConstants.LivenessClockSkew;
        string livenessUseKey = $"{GxPAttestationConstants.LivenessUseStoreKeyPrefix}{livenessData.Jti}";
        if (!await _singleUseTokenStore.TryRecordFirstUseAsync(livenessUseKey, livenessRetainUntil, cancellationToken).ConfigureAwait(false))
        {
            return new ParticipantConsentCaptureOutcome(
                false, null, "BEACON.LIVENESS_REPLAYED",
                "Biometric liveness attestation token has already been consumed.", false);
        }

        string livenessHash = ComputeSha256Hex(livenessData.Jti.Trim());
        string verifiedSignerDisplayName = !string.IsNullOrWhiteSpace(caller.DisplayName)
            ? caller.DisplayName.Trim()
            : caller.ActorId.Trim();
        Guid recordId = Guid.CreateVersion7();
        int revisionOrdinal = existing.Count + 1;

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

        GxPAuditChainEntry auditEntry = await _auditService.AppendAsync(new GxPAuditEntryInput(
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
                signer_display_name = verifiedSignerDisplayName,
                comprehension_score = comprehensionData.Score,
                liveness_score = recordedLivenessScore,
                liveness_mode = recordedLivenessMode,
                liveness_attested_by = livenessAttestedBy,
                liveness_jti = livenessData.Jti,
            }),
            now), cancellationToken).ConfigureAwait(false);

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

        _store.AddConsentRecord(record);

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
        ArgumentException.ThrowIfNullOrWhiteSpace(templateCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredRevision);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        DateTimeOffset now = _clock.UtcNow;
        var requirement = new BeaconReconsentRequirement
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantKey,
            StudyKey = studyKey,
            ParticipantKey = participantKey,
            TemplateCode = templateCode.Trim(),
            RequiredRevision = requiredRevision.Trim(),
            IsSatisfied = false,
            RequestedAtUtc = now,
            CreatedAt = now.UtcDateTime,
            CreatedBy = caller.ActorId,
            ReasonForChange = reason.Trim(),
            VersionIndex = 1,
        };

        _store.AddReconsentRequirement(requirement);
        await _auditService.AppendAsync(new GxPAuditEntryInput(
            tenantKey,
            caller.ActorId,
            "REQUIRE_RECONSENT",
            "BeaconReconsentRequirement",
            requirement.Id.ToString("D"),
            reason.Trim(),
            JsonSerializer.Serialize(new
            {
                participant_key = participantKey.Value,
                template_code = requirement.TemplateCode,
                required_revision = requirement.RequiredRevision,
            }),
            now), cancellationToken).ConfigureAwait(false);
    }

    public async Task<ParticipantEligibilityStatus> WithdrawConsentAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ValidateAuthenticatedActor(caller);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        DateTimeOffset now = _clock.UtcNow;
        _store.MarkWithdrawn(tenantKey, studyKey, participantKey, now, reason.Trim());
        await _auditService.AppendAsync(new GxPAuditEntryInput(
            tenantKey,
            caller.ActorId,
            "WITHDRAW_CONSENT",
            "BeaconConsentRecord",
            participantKey.ToString(),
            reason.Trim(),
            JsonSerializer.Serialize(new
            {
                participant_key = participantKey.Value,
                withdrawn_at_utc = now,
            }),
            now), cancellationToken).ConfigureAwait(false);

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
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        DateTimeOffset now = _clock.UtcNow;
        _store.MarkIneligible(tenantKey, studyKey, participantKey);
        await _auditService.AppendAsync(new GxPAuditEntryInput(
            tenantKey,
            caller.ActorId,
            "REVOKE_ELIGIBILITY",
            "BeaconParticipantEligibility",
            participantKey.ToString(),
            reason.Trim(),
            JsonSerializer.Serialize(new
            {
                participant_key = participantKey.Value,
                revoked_at_utc = now,
            }),
            now), cancellationToken).ConfigureAwait(false);

        return await GetEligibilityStatusAsync(tenantKey, studyKey, participantKey, cancellationToken).ConfigureAwait(false);
    }

    public Task<ParticipantEligibilityStatus> GetEligibilityStatusAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_store.GetEligibilityStatus(tenantKey, studyKey, participantKey));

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
}
