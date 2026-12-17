using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;

namespace Cadence.Products.Beacon.Consent;

/// <summary>
/// Fail-closed default <see cref="IBeaconBiometricLivenessEvaluator"/> returning <c>Unavailable</c>
/// when no internal anti-spoof liveness verifier is configured.
/// </summary>
public sealed class UnavailableBeaconBiometricLivenessEvaluator : IBeaconBiometricLivenessEvaluator
{
    public static readonly UnavailableBeaconBiometricLivenessEvaluator Instance = new();

    private UnavailableBeaconBiometricLivenessEvaluator()
    {
    }

    public Task<BeaconBiometricLivenessVerdict> EvaluateAsync(
        BeaconBiometricLivenessCheck check,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new BeaconBiometricLivenessVerdict(
            BeaconBiometricLivenessVerdictStatus.Unavailable,
            0m,
            "Biometric liveness verification service is currently unavailable."));
}

public sealed partial class BeaconConsentService
{
    /// <summary>Maximum number of camera frames accepted per participant liveness verification request.</summary>
    public const int MaxLivenessFrameCount = 10;

    /// <summary>Maximum decoded byte size per individual camera frame (2 MiB).</summary>
    public const int MaxLivenessFrameBytes = 2 * 1024 * 1024;

    /// <summary>Maximum cumulative decoded byte size across all camera frames in a single request (8 MiB).</summary>
    public const int MaxLivenessTotalFrameBytes = 8 * 1024 * 1024;

