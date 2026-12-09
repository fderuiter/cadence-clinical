using System;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Folio.Endpoints;

/// <summary>
/// Minimal API route registrations for Cadence Folio durable eSource attestation, medical coding synonyms,
/// and subject enrollment synchronization under <c>/api/v1/folio</c>.
/// Core EDC routes live on <c>Cadence.Products.Folio.Ecrf</c> (<c>/api/v1/execution/forms/*</c>, ADR-PLATFORM-20261209).
/// </summary>
public static partial class FolioEndpoints
{
    /// <summary>
    /// Maps active Cadence Folio endpoints guarded by <c>RequireAuthorization</c> and <c>RequireGxPCapability</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapFolioEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/folio")
            .WithTags("Folio");

        MapReviewAndSyncEndpoints(group);
        group.MapFolioSynonymRoutes();
        return endpoints;
    }

    private static IResult TenantMismatchProblem() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Forbidden",
            detail: "Requested tenant scope does not match the authenticated caller tenant.");

    private static IResult ForbiddenProblem(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: title, detail: detail);

    private static IResult BadRequestProblem(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: title, detail: detail);

    private static IResult NotFoundProblem(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: title, detail: detail);

    private static IResult ConflictProblem(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);

    private static IResult LockedProblem(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status423Locked, title: title, detail: detail);
}
