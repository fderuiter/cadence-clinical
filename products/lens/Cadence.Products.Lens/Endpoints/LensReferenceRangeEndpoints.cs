using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Persistence;
using Cadence.Products.Lens.ReferenceRanges;
using Cadence.Products.Lens.ReferenceRanges.Import;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Lens.Endpoints;

internal static partial class LensEndpoints
{
    private static void MapRangeEndpoints(RouteGroupBuilder group)
    {
        Describe<IReadOnlyList<LensReferenceRangeSummary>>(
            group.MapGet("/reference-ranges", ListRangesAsync), "LensListReferenceRanges", "lens.reference_ranges.read");
        Describe<LensReferenceRangeSummary>(
            group.MapGet("/reference-ranges/{id:guid}", GetRangeAsync), "LensGetReferenceRange", "lens.reference_ranges.read");
        Describe<LensReferenceRangeSummary>(
            group.MapPut("/reference-ranges/{id:guid}", ReviseRangeAsync), "LensReviseReferenceRange", "lens.reference_ranges.write");
        Describe<LensReferenceRangeSummary>(
            group.MapPost("/reference-ranges/{id:guid}/deactivate", DeactivateRangeAsync), "LensDeactivateReferenceRange", "lens.reference_ranges.write");
        Describe<LensReferenceRangeSummary>(
            group.MapDelete("/reference-ranges/{id:guid}", DeleteRangeAsync), "LensDeleteReferenceRange", "lens.reference_ranges.write");
    }

    private static Task<IResult> ListRangesAsync(
        [FromQuery(Name = "study_id")] string studyId,
        [FromQuery(Name = "site_id")] string? siteId,
        LensReferenceRangeService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken) =>
        ReadRangesAsync(studyId, siteId, null, service, scope.ResolveCaller(context), cancellationToken);

    private static Task<IResult> GetRangeAsync(
        Guid id,
        [FromQuery(Name = "study_id")] string studyId,
        [FromQuery(Name = "site_id")] string? siteId,
        LensReferenceRangeService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken) =>
        ReadRangesAsync(studyId, siteId, id, service, scope.ResolveCaller(context), cancellationToken);

    private static Task<IResult> ReviseRangeAsync(
        Guid id,
        [FromBody] LensReferenceRangeRevisionRequest request,
        IGxPScopeGuard scope,
        IGxPCommandDispatcher dispatcher,
        HttpContext context,
        CancellationToken cancellationToken) =>
        request.Replacement is null
            ? Task.FromResult<IResult>(TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Provide the replacement interval."))
            : DispatchAsync(dispatcher, new LensReviseReferenceRange(scope.ResolveCaller(context), id, request),
                static result => TypedResults.Ok(result.ReferenceRange), cancellationToken);

    private static Task<IResult> DeactivateRangeAsync(
        Guid id,
        [FromBody] LensReferenceRangeRevisionRequest request,
        IGxPScopeGuard scope,
        IGxPCommandDispatcher dispatcher,
        HttpContext context,
        CancellationToken cancellationToken) =>
        request.Replacement is not null
            ? Task.FromResult<IResult>(TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Deactivation accepts the expected version and reason for change."))
            : DispatchAsync(dispatcher, new LensReviseReferenceRange(scope.ResolveCaller(context), id, request),
                static result => TypedResults.Ok(result.ReferenceRange), cancellationToken);

    private static async Task<IResult> DeleteRangeAsync(
        Guid id,
        LensDbContext db,
        IGxPScopeGuard scope,
        IGxPCommandDispatcher dispatcher,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scope.ResolveCaller(context);
        if (context.Request.ContentLength is > 0)
        {
            LensReferenceRangeRevisionRequest? body = await context.Request
                .ReadFromJsonAsync<LensReferenceRangeRevisionRequest>(cancellationToken)
                .ConfigureAwait(false);
            if (body is null)
            {
                return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Provide a valid deactivation request.");
            }

            if (body.Replacement is not null)
            {
                return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Deactivation accepts the expected version and reason for change.");
            }

            return await DispatchAsync(dispatcher, new LensReviseReferenceRange(caller, id, body),
                static result => TypedResults.Ok(result.ReferenceRange), cancellationToken).ConfigureAwait(false);
        }

        LensReferenceRange? existing = await db.ReferenceRanges.AsNoTracking()
            .SingleOrDefaultAsync(range => range.Id == id && range.TenantId == caller.TenantId && range.IsActive, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            return TypedResults.NotFound();
        }

        string? headerReason = context.Request.Headers["X-Change-Reason"].FirstOrDefault();
        string reason = string.IsNullOrWhiteSpace(headerReason) ? "Deactivating lab reference range." : headerReason.Trim();
        long expectedVersion = long.TryParse(context.Request.Query["expected_version"].FirstOrDefault(), out long parsed)
            ? parsed
            : existing.VersionIndex;

        var request = new LensReferenceRangeRevisionRequest(existing.StudyKey, existing.SiteKey, expectedVersion, reason, Replacement: null);
        return await DispatchAsync(dispatcher, new LensReviseReferenceRange(caller, id, request),
            static result => TypedResults.Ok(result.ReferenceRange), cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IResult> ReadRangesAsync(
        string studyId,
        string? siteId,
        Guid? id,
        LensReferenceRangeService service,
        GxPCallerContext caller,
        CancellationToken cancellationToken)
    {
        if (!LensLabImportService.TryScope(studyId, siteId, out ClinicalStudyId study, out ClinicalSiteId? site))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Provide a valid study UUID and optional site UUID.");
        }

        try
        {
            IReadOnlyList<LensReferenceRangeSummary> ranges = await service.ReadAsync(caller, study, site, id, cancellationToken)
                .ConfigureAwait(false);
            if (id is null)
            {
                return TypedResults.Ok(ranges);
            }

            return ranges.SingleOrDefault() is { } range ? TypedResults.Ok(range) : TypedResults.NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return TypedResults.Forbid();
        }
    }
}
