using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.Epro;

public sealed partial class BeaconEproIngestionService
{
    public async Task<IReadOnlyList<BeaconEproSubmissionSummary>> ListSubmissionsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken = default) =>
        (await ListSubmissionsPageAsync(tenantKey, studyKey, participantKey, limit: null, cursor: null, cancellationToken)
            .ConfigureAwait(false)).Items;

    public async Task<BeaconPage<BeaconEproSubmissionSummary>> ListSubmissionsPageAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        int? limit = null,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        int boundedLimit = BeaconCursorCodec.ClampLimit(limit);
        IQueryable<BeaconEproSubmission> query = db.EproSubmissions
            .AsNoTracking()
            .Where(e => e.TenantId == tenantKey && e.StudyKey == studyKey && e.ParticipantKey == participantKey);

        if (!string.IsNullOrWhiteSpace(cursor))
        {
            if (!BeaconCursorCodec.TryDecode(cursor, out long cursorTicks, out Guid cursorId))
            {
                throw new BeaconInvalidCursorException("Malformed pagination cursor.");
            }

            var cursorTimestamp = new DateTimeOffset(cursorTicks, TimeSpan.Zero);
            query = query.Where(e => e.ServerTimestampUtc < cursorTimestamp
                || (e.ServerTimestampUtc == cursorTimestamp && e.Id.CompareTo(cursorId) < 0));
        }

        List<BeaconEproSubmissionSummary> rows = await query
            .OrderByDescending(e => e.ServerTimestampUtc)
            .ThenByDescending(e => e.Id)
            .Take(boundedLimit + 1)
            .Select(e => new BeaconEproSubmissionSummary(
                e.Id, e.ParticipantKey, e.DiaryId, e.IdempotencyKey, e.ConsentRevision,
                e.DeviceTimestampUtc, e.ServerTimestampUtc, e.AnswersJson, e.SyncStatus))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        bool hasMore = rows.Count > boundedLimit;
        if (hasMore)
        {
            rows.RemoveAt(boundedLimit);
        }

        string? nextCursor = hasMore && rows.Count > 0
            ? BeaconCursorCodec.Encode(rows[^1].ServerTimestampUtc, rows[^1].Id)
            : null;

        return new BeaconPage<BeaconEproSubmissionSummary>(rows, nextCursor, hasMore);
    }

    public async Task<IReadOnlyList<BeaconEproQuarantineSummary>> ListQuarantinedAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId? participantKey = null,
        CancellationToken cancellationToken = default) =>
        (await ListQuarantinedPageAsync(tenantKey, studyKey, participantKey, caller: null, limit: null, cursor: null, cancellationToken)
            .ConfigureAwait(false)).Items;

    public async Task<BeaconPage<BeaconEproQuarantineSummary>> ListQuarantinedPageAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId? participantKey = null,
        GxPCallerContext? caller = null,
        int? limit = null,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        int boundedLimit = BeaconCursorCodec.ClampLimit(limit);
        long cursorTicks = 0;
        Guid cursorId = Guid.Empty;
        bool hasCursor = !string.IsNullOrWhiteSpace(cursor);
        if (hasCursor && !BeaconCursorCodec.TryDecode(cursor, out cursorTicks, out cursorId))
        {
            throw new BeaconInvalidCursorException("Malformed pagination cursor.");
        }

        IQueryable<BeaconEproQuarantinedSubmission> query = db.EproQuarantinedSubmissions
            .AsNoTracking()
            .Where(e => e.TenantId == tenantKey && e.StudyKey == studyKey);

        if (participantKey.HasValue)
        {
            ClinicalParticipantId pid = participantKey.Value;
            query = query.Where(e => e.ParticipantKey == pid);
        }
        else if (caller is not null && !BeaconStaffSiteScopeGuard.HasWildcardSiteAccess(caller))
        {
            HashSet<ClinicalParticipantId>? authorized = await _siteScopeGuard
                .ResolveAuthorizedParticipantKeysAsync(caller, tenantKey, studyKey, cancellationToken)
                .ConfigureAwait(false);
            if (authorized is { Count: 0 })
            {
                return new BeaconPage<BeaconEproQuarantineSummary>([], null, false);
            }

            if (authorized is not null)
            {
                query = query.Where(e => authorized.Contains(e.ParticipantKey));
            }
        }

        if (hasCursor)
        {
            var cursorTimestamp = new DateTimeOffset(cursorTicks, TimeSpan.Zero);
            query = query.Where(e => e.UpdatedAtUtc < cursorTimestamp
                || (e.UpdatedAtUtc == cursorTimestamp && e.Id.CompareTo(cursorId) < 0));
        }

        List<BeaconEproQuarantineSummary> rows = await query
            .OrderByDescending(e => e.UpdatedAtUtc)
            .ThenByDescending(e => e.Id)
            .Take(boundedLimit + 1)
            .Select(e => new BeaconEproQuarantineSummary(
                e.Id, e.ParticipantKey, e.DiaryId, e.IdempotencyKey, e.DeviceTimestampUtc,
                e.ValidationErrorsJson, e.Status, e.UpdatedAtUtc))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        bool hasMore = rows.Count > boundedLimit;
        if (hasMore)
        {
            rows.RemoveAt(boundedLimit);
        }

        string? nextCursor = hasMore && rows.Count > 0
            ? BeaconCursorCodec.Encode(rows[^1].UpdatedAtUtc, rows[^1].Id)
            : null;

        return new BeaconPage<BeaconEproQuarantineSummary>(rows, nextCursor, hasMore);
    }

    public async Task<IReadOnlyList<BeaconEproDefeatedSummary>> ListDefeatedAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId? participantKey = null,
        CancellationToken cancellationToken = default) =>
        (await ListDefeatedPageAsync(tenantKey, studyKey, participantKey, caller: null, limit: null, cursor: null, cancellationToken)
            .ConfigureAwait(false)).Items;

    public async Task<BeaconPage<BeaconEproDefeatedSummary>> ListDefeatedPageAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId? participantKey = null,
        GxPCallerContext? caller = null,
        int? limit = null,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        int boundedLimit = BeaconCursorCodec.ClampLimit(limit);
        long cursorTicks = 0;
        Guid cursorId = Guid.Empty;
        bool hasCursor = !string.IsNullOrWhiteSpace(cursor);
        if (hasCursor && !BeaconCursorCodec.TryDecode(cursor, out cursorTicks, out cursorId))
        {
            throw new BeaconInvalidCursorException("Malformed pagination cursor.");
        }

        IQueryable<BeaconEproDefeatedSubmission> query = db.EproDefeatedSubmissions
            .AsNoTracking()
            .Where(e => e.TenantId == tenantKey && e.StudyKey == studyKey);

        if (participantKey.HasValue)
        {
            ClinicalParticipantId pid = participantKey.Value;
            query = query.Where(e => e.ParticipantKey == pid);
        }
        else if (caller is not null && !BeaconStaffSiteScopeGuard.HasWildcardSiteAccess(caller))
        {
            HashSet<ClinicalParticipantId>? authorized = await _siteScopeGuard
                .ResolveAuthorizedParticipantKeysAsync(caller, tenantKey, studyKey, cancellationToken)
                .ConfigureAwait(false);
            if (authorized is { Count: 0 })
            {
                return new BeaconPage<BeaconEproDefeatedSummary>([], null, false);
            }

            if (authorized is not null)
            {
                query = query.Where(e => authorized.Contains(e.ParticipantKey));
            }
        }

        if (hasCursor)
        {
            var cursorTimestamp = new DateTime(cursorTicks, DateTimeKind.Utc);
            query = query.Where(e => e.CreatedAt < cursorTimestamp
                || (e.CreatedAt == cursorTimestamp && e.Id.CompareTo(cursorId) < 0));
        }

        List<BeaconEproDefeatedSummary> rows = await query
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Take(boundedLimit + 1)
            .Select(e => new BeaconEproDefeatedSummary(
                e.Id, e.ParticipantKey, e.DiaryId, e.IdempotencyKey, e.WinningSubmissionId,
                e.DeviceTimestampUtc, e.Status, e.CreatedAt))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        bool hasMore = rows.Count > boundedLimit;
        if (hasMore)
        {
            rows.RemoveAt(boundedLimit);
        }

        string? nextCursor = hasMore && rows.Count > 0
            ? BeaconCursorCodec.Encode(rows[^1].CreatedAtUtc, rows[^1].Id)
            : null;

        return new BeaconPage<BeaconEproDefeatedSummary>(rows, nextCursor, hasMore);
    }
}
