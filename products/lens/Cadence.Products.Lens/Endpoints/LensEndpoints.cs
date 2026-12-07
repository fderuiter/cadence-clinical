using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Security;
using Cadence.Products.Lens.Contracts;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Lens.Endpoints;

internal static partial class LensEndpoints
{
    public static void MapLensEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/lens")
            .WithTags("Lens");

        Describe<LensRecordReceipt>(
            group.MapPost("/reference-ranges", CreateReferenceRangeAsync),
            "LensCreateReferenceRange",
            "lens.reference_ranges.write");
        Describe<LensLabFlag>(
            group.MapPost("/central-labs/flags", FlagLabObservationAsync),
            "LensFlagLabObservation",
            "lens.central_labs.write");
        Describe<LensImagingReview>(
            group.MapPost("/imaging/reviews", RecordImagingReviewAsync),
            "LensRecordImagingReview",
            "lens.imaging.write")
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        Describe<LensRecordReceipt>(
            group.MapPost("/telemetry", RecordTelemetryAsync),
            "LensRecordTelemetry",
            "lens.telemetry.write");
        MapImportEndpoints(group);
        MapRangeEndpoints(group);
        MapToxicityEndpoints(group);
    }

    private static RouteHandlerBuilder Describe<TResponse>(RouteHandlerBuilder endpoint, string name, string capability) =>
        endpoint.WithName(name)
            .RequireGxPCapability(capability)
            .Produces<TResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static Task<IResult> CreateReferenceRangeAsync(
        [FromBody] LensReferenceRangeRequest request,
        IGxPScopeGuard guard,
        IGxPCommandDispatcher dispatcher,
        HttpContext context,
        CancellationToken cancellationToken) =>
        DispatchAsync(dispatcher, new LensCreateReferenceRange(guard.ResolveCaller(context), request),
            static result => TypedResults.Ok(new LensRecordReceipt(result.Id, result.RecordedAt)), cancellationToken);

    private static Task<IResult> FlagLabObservationAsync(
        [FromBody] LensLabFlagRequest request,
        IGxPScopeGuard guard,
        IGxPCommandDispatcher dispatcher,
        HttpContext context,
        CancellationToken cancellationToken) =>
        DispatchAsync(dispatcher, new LensFlagLabObservation(guard.ResolveCaller(context), request),
            static result => TypedResults.Ok(result.LabFlag), cancellationToken);

    private static Task<IResult> RecordImagingReviewAsync(
        [FromBody] LensImagingReviewRequest request,
        IGxPScopeGuard guard,
        IGxPCommandDispatcher dispatcher,
        HttpContext context,
        CancellationToken cancellationToken) =>
        DispatchAsync(dispatcher, new LensRecordImagingReview(guard.ResolveCaller(context), request),
            static result => TypedResults.Ok(result.ImagingReview), cancellationToken);

    private static Task<IResult> RecordTelemetryAsync(
        [FromBody] LensTelemetryRequest request,
        IGxPScopeGuard guard,
        IGxPCommandDispatcher dispatcher,
        HttpContext context,
        CancellationToken cancellationToken) =>
        DispatchAsync(dispatcher, new LensRecordTelemetry(guard.ResolveCaller(context), request),
            static result => TypedResults.Ok(new LensRecordReceipt(result.Id, result.RecordedAt)), cancellationToken);

    private static async Task<IResult> DispatchAsync<TCommand>(
        IGxPCommandDispatcher dispatcher,
        TCommand command,
        Func<LensWriteResult, IResult> success,
        CancellationToken cancellationToken)
        where TCommand : LensCommand
    {
        GxPCommandResult<LensWriteResult> result = await dispatcher.DispatchAsync<TCommand, LensWriteResult>(command, cancellationToken)
            .ConfigureAwait(false);
        if (result.IsSuccess)
        {
            return success(result.Value!);
        }

        return TypedResults.Problem(statusCode: ErrorStatus(result.ErrorCode), title: result.ErrorCode, detail: result.ErrorMessage);
    }

    private static int ErrorStatus(string? code) => code switch
    {
        "LENS.OUTSIDE_SCOPE" => StatusCodes.Status403Forbidden,
        "LENS.EVIDENCE_NOT_FOUND" => StatusCodes.Status404NotFound,
        "LENS.SCOPE_NOT_WRITABLE" or "LENS.STALE_RANGE_REVISION" => StatusCodes.Status409Conflict,
        "LENS.IMAGING_UNAVAILABLE" => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status400BadRequest,
    };
}
