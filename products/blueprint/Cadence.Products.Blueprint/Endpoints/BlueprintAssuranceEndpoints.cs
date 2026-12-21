using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Products.Blueprint.Contracts;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Blueprint.Endpoints;

/// <summary>
/// Capability-guarded Minimal API endpoints for live Blueprint form specification assurance,
/// rule validation/preview, and fail-closed terminology binding compatibility
/// (<c>WORK-FEAT-720</c>, <c>726</c>, <c>728</c>, <c>729</c>, <c>732</c>).
/// </summary>
public static class BlueprintAssuranceEndpoints
{
    /// <summary>
    /// Maps live Blueprint assurance endpoints onto the <c>/api/v1/blueprint</c> route group.
    /// </summary>
    public static RouteGroupBuilder MapBlueprintAssuranceEndpoints(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapPost("/specifications/validate", ValidateSpecificationAsync)
            .WithName("BlueprintValidateSpecification")
            .RequireGxPCapability("blueprint.compilations.write")
            .Produces<BlueprintSpecificationValidationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/rules/validate", ValidateRuleAsync)
            .WithName("BlueprintValidateRule")
            .RequireGxPCapability("blueprint.compilations.write")
            .Produces<BlueprintRuleValidationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/rules/preview", PreviewRuleAsync)
            .WithName("BlueprintPreviewRule")
            .RequireGxPCapability("blueprint.compilations.read")
            .Produces<BlueprintRulePreviewResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/terminology/search", SearchTerminologyAsync)
            .WithName("BlueprintSearchTerminology")
            .RequireGxPCapability("blueprint.compilations.read")
            .Produces<BlueprintTerminologySearchResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPost("/terminology/compatibility", CheckTerminologyCompatibilityAsync)
            .WithName("BlueprintCheckTerminologyCompatibility")
            .RequireGxPCapability("blueprint.compilations.read")
            .Produces<BlueprintTerminologyCompatibilityResponse>(StatusCodes.Status200OK)
            .Produces<BlueprintTerminologyCompatibilityResponse>(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return group;
    }

    private static async Task<IResult> ValidateSpecificationAsync(
        [FromBody] BlueprintSpecificationValidationRequest request,
        [FromServices] IBlueprintAssuranceService assuranceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        BlueprintSpecificationValidationResponse response = await assuranceService
            .ValidateSpecificationAsync(caller, request, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(response);
    }

    private static async Task<IResult> ValidateRuleAsync(
        [FromBody] BlueprintRuleValidationRequest request,
        [FromServices] IBlueprintAssuranceService assuranceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        BlueprintRuleValidationResponse response = await assuranceService
            .ValidateRuleAsync(caller, request, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(response);
    }

    private static async Task<IResult> PreviewRuleAsync(
        [FromBody] BlueprintRuleValidationRequest request,
        [FromServices] IBlueprintAssuranceService assuranceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        BlueprintRulePreviewResponse response = await assuranceService
            .PreviewRuleAsync(caller, request, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(response);
    }

    private static async Task<IResult> SearchTerminologyAsync(
        [FromQuery] string term,
        [FromServices] IBlueprintAssuranceService assuranceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (string.IsNullOrWhiteSpace(term))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "BLUEPRINT.INVALID_TERMINOLOGY_QUERY",
                detail: "Query parameter 'term' is required.");
        }

        BlueprintTerminologySearchResponse response = await assuranceService
            .SearchTerminologyAsync(caller, term, cancellationToken)
            .ConfigureAwait(false);
        if (!response.ServiceAvailable)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "BLUEPRINT.TERMINOLOGY_UNAVAILABLE",
                detail: "Concept Registry lookup failed — certification blocked.");
        }

        return TypedResults.Ok(response);
    }

    private static async Task<IResult> CheckTerminologyCompatibilityAsync(
        [FromBody] BlueprintTerminologyCompatibilityRequest request,
        [FromServices] IBlueprintAssuranceService assuranceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        BlueprintTerminologyCompatibilityResponse response = await assuranceService
            .CheckTerminologyCompatibilityAsync(caller, request, cancellationToken)
            .ConfigureAwait(false);

        if (!response.ServiceAvailable)
        {
            return TypedResults.Json(response, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (!response.Compatible)
        {
            return TypedResults.Json(response, statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        return TypedResults.Ok(response);
    }
}
