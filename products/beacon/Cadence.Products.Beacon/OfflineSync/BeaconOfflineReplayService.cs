using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;

namespace Cadence.Products.Beacon.OfflineSync;

/// <summary>
/// Implements idempotent offline eCOA/ePRO replay with per-request participant scope, active consent,
/// re-consent gate, and eligibility revalidation.
/// </summary>
public sealed class BeaconOfflineReplayService(
    BeaconWorkflowStore store,
    IGxPClock clock,
    IGxPMerkleAuditService auditService) : IBeaconOfflineReplayService
{
    private readonly BeaconWorkflowStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));

    public Task<OfflineSubmissionResult> ProcessOfflineSubmissionAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        OfflineSubmissionEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(envelope);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset now = _clock.UtcNow;

        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || !caller.IsParticipant
            || tenantKey.IsEmpty
            || studyKey.Value == Guid.Empty
            || envelope.ParticipantKey.Value == Guid.Empty
            || !string.Equals(caller.ParticipantSubject, envelope.ParticipantKey.ToString(), StringComparison.OrdinalIgnoreCase)
            || caller.TenantId != tenantKey)
        {
            return Task.FromResult(new OfflineSubmissionResult(
                false,
                false,
                null,
                envelope.IdempotencyKey,
                envelope.ConsentRevision,
                now,
                403,
                "BEACON.PARTICIPANT_SCOPE_DENIED",
                "Offline submission caller does not match the authorized participant scope."));
        }

        if (string.IsNullOrWhiteSpace(envelope.IdempotencyKey))
        {
            return Task.FromResult(new OfflineSubmissionResult(
                false,
                false,
                null,
                string.Empty,
                envelope.ConsentRevision,
                now,
                409,
                "BEACON.IDEMPOTENCY_KEY_REQUIRED",
                "A stable idempotency key is required for offline submission replay."));
        }

        return Task.FromResult(_store.WithParticipantWorkflow(tenantKey, studyKey, envelope.ParticipantKey,
            () => ProcessSubmission(caller, tenantKey, studyKey, envelope, now)));
    }

    private OfflineSubmissionResult ProcessSubmission(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        OfflineSubmissionEnvelope envelope,
        DateTimeOffset now)
    {
        ParticipantEligibilityStatus status = _store.GetEligibilityStatus(tenantKey, studyKey, envelope.ParticipantKey);

        if (status.IsWithdrawn)
        {
            RecordDenialAudit(tenantKey, caller.ActorId, envelope, "CONSENT_WITHDRAWN", now);
            return new OfflineSubmissionResult(
                false,
                false,
                null,
                envelope.IdempotencyKey,
                envelope.ConsentRevision,
                now,
                403,
                "BEACON.CONSENT_WITHDRAWN",
                "Participant consent has been withdrawn; replayed offline submissions are rejected while prior evidence is preserved.");
        }

        if (!status.IsEligible)
        {
            RecordDenialAudit(tenantKey, caller.ActorId, envelope, "PARTICIPANT_INELIGIBLE", now);
            return new OfflineSubmissionResult(
                false,
                false,
                null,
                envelope.IdempotencyKey,
                envelope.ConsentRevision,
                now,
                403,
                "BEACON.PARTICIPANT_INELIGIBLE",
                "Participant eligibility has been revoked; replayed offline submissions are rejected.");
        }

        if (!status.HasActiveConsent)
        {
            RecordDenialAudit(tenantKey, caller.ActorId, envelope, "CONSENT_REQUIRED", now);
            return new OfflineSubmissionResult(
                false,
                false,
                null,
                envelope.IdempotencyKey,
                envelope.ConsentRevision,
                now,
                403,
                "BEACON.CONSENT_REQUIRED",
                "Active informed consent is required prior to accepting offline submissions.");
        }

        if (status.PendingReconsentRevisions.Count > 0)
        {
            RecordDenialAudit(tenantKey, caller.ActorId, envelope, "RECONSENT_REQUIRED", now);
            return new OfflineSubmissionResult(
                false,
                false,
                null,
                envelope.IdempotencyKey,
                envelope.ConsentRevision,
                now,
                409,
                "BEACON.RECONSENT_REQUIRED",
                $"Pending protocol amendment re-consent required ({string.Join(", ", status.PendingReconsentRevisions)}).");
        }

        string revision = envelope.ConsentRevision?.Trim() ?? string.Empty;
        string payloadHash = envelope.PayloadHash?.Trim() ?? string.Empty;
        string locale = string.IsNullOrWhiteSpace(envelope.Locale) ? "en-US" : envelope.Locale.Trim();
        if (revision.Length == 0 || payloadHash.Length == 0
            || !string.Equals(status.ActiveConsentRevision, revision, StringComparison.OrdinalIgnoreCase))
        {
            RecordDenialAudit(tenantKey, caller.ActorId, envelope, "CONSENT_REVISION_OR_PAYLOAD_INVALID", now);
            return new OfflineSubmissionResult(false, false, null, envelope.IdempotencyKey, revision, now, 409,
                "BEACON.CONSENT_REVISION_OR_PAYLOAD_INVALID",
                "The submission requires a payload hash and the participant's active signed consent revision.");
        }

        var (receipt, wasDuplicate) = _store.GetOrAddOfflineReceipt(
            tenantKey,
            studyKey,
            envelope.ParticipantKey,
            envelope.IdempotencyKey,
            () => new BeaconOfflineSubmissionReceipt
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenantKey,
                StudyKey = studyKey,
                ParticipantKey = envelope.ParticipantKey,
                IdempotencyKey = envelope.IdempotencyKey.Trim(),
                ConsentRevision = revision,
                PayloadHash = payloadHash,
                Locale = locale,
                CapturedAtUtc = envelope.CapturedAtUtc,
                ConfirmedAtUtc = now,
                CreatedAt = now.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = "Offline eCOA/ePRO participant submission replay",
                VersionIndex = 1,
            });

        if (wasDuplicate && (!string.Equals(receipt.PayloadHash, payloadHash, StringComparison.Ordinal)
            || !string.Equals(receipt.ConsentRevision, revision, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(receipt.Locale, locale, StringComparison.OrdinalIgnoreCase)
            || receipt.CapturedAtUtc != envelope.CapturedAtUtc))
        {
            RecordDenialAudit(tenantKey, caller.ActorId, envelope, "IDEMPOTENCY_CONFLICT", now);
            return new OfflineSubmissionResult(false, false, null, envelope.IdempotencyKey, revision, now, 409,
                "BEACON.IDEMPOTENCY_CONFLICT", "This idempotency key already identifies different submission evidence.");
        }

        if (!wasDuplicate)
        {
            _auditService.Append(new GxPAuditEntryInput(
                tenantKey,
                caller.ActorId,
                "OFFLINE_SUBMISSION_CONFIRMED",
                "BeaconOfflineSubmissionReceipt",
                receipt.Id.ToString("D"),
                "Confirmed idempotent offline participant submission",
                JsonSerializer.Serialize(new
                {
                    idempotency_key = receipt.IdempotencyKey,
                    consent_revision = receipt.ConsentRevision,
                    payload_hash = receipt.PayloadHash,
                    captured_at_utc = receipt.CapturedAtUtc,
                }),
                now));
        }

        return new OfflineSubmissionResult(
            true,
            wasDuplicate,
            receipt.Id,
            receipt.IdempotencyKey,
            receipt.ConsentRevision,
            receipt.ConfirmedAtUtc,
            wasDuplicate ? 200 : 201,
            null,
            null);
    }

    public Task<IReadOnlyList<OfflineSubmissionResult>> ListReceiptsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<OfflineSubmissionResult> results = _store
            .ListOfflineReceipts(tenantKey, studyKey, participantKey)
            .Select(static r => new OfflineSubmissionResult(
                true,
                false,
                r.Id,
                r.IdempotencyKey,
                r.ConsentRevision,
                r.ConfirmedAtUtc,
                200,
                null,
                null))
            .ToArray();

        return Task.FromResult(results);
    }

    private void RecordDenialAudit(
        ClinicalTenantId tenantKey,
        string actorId,
        OfflineSubmissionEnvelope envelope,
        string reasonCode,
        DateTimeOffset now)
    {
        _auditService.Append(new GxPAuditEntryInput(
            tenantKey,
            actorId,
            "OFFLINE_SUBMISSION_DENIED",
            "BeaconOfflineSubmissionReceipt",
            envelope.IdempotencyKey.Trim(),
            $"Offline replay denied: {reasonCode}",
            JsonSerializer.Serialize(new
            {
                idempotency_key = envelope.IdempotencyKey,
                consent_revision = envelope.ConsentRevision,
                reason_code = reasonCode,
            }),
            now));
    }
}
