using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Lens.ReferenceRanges;

internal sealed record LensReviseReferenceRange(
    GxPCallerContext Caller,
    Guid RangeId,
    LensReferenceRangeRevisionRequest Request)
    : LensCommand(Caller, Request.ReasonForChange);

internal sealed class LensReferenceRangeService(
    LensDbContext db, IGxPScopeGuard scope, IGxPClock clock, IGxPClinicalWriteLock writeLock)
    : IGxPCommandHandler<LensReviseReferenceRange, LensWriteResult>
{
    public async Task<IReadOnlyList<LensReferenceRangeSummary>> ReadAsync(
        GxPCallerContext caller,
        ClinicalStudyId study,
        ClinicalSiteId? site,
        Guid? id,
        CancellationToken cancellationToken)
    {
        if (!LensScope.CanAccess(scope, caller, study, site))
        {
            throw new UnauthorizedAccessException();
        }

        IQueryable<LensReferenceRange> query = db.ReferenceRanges.AsNoTracking()
            .Where(range => range.TenantId == caller.TenantId && range.StudyKey == study && range.IsActive);
        if (site.HasValue)
        {
            query = query.Where(range => range.SiteKey == null || range.SiteKey == site);
        }

        if (id.HasValue)
        {
            query = query.Where(range => range.Id == id);
        }

        List<LensReferenceRange> rows = await query.OrderBy(range => range.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(Summarize).OrderBy(range => range.Interval.TestCode, StringComparer.Ordinal).ToArray();
    }

    public async Task<GxPCommandResult<LensWriteResult>> HandleAsync(
        LensReviseReferenceRange command, CancellationToken cancellationToken)
    {
        LensReferenceRangeRevisionRequest request = command.Request;
        if (!LensScope.CanAccess(scope, command.Caller, request.StudyKey, request.SiteKey))
        {
            return GxPCommandResult<LensWriteResult>.Failure("LENS.OUTSIDE_SCOPE", "The laboratory range is outside the caller's study or site scope.");
        }

        if (request.ExpectedVersion < 1
            || request.Replacement is { } replacement && (!LensReferenceRange.IsValid(replacement)
                || replacement.StudyKey != request.StudyKey || replacement.SiteKey != request.SiteKey))
        {
            return GxPCommandResult<LensWriteResult>.Failure("LENS.INVALID_REQUEST", "Provide a valid expected version and replacement interval within the same study and site.");
        }

        if (!await writeLock.IsWritableAsync(request.StudyKey.ToString(), request.SiteKey?.ToString(), null, cancellationToken).ConfigureAwait(false))
        {
            return GxPCommandResult<LensWriteResult>.Failure("LENS.SCOPE_NOT_WRITABLE", "The kernel did not confirm write access to the clinical scope.");
        }

        try
        {
            return await db.ExecuteGxPProductWriteAsync(async ct =>
            {
                LensReferenceRange? row = await db.ReferenceRanges.SingleOrDefaultAsync(
                    range => range.Id == command.RangeId && range.StudyKey == request.StudyKey
                        && range.SiteKey == request.SiteKey && range.TenantId == command.TenantId && range.IsActive,
                    ct).ConfigureAwait(false);
                if (row is null)
                {
                    return GxPCommandResult<LensWriteResult>.Failure("LENS.EVIDENCE_NOT_FOUND", "The active reference range was not found.");
                }

                if (row.VersionIndex != request.ExpectedVersion)
                {
                    return VersionConflict();
                }

                row.IsActive = request.Replacement is not null;
                if (request.Replacement is { } interval)
                {
                    row.PayloadJson = JsonSerializer.Serialize(interval with { ReasonForChange = command.ReasonForChange });
                }

                row.ReasonForChange = command.ReasonForChange;
                row.VersionIndex = checked(row.VersionIndex + 1);
                var summary = Summarize(row);
                return GxPCommandResult<LensWriteResult>.Success(new LensWriteResult(row.Id, clock.UtcNow, ReferenceRange: summary));
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return VersionConflict();
        }
    }

    private static LensReferenceRangeSummary Summarize(LensReferenceRange row) =>
        new(row.Id, row.VersionIndex, row.IsActive, JsonSerializer.Deserialize<LensReferenceRangeRequest>(row.PayloadJson)!);

    private static GxPCommandResult<LensWriteResult> VersionConflict() =>
        GxPCommandResult<LensWriteResult>.Failure("LENS.STALE_RANGE_REVISION", "The range changed since it was read.");
}
