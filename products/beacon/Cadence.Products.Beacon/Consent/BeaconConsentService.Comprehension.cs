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

namespace Cadence.Products.Beacon.Consent;

public sealed partial class BeaconConsentService
{
    public async Task<ParticipantComprehensionAttemptOutcome> SubmitComprehensionAttemptAsync(
        GxPCallerContext caller,
        ParticipantComprehensionAttemptRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ValidateAuthenticatedActor(caller);

        if (caller.IsParticipant
            && !string.Equals(caller.ParticipantSubject, request.ParticipantKey.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return new ParticipantComprehensionAttemptOutcome(
                false, 0, 0, null, null, "BEACON.SCOPE_DENIED",
                "Participant caller may only submit comprehension attempts for their own participant record.", false);
        }

        if (_store.IsIneligible(request.TenantKey, request.StudyKey, request.ParticipantKey))
        {
            return new ParticipantComprehensionAttemptOutcome(
                false, 0, 0, null, null, "BEACON.PARTICIPANT_INELIGIBLE",
                "Participant eligibility has been revoked; comprehension attempts are blocked.", false);
        }

        IReadOnlyList<BeaconConsentRecord> existing = _store.GetConsentRecords(
            request.TenantKey, request.StudyKey, request.ParticipantKey);
        if (existing.Any(static r => string.Equals(r.Status, "Withdrawn", StringComparison.Ordinal)))
        {
            return new ParticipantComprehensionAttemptOutcome(
                false, 0, 0, null, null, "BEACON.CONSENT_WITHDRAWN",
                "Consent has been withdrawn; new comprehension attempts are blocked.", false);
        }

        ConsentTemplateSummary? pinned = _store.FindTemplate(
            request.TenantKey, request.StudyKey, request.TemplateCode, request.ConsentRevision, request.Locale);
        if (pinned is null)
        {
            return new ParticipantComprehensionAttemptOutcome(
                false, 0, 0, null, null, "BEACON.TEMPLATE_NOT_PINNED",
                "Requested localized consent template revision is not pinned for this study.", false);
        }

        if (!string.Equals(pinned.DocumentDigestSha256, request.DocumentDigestSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new ParticipantComprehensionAttemptOutcome(
                false, 0, pinned.MinimumComprehensionScore, null, null, "BEACON.DIGEST_MISMATCH",
                "Submitted document digest does not match the pinned localized consent revision.", false);
        }

        IReadOnlyDictionary<string, string>? answerKey = _store.FindComprehensionAnswerKey(
            request.TenantKey, request.StudyKey, pinned.TemplateCode, pinned.ConsentRevision, pinned.Locale);
        if (answerKey is null || answerKey.Count == 0)
        {
            return new ParticipantComprehensionAttemptOutcome(
                false, 0, pinned.MinimumComprehensionScore, null, null, "BEACON.COMPREHENSION_INVALID",
                "No server-held comprehension answer key is pinned for this consent template.", false);
        }

        int correctCount = 0;
        IReadOnlyDictionary<string, string> submitted = request.Answers ?? new Dictionary<string, string>();
        foreach (KeyValuePair<string, string> expected in answerKey)
        {
            if (TryGetSubmittedAnswer(submitted, expected.Key, out string? actual)
                && string.Equals(actual!.Trim(), expected.Value, StringComparison.OrdinalIgnoreCase))
            {
                correctCount++;
            }
        }

        int score = (int)Math.Round(correctCount * 100.0 / answerKey.Count, MidpointRounding.AwayFromZero);
        DateTimeOffset now = _clock.UtcNow;

        if (score < pinned.MinimumComprehensionScore)
        {
            await AuditComprehensionFailureAsync(request.TenantKey, caller.ActorId, request.ParticipantKey, pinned, score, now, cancellationToken).ConfigureAwait(false);
            return new ParticipantComprehensionAttemptOutcome(
                false,
                score,
                pinned.MinimumComprehensionScore,
                null,
                null,
                "BEACON.COMPREHENSION_FAILED",
                $"Comprehension score {score} is below required minimum {pinned.MinimumComprehensionScore}. Complete remediation and retry.",
                true);
        }

        byte[] comprehensionKey = _comprehensionOptions.Value.DecodeKey();
        (string token, DateTimeOffset expiresAtUtc) = ConsentComprehensionTokenService.IssueToken(
            request.ParticipantKey.ToString(),
            request.TenantKey.ToString(),
            request.StudyKey.ToString(),
            pinned.TemplateCode,
            pinned.ConsentRevision,
            pinned.Locale,
            pinned.DocumentDigestSha256,
            score,
            comprehensionKey,
            now);

        await AuditComprehensionPassAsync(request.TenantKey, caller.ActorId, request.ParticipantKey, pinned, score, now, cancellationToken).ConfigureAwait(false);

        return new ParticipantComprehensionAttemptOutcome(
            true,
            score,
            pinned.MinimumComprehensionScore,
            token,
            expiresAtUtc,
            null,
            null,
            false);
    }

    private Task AuditComprehensionPassAsync(
        ClinicalTenantId tenantKey,
        string actorId,
        ClinicalParticipantId participantKey,
        ConsentTemplateSummary pinned,
        int score,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        _auditService.AppendAsync(new GxPAuditEntryInput(
            tenantKey,
            actorId,
            "COMPREHENSION_GATE_PASSED",
            "BeaconConsentAttempt",
            participantKey.ToString(),
            "Comprehension score met required threshold",
            JsonSerializer.Serialize(new
            {
                template_code = pinned.TemplateCode,
                revision = pinned.ConsentRevision,
                locale = pinned.Locale,
                score,
                minimum_score = pinned.MinimumComprehensionScore,
            }),
            now), cancellationToken);

    private Task AuditComprehensionFailureAsync(
        ClinicalTenantId tenantKey,
        string actorId,
        ClinicalParticipantId participantKey,
        ConsentTemplateSummary pinned,
        int score,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        _auditService.AppendAsync(new GxPAuditEntryInput(
            tenantKey,
            actorId,
            "COMPREHENSION_GATE_FAILED",
            "BeaconConsentAttempt",
            participantKey.ToString(),
            "Comprehension score below required threshold; remediation required",
            JsonSerializer.Serialize(new
            {
                template_code = pinned.TemplateCode,
                revision = pinned.ConsentRevision,
                score,
                minimum_score = pinned.MinimumComprehensionScore,
            }),
            now), cancellationToken);

    private static bool TryGetSubmittedAnswer(
        IReadOnlyDictionary<string, string> submitted,
        string questionId,
        out string? value)
    {
        if (submitted.TryGetValue(questionId, out value) && !string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        foreach (KeyValuePair<string, string> pair in submitted)
        {
            if (string.Equals(pair.Key.Trim(), questionId, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(pair.Value))
            {
                value = pair.Value;
                return true;
            }
        }

        value = null;
        return false;
    }
}
