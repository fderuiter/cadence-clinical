using System;
using System.Collections.Generic;
using System.Linq;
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
    public async Task<ParticipantComprehensionAttemptOutcome> SubmitComprehensionAttemptAsync(
        GxPCallerContext caller,
        ParticipantComprehensionAttemptRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        ValidateAuthenticatedActor(caller);

        if (caller.IsParticipant
            && (!string.Equals(caller.ParticipantSubject, request.ParticipantKey.ToString(), StringComparison.OrdinalIgnoreCase)
                || !BeaconStudyScopeGuard.IsParticipantAuthorizedForStudy(caller, request.TenantKey, request.StudyKey)))
        {
            return new ParticipantComprehensionAttemptOutcome(
                false, 0, 0, null, null, "BEACON.SCOPE_DENIED",
                "Participant caller is not authorized for the requested study or participant record.", false);
        }

        ParticipantEligibilityStatus status = await _gate
            .EvaluateEligibilityAsync(request.TenantKey, request.StudyKey, request.ParticipantKey, acquireLock: false, cancellationToken)
            .ConfigureAwait(false);

        if (!status.IsEligible)
        {
            return new ParticipantComprehensionAttemptOutcome(
                false, 0, 0, null, null, "BEACON.PARTICIPANT_INELIGIBLE",
                "Participant eligibility has been revoked; comprehension attempts are blocked.", false);
        }

        if (status.IsWithdrawn)
        {
            return new ParticipantComprehensionAttemptOutcome(
                false, 0, 0, null, null, "BEACON.CONSENT_WITHDRAWN",
                "Consent has been withdrawn; new comprehension attempts are blocked.", false);
        }

        BeaconConsentTemplate? templateEntity = await FindTemplateEntityAsync(
            request.TenantKey, request.StudyKey, request.TemplateCode, request.ConsentRevision, request.Locale, cancellationToken)
            .ConfigureAwait(false);
        if (templateEntity is null)
        {
            return new ParticipantComprehensionAttemptOutcome(
                false, 0, 0, null, null, "BEACON.TEMPLATE_NOT_PINNED",
                "Requested localized consent template revision is not pinned for this study.", false);
        }

        ConsentTemplateSummary pinned = MapTemplateSummary(templateEntity);

        if (!string.Equals(pinned.DocumentDigestSha256, request.DocumentDigestSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new ParticipantComprehensionAttemptOutcome(
                false, 0, pinned.MinimumComprehensionScore, null, null, "BEACON.DIGEST_MISMATCH",
                "Submitted document digest does not match the pinned localized consent revision.", false);
        }

        IReadOnlyDictionary<string, string>? answerKey = DeserializeAnswerKey(templateEntity.ComprehensionAnswerKeyJson);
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

    private async Task UpsertTemplateAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ConsentTemplateSummary normalized,
        CancellationToken cancellationToken)
    {
        string? answerKeyJson = SerializeAnswerKey(normalized.ComprehensionAnswerKey);
        string clausesJson = JsonSerializer.Serialize(normalized.Clauses ?? []);
        string questionsJson = JsonSerializer.Serialize(normalized.ComprehensionQuestions ?? []);

        await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            List<BeaconConsentTemplate> rows = await _db.ConsentTemplates
                .Where(t => t.TenantId == tenantKey && t.StudyKey == studyKey)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            BeaconConsentTemplate? existing = rows.FirstOrDefault(t =>
                string.Equals(t.TemplateCode, normalized.TemplateCode, StringComparison.OrdinalIgnoreCase)
                && string.Equals(t.ConsentRevision, normalized.ConsentRevision, StringComparison.OrdinalIgnoreCase)
                && string.Equals(t.Locale, normalized.Locale, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                existing.ProtocolVersion = normalized.ProtocolVersion;
                existing.DocumentDigestSha256 = normalized.DocumentDigestSha256;
                existing.MinimumComprehensionScore = normalized.MinimumComprehensionScore;
                existing.RequiresReconsent = normalized.RequiresReconsent;
                existing.PublishedAtUtc = normalized.PublishedAtUtc;
                existing.TemplateTitle = normalized.TemplateTitle;
                existing.ChangeSummary = normalized.ChangeSummary;
                existing.ClausesJson = clausesJson;
                existing.ComprehensionQuestionsJson = questionsJson;
                existing.ComprehensionAnswerKeyJson = answerKeyJson;
                existing.ReasonForChange = "Update pinned localized consent template revision";
                existing.VersionIndex++;
            }
            else
            {
                _db.ConsentTemplates.Add(new BeaconConsentTemplate
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tenantKey,
                    StudyKey = studyKey,
                    TemplateCode = normalized.TemplateCode,
                    ConsentRevision = normalized.ConsentRevision,
                    Locale = normalized.Locale,
                    ProtocolVersion = normalized.ProtocolVersion,
                    DocumentDigestSha256 = normalized.DocumentDigestSha256,
                    MinimumComprehensionScore = normalized.MinimumComprehensionScore,
                    RequiresReconsent = normalized.RequiresReconsent,
                    PublishedAtUtc = normalized.PublishedAtUtc,
                    TemplateTitle = normalized.TemplateTitle,
                    ChangeSummary = normalized.ChangeSummary,
                    ClausesJson = clausesJson,
                    ComprehensionQuestionsJson = questionsJson,
                    ComprehensionAnswerKeyJson = answerKeyJson,
                    CreatedAt = normalized.PublishedAtUtc.UtcDateTime,
                    CreatedBy = caller.ActorId,
                    ReasonForChange = "Pin localized consent template revision",
                    VersionIndex = 1,
                });
            }

            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<BeaconConsentTemplate?> FindTemplateEntityAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string templateCode,
        string consentRevision,
        string locale,
        CancellationToken cancellationToken)
    {
        string code = templateCode.Trim();
        string revision = consentRevision.Trim();
        string loc = locale.Trim();

        List<BeaconConsentTemplate> rows = await _db.ConsentTemplates
            .AsNoTracking()
            .Where(t => t.TenantId == tenantKey && t.StudyKey == studyKey)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.FirstOrDefault(t =>
            string.Equals(t.TemplateCode, code, StringComparison.OrdinalIgnoreCase)
            && string.Equals(t.ConsentRevision, revision, StringComparison.OrdinalIgnoreCase)
            && string.Equals(t.Locale, loc, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<ConsentTemplateSummary?> FindTemplateAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string templateCode,
        string consentRevision,
        string locale,
        CancellationToken cancellationToken)
    {
        BeaconConsentTemplate? entity = await FindTemplateEntityAsync(
            tenantKey, studyKey, templateCode, consentRevision, locale, cancellationToken).ConfigureAwait(false);
        return entity is null ? null : MapTemplateSummary(entity);
    }

    private static ConsentTemplateSummary MapTemplateSummary(BeaconConsentTemplate entity)
    {
        IReadOnlyList<ConsentClause>? clauses = string.IsNullOrWhiteSpace(entity.ClausesJson)
            ? null
            : JsonSerializer.Deserialize<List<ConsentClause>>(entity.ClausesJson);
        IReadOnlyList<ConsentComprehensionQuestion>? questions = string.IsNullOrWhiteSpace(entity.ComprehensionQuestionsJson)
            ? null
            : JsonSerializer.Deserialize<List<ConsentComprehensionQuestion>>(entity.ComprehensionQuestionsJson);

        return new ConsentTemplateSummary(
            entity.TemplateCode,
            entity.ConsentRevision,
            entity.Locale,
            entity.ProtocolVersion,
            entity.DocumentDigestSha256,
            entity.MinimumComprehensionScore,
            entity.RequiresReconsent,
            entity.PublishedAtUtc,
            ComprehensionAnswerKey: null,
            TemplateTitle: entity.TemplateTitle,
            Clauses: clauses is { Count: > 0 } ? clauses : null,
            ComprehensionQuestions: questions is { Count: > 0 } ? questions : null,
            ChangeSummary: entity.ChangeSummary);
    }

    private static string? SerializeAnswerKey(IReadOnlyDictionary<string, string>? answerKey)
    {
        if (answerKey is not { Count: > 0 })
        {
            return null;
        }

        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, string> pair in answerKey)
        {
            if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
            {
                normalized[pair.Key.Trim()] = pair.Value.Trim();
            }
        }

        return normalized.Count > 0 ? JsonSerializer.Serialize(normalized) : null;
    }

    private static IReadOnlyDictionary<string, string>? DeserializeAnswerKey(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        Dictionary<string, string>? parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
        return parsed is { Count: > 0 }
            ? new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase)
            : null;
    }
}