    public async Task<ParticipantConsentTemplate?> GetParticipantConsentTemplateAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string? locale = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ValidateAuthenticatedActor(caller);

        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            throw new ArgumentException("TenantKey and StudyKey must be non-empty.");
        }

        BeaconStudyScopeGuard.EnsureParticipantAuthorizedForStudy(caller, tenantKey, studyKey);

        IReadOnlyList<ConsentTemplateSummary> allStudyTemplates = await ListTemplatesAsync(tenantKey, studyKey, locale: null, cancellationToken)
            .ConfigureAwait(false);
        if (allStudyTemplates.Count == 0)
        {
            return null;
        }

        string requestedLocale = string.IsNullOrWhiteSpace(locale) ? "en" : locale.Trim();
        string[] supportedLocales = [.. allStudyTemplates
            .Select(static t => t.Locale)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static l => l, StringComparer.OrdinalIgnoreCase)];

        ConsentTemplateSummary? selected = SelectLatestTemplateForLocale(allStudyTemplates, requestedLocale)
            ?? SelectLatestTemplateForLocale(allStudyTemplates, "en")
            ?? allStudyTemplates
                .OrderByDescending(static t => t.PublishedAtUtc)
                .ThenByDescending(static t => t.ConsentRevision, StringComparer.Ordinal)
                .FirstOrDefault();

        if (selected is null)
        {
            return null;
        }

        string resolvedTitle = string.IsNullOrWhiteSpace(selected.TemplateTitle)
            ? "Main Informed Consent Form"
            : selected.TemplateTitle.Trim();

        IReadOnlyList<ConsentClause> clauses = selected.Clauses is { Count: > 0 }
            ? selected.Clauses
            : [];
        IReadOnlyList<ConsentComprehensionQuestion> questions = selected.ComprehensionQuestions is { Count: > 0 }
            ? selected.ComprehensionQuestions
            : [];

        Guid? resolvedSiteKey = await ResolveParticipantSiteKeyAsync(caller, tenantKey, studyKey, cancellationToken)
            .ConfigureAwait(false);

        return new ParticipantConsentTemplate(
            TemplateCode: selected.TemplateCode,
            TemplateTitle: resolvedTitle,
            ConsentRevision: selected.ConsentRevision,
            Locale: selected.Locale,
            ProtocolVersion: selected.ProtocolVersion,
            DocumentDigestSha256: selected.DocumentDigestSha256,
            MinimumComprehensionScore: selected.MinimumComprehensionScore,
            RequiresReconsent: selected.RequiresReconsent,
            PublishedAtUtc: selected.PublishedAtUtc,
            SupportedLocales: supportedLocales,
            Clauses: clauses,
            Questions: questions,
            ChangeSummary: selected.ChangeSummary,
            TenantKey: new Cadence.Kernel.TenantId(tenantKey.Value),
            StudyKey: new Cadence.Kernel.StudyId(studyKey.Value),
            SiteKey: resolvedSiteKey.HasValue ? new Cadence.Kernel.SiteId(resolvedSiteKey.Value) : null);
    }

    private async Task<Guid?> ResolveParticipantSiteKeyAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken)
    {
        foreach (string site in caller.AssignedSites)
        {
            if (Guid.TryParse(site, out Guid siteGuid) && siteGuid != Guid.Empty)
            {
                return siteGuid;
            }
        }

        if (Guid.TryParse(caller.ParticipantSubject, out Guid participantGuid) && participantGuid != Guid.Empty)
        {
            ClinicalSiteId? enrolledSite = await _gate
                .ResolveEnrolledSiteAsync(tenantKey, studyKey, new ClinicalParticipantId(participantGuid), cancellationToken)
                .ConfigureAwait(false);
            if (enrolledSite is { IsEmpty: false } siteId)
            {
                return siteId.Value;
            }
        }

        return null;
    }

    public async Task<ParticipantLivenessVerificationOutcome> VerifyParticipantLivenessAsync(
        GxPCallerContext caller,
        ParticipantLivenessVerificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ValidateAuthenticatedActor(caller);

        if (caller.IsParticipant
            && (!string.Equals(caller.ParticipantSubject, request.ParticipantKey.ToString(), StringComparison.OrdinalIgnoreCase)
                || !BeaconStudyScopeGuard.IsParticipantAuthorizedForStudy(caller, request.TenantKey, request.StudyKey)))
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.SCOPE_DENIED",
                "Participant caller is not authorized for the requested study or participant record.");
        }

        ParticipantEligibilityStatus status = await _gate
            .EvaluateEligibilityAsync(request.TenantKey, request.StudyKey, request.ParticipantKey, acquireLock: false, cancellationToken)
            .ConfigureAwait(false);

        if (!status.IsEligible)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.PARTICIPANT_INELIGIBLE",
                "Participant eligibility has been revoked; biometric liveness verification is blocked.");
        }

        if (status.IsWithdrawn)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.CONSENT_WITHDRAWN",
                "Consent has been withdrawn; biometric liveness verification is blocked.");
        }

        if (request.VideoFrames is null || request.VideoFrames.Count == 0)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0.15m, null, null, "REJECTED", "BEACON.LIVENESS_FRAMES_REQUIRED",
                "At least one camera frame is required for liveness verification.");
        }

        if (request.VideoFrames.Count > MaxLivenessFrameCount)
        {
            return new ParticipantLivenessVerificationOutcome(
                false, 0m, null, null, "REJECTED", "BEACON.LIVENESS_FRAMES_INVALID",
                $"At most {MaxLivenessFrameCount} camera frames are permitted per liveness check.");
        }

        var rentedBuffers = new List<byte[]>(request.VideoFrames.Count);
        var decodedFrames = new List<BeaconBiometricFrameInput>(request.VideoFrames.Count);
        DateTimeOffset now = _clock.UtcNow;

        try
        {
            if (!TryDecodeAndValidateFrames(request.VideoFrames, rentedBuffers, decodedFrames, out string validationError))
            {
                return new ParticipantLivenessVerificationOutcome(
                    false, 0m, null, null, "REJECTED", "BEACON.LIVENESS_FRAMES_INVALID",
                    validationError);
            }

            IBeaconBiometricLivenessEvaluator evaluator = _biometricLivenessEvaluator ?? UnavailableBeaconBiometricLivenessEvaluator.Instance;
            var check = new BeaconBiometricLivenessCheck(
                request.ParticipantKey,
                request.TenantKey,
                request.StudyKey,
                request.SiteKey,
                request.ChallengeId,
                decodedFrames);

            BeaconBiometricLivenessVerdict verdict = await evaluator
                .EvaluateAsync(check, cancellationToken)
                .ConfigureAwait(false);

            if (verdict.Status == BeaconBiometricLivenessVerdictStatus.Unavailable)
            {
                return new ParticipantLivenessVerificationOutcome(
                    false, 0m, null, null, "UNAVAILABLE", "BEACON.LIVENESS_UNAVAILABLE",
                    verdict.Reason ?? "Live camera identity verification is currently unavailable. Please contact your study coordinator.");
            }

            if (!verdict.IsVerified)
            {
                decimal rejectedScore = Math.Clamp(verdict.AntiSpoofScore, 0m, 1m);
                await _auditService.AppendAsync(new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "LIVENESS_CHECK_FAILED",
                    "BeaconConsentAttempt",
                    request.ParticipantKey.ToString(),
                    "Participant biometric liveness check did not meet anti-spoof threshold",
                    JsonSerializer.Serialize(new
                    {
                        study_key = request.StudyKey.Value,
                        site_key = request.SiteKey.Value,
                        anti_spoof_score = rejectedScore,
                    }),
                    now), cancellationToken).ConfigureAwait(false);

                return new ParticipantLivenessVerificationOutcome(
                    false, rejectedScore, null, null, "REJECTED", "BEACON.LIVENESS_FAILED",
                    verdict.Reason ?? "Camera liveness check did not pass. Please try again or contact your study coordinator.");
            }

            if (_biometricLivenessIssuer is null)
            {
                return new ParticipantLivenessVerificationOutcome(
                    false, 0m, null, null, "UNAVAILABLE", "BEACON.LIVENESS_UNAVAILABLE",
                    "Biometric liveness token issuer is unavailable.");
            }

            if (!_biometricLivenessIssuer.TryIssue(
                    request.ParticipantKey.ToString(),
                    verdict.AntiSpoofScore,
                    request.TenantKey.ToString(),
                    caller.ActorId,
                    request.StudyKey.ToString(),
                    request.SiteKey.ToString(),
                    now,
                    out GxPBiometricLivenessIssuedToken? issuedToken,
                    out string? issueError)
                || issuedToken is null)
            {
                return new ParticipantLivenessVerificationOutcome(
                    false, 0m, null, null, "UNAVAILABLE", "BEACON.LIVENESS_UNAVAILABLE",
                    issueError ?? "Biometric liveness token issuer is unavailable.");
            }

            await _auditService.AppendAsync(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                "LIVENESS_CHECK_PASSED",
                "BeaconConsentAttempt",
                request.ParticipantKey.ToString(),
                "Participant biometric liveness verified; single-use 15-minute token issued",
                JsonSerializer.Serialize(new
                {
                    study_key = request.StudyKey.Value,
                    site_key = request.SiteKey.Value,
                    anti_spoof_score = verdict.AntiSpoofScore,
                    expires_at_utc = issuedToken.ExpiresAtUtc,
                }),
                now), cancellationToken).ConfigureAwait(false);

            return new ParticipantLivenessVerificationOutcome(
                true,
                verdict.AntiSpoofScore,
                issuedToken.Token,
                issuedToken.ExpiresAtUtc,
                "VERIFIED");
        }
        finally
        {
            foreach (byte[] buffer in rentedBuffers)
            {
                CryptographicOperations.ZeroMemory(buffer);
                ArrayPool<byte>.Shared.Return(buffer, clearArray: false);
            }
        }
    }

    private static ConsentTemplateSummary? SelectLatestTemplateForLocale(
        IReadOnlyList<ConsentTemplateSummary> templates,
        string locale)
    {
        ConsentTemplateSummary? exact = templates
            .Where(t => string.Equals(t.Locale, locale, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static t => t.PublishedAtUtc)
            .ThenByDescending(static t => t.ConsentRevision, StringComparer.Ordinal)
            .FirstOrDefault();
        if (exact is not null)
        {
            return exact;
        }

        string requestedPrimary = PrimaryLanguageSubtag(locale);
        return templates
            .Where(t => string.Equals(PrimaryLanguageSubtag(t.Locale), requestedPrimary, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static t => t.PublishedAtUtc)
            .ThenByDescending(static t => t.ConsentRevision, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static string PrimaryLanguageSubtag(string locale)
    {
        int sep = locale.IndexOfAny(['-', '_']);
        return sep > 0 ? locale[..sep] : locale;
    }

    private static bool TryDecodeAndValidateFrames(
        IReadOnlyList<string> rawFrames,
        List<byte[]> rentedBuffers,
        List<BeaconBiometricFrameInput> decodedFrames,
        out string error)
    {
        int totalBytes = 0;
        for (int i = 0; i < rawFrames.Count; i++)
        {
            string raw = rawFrames[i];
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = $"Video frame {i + 1} is empty.";
                return false;
            }

            string payload = raw.Trim();
            int commaIdx = payload.IndexOf(',', StringComparison.Ordinal);
            if (payload.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && commaIdx >= 0)
            {
                payload = payload[(commaIdx + 1)..].Trim();
            }

            int maxDecodedLength = ((payload.Length + 3) / 4) * 3;
            if (maxDecodedLength <= 0 || maxDecodedLength > MaxLivenessFrameBytes)
            {
                error = $"Video frame {i + 1} exceeds the {MaxLivenessFrameBytes} byte limit.";
                return false;
            }

            byte[] buffer = ArrayPool<byte>.Shared.Rent(maxDecodedLength);
            rentedBuffers.Add(buffer);
            if (!Convert.TryFromBase64String(payload, buffer, out int bytesWritten) || bytesWritten < 12)
            {
                error = $"Video frame {i + 1} is not a valid base64-encoded image.";
                return false;
            }

            totalBytes += bytesWritten;
            if (totalBytes > MaxLivenessTotalFrameBytes)
            {
                error = $"Total decoded video frames exceed the {MaxLivenessTotalFrameBytes} byte limit.";
                return false;
            }

            ReadOnlySpan<byte> header = buffer.AsSpan(0, bytesWritten);
            if (!TryDetectImageMediaType(header, out string mediaType))
            {
                error = $"Video frame {i + 1} must be a valid PNG, JPEG, or WebP image.";
                return false;
            }

            decodedFrames.Add(new BeaconBiometricFrameInput(mediaType, buffer.AsMemory(0, bytesWritten)));
        }

        error = string.Empty;
        return true;
    }

    private static bool TryDetectImageMediaType(ReadOnlySpan<byte> bytes, out string mediaType)
    {
        // PNG signature: 89 50 4E 47 0D 0A 1A 0A
        if (bytes.Length >= 24
            && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            mediaType = "image/png";
            return true;
        }

        // JPEG signature: FF D8 FF
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            mediaType = "image/jpeg";
            return true;
        }

        // WebP signature: RIFF....WEBP
        if (bytes.Length >= 12
            && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
            && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
        {
            mediaType = "image/webp";
            return true;
        }

        mediaType = string.Empty;
        return false;
    }
}
