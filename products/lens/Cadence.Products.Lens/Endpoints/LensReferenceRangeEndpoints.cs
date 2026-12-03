using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.ReferenceRanges;
using Cadence.Products.Lens.ReferenceRanges.Import;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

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
