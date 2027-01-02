using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Epro;

/// <summary>
/// Durable ePRO ingestion service backed by <see cref="BeaconDbContext"/> in schema <c>beacon</c>.
/// Enforces participant scope, transactional active consent, re-consent gates, quarantine, and conflict-resolution durability.
/// </summary>
public sealed partial class BeaconEproIngestionService(
    BeaconDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<BeaconDbContext> auditService,
    IGxPClinicalWriteLock writeLock) : IBeaconEproIngestionService
{
    private readonly BeaconEligibilityGate _gate = new(db ?? throw new ArgumentNullException(nameof(db)));
    private readonly BeaconStaffSiteScopeGuard _siteScopeGuard = new(db ?? throw new ArgumentNullException(nameof(db)));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));

    /// <inheritdoc />
    public Task<BeaconEproIngestionResult> IngestSubmissionAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        BeaconEproSubmissionRequest request,
        CancellationToken cancellationToken = default) =>
        IngestSubmissionAsync(caller, tenantKey, studyKey, request, verifiedSigTokenId: null, cancellationToken);

    /// <inheritdoc />
    public async Task<BeaconEproIngestionResult> IngestSubmissionAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        BeaconEproSubmissionRequest request,
        string? verifiedSigTokenId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = clock.UtcNow;
        string diaryId = request.DiaryId?.Trim() ?? string.Empty;
        string idempotencyKey = request.IdempotencyKey?.Trim() ?? string.Empty;
        string? normalizedSigTokenId = string.IsNullOrWhiteSpace(verifiedSigTokenId) ? null : verifiedSigTokenId.Trim();
        string signerDisplayName = string.IsNullOrWhiteSpace(caller.DisplayName) ? caller.ActorId : caller.DisplayName.Trim();

        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || !caller.IsParticipant
            || tenantKey.IsEmpty
            || studyKey.Value == Guid.Empty
            || request.ParticipantKey.Value == Guid.Empty
            || !string.Equals(caller.ParticipantSubject, request.ParticipantKey.ToString(), StringComparison.OrdinalIgnoreCase)
            || caller.TenantId != tenantKey
            || !BeaconStudyScopeGuard.CanParticipantAccessStudy(caller, studyKey))
        {
            return Denied(diaryId, idempotencyKey, now, 403, "BEACON.PARTICIPANT_SCOPE_DENIED",
                "ePRO submission caller does not match the authorized participant scope.");
        }

        if (diaryId.Length == 0 || idempotencyKey.Length == 0)
        {
            return Denied(diaryId, idempotencyKey, now, 400, "BEACON.EPRO_INVALID_REQUEST",
                "DiaryId and IdempotencyKey are required for durable ePRO submission.");
        }

        string answersJson = string.IsNullOrWhiteSpace(request.AnswersJson) ? "{}" : request.AnswersJson.Trim();
        string markersJson = string.IsNullOrWhiteSpace(request.OfflineSyncMarkersJson) ? "{}" : request.OfflineSyncMarkersJson.Trim();
        string revision = request.ConsentRevision?.Trim() ?? string.Empty;

        List<string> validationErrors = CollectValidationErrors(answersJson, request.ValidationErrors);

        return await db.ExecuteGxPProductWriteAsync(async ct =>
        {
            BeaconParticipantLockScope lockScope = await _siteScopeGuard
                .ResolveParticipantLockScopeAsync(tenantKey, studyKey, request.ParticipantKey, explicitSiteKey: null, ct)
                .ConfigureAwait(false);
            await _writeLock.EnsureWritableOrThrowAsync(
                lockScope.StudyCode,
                lockScope.SiteCode,
                lockScope.SubjectCode,
                lockScope.EnrollmentId,
                ct).ConfigureAwait(false);

            ParticipantEligibilityStatus status = await _gate
                .EvaluateEligibilityAsync(tenantKey, studyKey, request.ParticipantKey, acquireLock: true, ct)
                .ConfigureAwait(false);

            BeaconGateDenial? denial = BeaconEligibilityGate.EvaluateEproGate(status, revision);
            if (denial is not null)
            {
                await StageAuditAsync(tenantKey, caller.ActorId, "EPRO_SUBMISSION_DENIED", nameof(BeaconEproSubmission),
                    idempotencyKey, $"ePRO submission denied: {denial.Code}",
                    new
                    {
                        diary_id = diaryId,
                        code = denial.Code,
                        verified_sig_token_id = normalizedSigTokenId,
                        signer_display_name = signerDisplayName,
                    }, now, ct).ConfigureAwait(false);
                return Denied(diaryId, idempotencyKey, now, denial.StatusCode, denial.Code, denial.Detail);
            }

            if (validationErrors.Count > 0)
            {
                var quarantined = new BeaconEproQuarantinedSubmission
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tenantKey,
                    StudyKey = studyKey,
                    ParticipantKey = request.ParticipantKey,
                    DiaryId = diaryId,
                    IdempotencyKey = idempotencyKey,
                    DeviceTimestampUtc = request.DeviceTimestampUtc,
                    AnswersJson = answersJson,
                    OriginalAnswersJson = answersJson,
                    OfflineSyncMarkersJson = markersJson,
                    ValidationErrorsJson = JsonSerializer.Serialize(validationErrors),
                    Status = "QUARANTINED",
                    TriageHistoryJson = "[]",
                    UpdatedAtUtc = now,
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = caller.ActorId,
                    ReasonForChange = "ePRO submission quarantined for validation triage",
                    VersionIndex = 1,
                };
                db.EproQuarantinedSubmissions.Add(quarantined);
                await StageAuditAsync(tenantKey, caller.ActorId, "EPRO_SUBMISSION_QUARANTINED", nameof(BeaconEproQuarantinedSubmission),
                    quarantined.Id.ToString("D"), quarantined.ReasonForChange,
                    new
                    {
                        diary_id = diaryId,
                        idempotency_key = idempotencyKey,
                        errors = validationErrors,
                        verified_sig_token_id = normalizedSigTokenId,
                        signer_display_name = signerDisplayName,
                    }, now, ct).ConfigureAwait(false);

                return new BeaconEproIngestionResult(false, false, "QUARANTINED", quarantined.Id, diaryId, idempotencyKey,
                    now, 202, "BEACON.EPRO_QUARANTINED", "Submission quarantined pending clinical validation triage.");
            }

            BeaconEproSubmission? existingByKey = await db.EproSubmissions
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    e => e.TenantId == tenantKey
                        && e.StudyKey == studyKey
                        && e.ParticipantKey == request.ParticipantKey
                        && e.IdempotencyKey == idempotencyKey,
                    ct)
                .ConfigureAwait(false);

            if (existingByKey is not null)
            {
                if (JsonPayloadEquals(existingByKey.AnswersJson, answersJson)
                    && string.Equals(existingByKey.DiaryId, diaryId, StringComparison.Ordinal)
                    && existingByKey.DeviceTimestampUtc == request.DeviceTimestampUtc)
                {
                    return new BeaconEproIngestionResult(true, true, "DUPLICATE_REPLAY", existingByKey.Id,
                        diaryId, idempotencyKey, existingByKey.ServerTimestampUtc, 200, null, null);
                }

                return await RecordDefeatedAsync(tenantKey, studyKey, request.ParticipantKey, diaryId, idempotencyKey,
                    existingByKey.Id, request.DeviceTimestampUtc, answersJson, markersJson, caller.ActorId, normalizedSigTokenId, signerDisplayName, now,
                    "Defeated by idempotency payload conflict", ct).ConfigureAwait(false);
            }

            BeaconEproSubmission? latestForDiary = await db.EproSubmissions
                .AsNoTracking()
                .Where(e => e.TenantId == tenantKey
                    && e.StudyKey == studyKey
                    && e.ParticipantKey == request.ParticipantKey
                    && e.DiaryId == diaryId)
                .OrderByDescending(e => e.DeviceTimestampUtc)
                .FirstOrDefaultAsync(ct)
                .ConfigureAwait(false);

            if (latestForDiary is not null && request.DeviceTimestampUtc < latestForDiary.DeviceTimestampUtc)
            {
                return await RecordDefeatedAsync(tenantKey, studyKey, request.ParticipantKey, diaryId, idempotencyKey,
                    latestForDiary.Id, request.DeviceTimestampUtc, answersJson, markersJson, caller.ActorId, normalizedSigTokenId, signerDisplayName, now,
                    "Defeated by newer device timestamp in online-merge conflict resolution", ct).ConfigureAwait(false);
            }

            var submission = new BeaconEproSubmission
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantKey,
                StudyKey = studyKey,
                ParticipantKey = request.ParticipantKey,
                DiaryId = diaryId,
                IdempotencyKey = idempotencyKey,
                ConsentRevision = revision,
                DeviceTimestampUtc = request.DeviceTimestampUtc,
                ServerTimestampUtc = now,
                AnswersJson = answersJson,
                OfflineSyncMarkersJson = markersJson,
                SyncStatus = "RESOLVED",
                CreatedAt = now.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = "Durable ePRO participant submission",
                VersionIndex = 1,
            };
            db.EproSubmissions.Add(submission);

            await StageAuditAsync(tenantKey, caller.ActorId, "EPRO_SUBMISSION_ACCEPTED", nameof(BeaconEproSubmission),
                submission.Id.ToString("D"), submission.ReasonForChange,
                new
                {
                    diary_id = diaryId,
                    idempotency_key = idempotencyKey,
                    consent_revision = revision,
                    verified_sig_token_id = normalizedSigTokenId,
                    signer_display_name = signerDisplayName,
                }, now, ct).ConfigureAwait(false);

            return new BeaconEproIngestionResult(true, false, "ACCEPTED", submission.Id,
                diaryId, idempotencyKey, now, 201, null, null);
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<BeaconEproIngestionResult> RecordDefeatedAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string diaryId,
        string idempotencyKey,
        Guid winningSubmissionId,
        DateTimeOffset deviceTimestampUtc,
        string answersJson,
        string markersJson,
        string actorId,
        string? verifiedSigTokenId,
        string signerDisplayName,
        DateTimeOffset now,
        string reason,
        CancellationToken ct)
    {
        var defeated = new BeaconEproDefeatedSubmission
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantKey,
            StudyKey = studyKey,
            ParticipantKey = participantKey,
            DiaryId = diaryId,
            IdempotencyKey = idempotencyKey,
            WinningSubmissionId = winningSubmissionId,
            DeviceTimestampUtc = deviceTimestampUtc,
            AnswersJson = answersJson,
            OfflineSyncMarkersJson = markersJson,
            Status = "DEFEATED_BY_CONFLICT_RESOLUTION",
            CreatedAt = now.UtcDateTime,
            CreatedBy = actorId,
            ReasonForChange = reason,
            VersionIndex = 1,
        };
        db.EproDefeatedSubmissions.Add(defeated);

        await StageAuditAsync(tenantKey, actorId, "EPRO_SUBMISSION_DEFEATED", nameof(BeaconEproDefeatedSubmission),
            defeated.Id.ToString("D"), reason,
            new
            {
                diary_id = diaryId,
                idempotency_key = idempotencyKey,
                winning_submission_id = winningSubmissionId,
                verified_sig_token_id = verifiedSigTokenId,
                signer_display_name = signerDisplayName,
            }, now, ct).ConfigureAwait(false);

        return new BeaconEproIngestionResult(false, false, "DEFEATED", defeated.Id, diaryId, idempotencyKey,
            now, 409, "BEACON.EPRO_CONFLICT_DEFEATED", reason);
    }

    private static List<string> CollectValidationErrors(string answersJson, IReadOnlyList<string>? reportedErrors)
    {
        var errors = new List<string>();
        if (reportedErrors is not null)
        {
            errors.AddRange(reportedErrors.Where(static e => !string.IsNullOrWhiteSpace(e)).Select(static e => e.Trim()));
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(answersJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                errors.Add("AnswersJson must be a JSON object.");
            }
        }
        catch (JsonException)
        {
            errors.Add("AnswersJson is not valid JSON.");
        }

        return errors;
    }

    private static bool JsonPayloadEquals(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return true;
        }

        try
        {
            return JsonNode.DeepEquals(JsonNode.Parse(left), JsonNode.Parse(right));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static BeaconEproIngestionResult Denied(
        string diaryId,
        string idempotencyKey,
        DateTimeOffset now,
        int statusCode,
        string code,
        string detail) =>
        new(false, false, "DENIED", null, diaryId, idempotencyKey, now, statusCode, code, detail);

    /// <summary>Stages the audit entry in the submission's own transaction, so neither exists without the other.</summary>
    private Task StageAuditAsync(
        ClinicalTenantId tenantKey,
        string actorId,
        string action,
        string entityType,
        string entityId,
        string reason,
        object payload,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        auditService.StageAppendAsync(db, new GxPAuditEntryInput(
            tenantKey,
            actorId,
            action,
            entityType,
            entityId,
            reason,
            JsonSerializer.Serialize(payload),
            now), cancellationToken);
}
