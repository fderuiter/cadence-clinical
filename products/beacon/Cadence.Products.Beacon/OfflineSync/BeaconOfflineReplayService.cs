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
using Cadence.Core.GxP.Time;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.OfflineSync;

/// <summary>
/// Implements durable, idempotent offline eCOA/ePRO replay backed by <see cref="BeaconDbContext"/> in schema
/// <c>beacon</c> with per-request participant scope, active consent, re-consent gate, and transactional eligibility revalidation.
/// </summary>
public sealed class BeaconOfflineReplayService(
    BeaconDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<BeaconDbContext> auditService,
    IGxPClinicalWriteLock writeLock) : IBeaconOfflineReplayService
{
    private readonly BeaconDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly BeaconEligibilityGate _gate = new(db ?? throw new ArgumentNullException(nameof(db)));
    private readonly BeaconStaffSiteScopeGuard _siteScopeGuard = new(db ?? throw new ArgumentNullException(nameof(db)));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<BeaconDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));

    public async Task<OfflineSubmissionResult> ProcessOfflineSubmissionAsync(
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
            || caller.TenantId != tenantKey
            || !BeaconStudyScopeGuard.CanParticipantAccessStudy(caller, studyKey))
        {
            return new OfflineSubmissionResult(
                false,
                false,
                null,
                envelope.IdempotencyKey,
                envelope.ConsentRevision,
                now,
                403,
                "BEACON.PARTICIPANT_SCOPE_DENIED",
                "Offline submission caller does not match the authorized participant scope.");
        }

        if (string.IsNullOrWhiteSpace(envelope.IdempotencyKey))
        {
            return new OfflineSubmissionResult(
                false,
                false,
                null,
                string.Empty,
                envelope.ConsentRevision,
                now,
                409,
                "BEACON.IDEMPOTENCY_KEY_REQUIRED",
                "A stable idempotency key is required for offline submission replay.");
        }

        return await _db.ExecuteGxPProductWriteAsync(
            async ct =>
            {
                BeaconParticipantLockScope lockScope = await _siteScopeGuard
                    .ResolveParticipantLockScopeAsync(tenantKey, studyKey, envelope.ParticipantKey, explicitSiteKey: null, ct)
                    .ConfigureAwait(false);
                await _writeLock.EnsureWritableOrThrowAsync(
                    lockScope.StudyCode,
                    lockScope.SiteCode,
                    lockScope.SubjectCode,
                    lockScope.EnrollmentId,
                    ct).ConfigureAwait(false);

                (OfflineSubmissionResult result, GxPAuditEntryInput? auditInput) =
                    await ProcessSubmissionInTransactionAsync(caller, tenantKey, studyKey, envelope, now, ct).ConfigureAwait(false);
                if (auditInput is not null)
                {
                    await _auditService.StageAppendAsync(_db, auditInput, ct).ConfigureAwait(false);
                }

                return result;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<(OfflineSubmissionResult Result, GxPAuditEntryInput? AuditInput)> ProcessSubmissionInTransactionAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        OfflineSubmissionEnvelope envelope,
        DateTimeOffset now,
        CancellationToken ct)
    {
        ParticipantEligibilityStatus status = await _gate
            .EvaluateEligibilityAsync(tenantKey, studyKey, envelope.ParticipantKey, acquireLock: true, ct)
            .ConfigureAwait(false);

        BeaconGateDenial? denial = BeaconEligibilityGate.EvaluateOfflineGate(status, envelope.ConsentRevision, envelope.PayloadHash);
        if (denial is not null)
        {
            return (
                new OfflineSubmissionResult(
                    false,
                    false,
                    null,
                    envelope.IdempotencyKey,
                    envelope.ConsentRevision?.Trim() ?? string.Empty,
                    now,
                    denial.StatusCode,
                    denial.Code,
                    denial.Detail),
                CreateDenialAudit(tenantKey, caller.ActorId, envelope, denial.AuditReasonCode, now));
        }

        string idempotencyKey = envelope.IdempotencyKey.Trim();
        string revision = envelope.ConsentRevision.Trim();
        string payloadHash = envelope.PayloadHash.Trim();
        string locale = string.IsNullOrWhiteSpace(envelope.Locale) ? "en-US" : envelope.Locale.Trim();

        BeaconOfflineSubmissionReceipt? existing = await _db.OfflineSubmissionReceipts
            .AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.TenantId == tenantKey
                    && r.StudyKey == studyKey
                    && r.ParticipantKey == envelope.ParticipantKey
                    && r.IdempotencyKey == idempotencyKey,
                ct)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            if (!string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal)
                || !string.Equals(existing.ConsentRevision, revision, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(existing.Locale, locale, StringComparison.OrdinalIgnoreCase)
                || existing.CapturedAtUtc != envelope.CapturedAtUtc)
            {
                return (
                    new OfflineSubmissionResult(false, false, null, envelope.IdempotencyKey, revision, now, 409,
                        "BEACON.IDEMPOTENCY_CONFLICT", "This idempotency key already identifies different submission evidence."),
                    CreateDenialAudit(tenantKey, caller.ActorId, envelope, "IDEMPOTENCY_CONFLICT", now));
            }

            return (
                new OfflineSubmissionResult(
                    true,
                    true,
                    existing.Id,
                    existing.IdempotencyKey,
                    existing.ConsentRevision,
                    existing.ConfirmedAtUtc,
                    200,
                    null,
                    null),
                null);
        }

        var receipt = new BeaconOfflineSubmissionReceipt
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantKey,
            StudyKey = studyKey,
            ParticipantKey = envelope.ParticipantKey,
            IdempotencyKey = idempotencyKey,
            ConsentRevision = revision,
            PayloadHash = payloadHash,
            Locale = locale,
            CapturedAtUtc = envelope.CapturedAtUtc,
            ConfirmedAtUtc = now,
            CreatedAt = now.UtcDateTime,
            CreatedBy = caller.ActorId,
            ReasonForChange = "Offline eCOA/ePRO participant submission replay",
            VersionIndex = 1,
        };
        _db.OfflineSubmissionReceipts.Add(receipt);

        var auditInput = new GxPAuditEntryInput(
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
            now);

        return (
            new OfflineSubmissionResult(
                true,
                false,
                receipt.Id,
                receipt.IdempotencyKey,
                receipt.ConsentRevision,
                receipt.ConfirmedAtUtc,
                201,
                null,
                null),
            auditInput);
    }

    public async Task<IReadOnlyList<OfflineSubmissionResult>> ListReceiptsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken = default) =>
        (await ListReceiptsPageAsync(tenantKey, studyKey, participantKey, limit: null, cursor: null, cancellationToken)
            .ConfigureAwait(false)).Items;

    public async Task<BeaconPage<OfflineSubmissionResult>> ListReceiptsPageAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        int? limit = null,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        int boundedLimit = BeaconCursorCodec.ClampLimit(limit);
        IQueryable<BeaconOfflineSubmissionReceipt> query = _db.OfflineSubmissionReceipts
            .AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey && r.ParticipantKey == participantKey);

        if (!string.IsNullOrWhiteSpace(cursor))
        {
            if (!BeaconCursorCodec.TryDecode(cursor, out long cursorTicks, out Guid cursorId))
            {
                throw new BeaconInvalidCursorException("Malformed pagination cursor.");
            }

            var cursorTimestamp = new DateTimeOffset(cursorTicks, TimeSpan.Zero);
            query = query.Where(r => r.ConfirmedAtUtc > cursorTimestamp
                || (r.ConfirmedAtUtc == cursorTimestamp && r.Id.CompareTo(cursorId) > 0));
        }

        List<BeaconOfflineSubmissionReceipt> rows = await query
            .OrderBy(r => r.ConfirmedAtUtc)
            .ThenBy(r => r.Id)
            .Take(boundedLimit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        bool hasMore = rows.Count > boundedLimit;
        if (hasMore)
        {
            rows.RemoveAt(boundedLimit);
        }

        List<OfflineSubmissionResult> items = [.. rows.Select(static r => new OfflineSubmissionResult(
            true,
            false,
            r.Id,
            r.IdempotencyKey,
            r.ConsentRevision,
            r.ConfirmedAtUtc,
            200,
            null,
            null))];

        string? nextCursor = hasMore && rows.Count > 0
            ? BeaconCursorCodec.Encode(rows[^1].ConfirmedAtUtc, rows[^1].Id)
            : null;

        return new BeaconPage<OfflineSubmissionResult>(items, nextCursor, hasMore);
    }

    private static GxPAuditEntryInput CreateDenialAudit(
        ClinicalTenantId tenantKey,
        string actorId,
        OfflineSubmissionEnvelope envelope,
        string reasonCode,
        DateTimeOffset now) =>
        new(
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
            now);
}
