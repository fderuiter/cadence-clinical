using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Blueprint.Compiler;
using Cadence.Products.Blueprint.Contracts;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Blueprint.Endpoints;

/// <summary>
/// Minimal API route registrations for Cadence Blueprint protocol compilation and amendment impact analysis.
/// </summary>
public static class BlueprintEndpoints
{
    /// <summary>
    /// Maps Blueprint endpoints under <c>/api/v1/blueprint</c> guarded by <c>RequireAuthorization</c>
    /// and <c>RequireGxPCapability</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapBlueprintEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/blueprint")
            .WithTags("Blueprint");

        group.MapPost("/compilations", CompileProtocolAsync)
            .WithName("BlueprintCompileProtocol")
            .RequireGxPCapability("blueprint.compilations.write")
            .Produces<BlueprintCompilationArtifact>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        group.MapGet("/compilations", ListCompilationsAsync)
            .WithName("BlueprintListCompilations")
            .RequireGxPCapability("blueprint.compilations.read")
            .Produces<IReadOnlyList<BlueprintCompilationArtifact>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/amendments/impact", AnalyzeAmendmentImpactAsync)
            .WithName("BlueprintAnalyzeAmendmentImpact")
            .RequireGxPCapability("blueprint.amendments.analyze")
            .Produces<AmendmentBlastRadiusReport>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/amendments/impact", ListAmendmentImpactsAsync)
            .WithName("BlueprintListAmendmentImpacts")
            .RequireGxPCapability("blueprint.amendments.read")
            .Produces<IReadOnlyList<AmendmentBlastRadiusReport>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return endpoints;
    }

    private static async Task<IResult> CompileProtocolAsync(
        [FromBody] BlueprintCompilationRequest request,
        [FromServices] IBlueprintCompilerService compilerService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "Requested tenant scope does not match the authenticated caller tenant.");
        }

        try
        {
            BlueprintCompilationArtifact artifact = await compilerService
                .CompileProtocolAsync(caller, request, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(artifact);
        }
        catch (BlueprintCompilationException ex)
        {
            var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["problems"] = ex.Problems,
                ["notes"] = ex.Notes,
            };
            return TypedResults.Problem(
                statusCode: ex.StatusCode,
                title: ex.ErrorCode,
                detail: ex.Message,
                extensions: extensions);
        }
        catch (JsonException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "BLUEPRINT.INVALID_USDM_JSON",
                detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "BLUEPRINT.INVALID_REQUEST",
                detail: ex.Message);
        }
    }

    private static async Task<IResult> ListCompilationsAsync(
        [FromQuery] Guid studyKey,
        [FromQuery] string? protocolVersion,
        [FromServices] IBlueprintCompilerService compilerService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<BlueprintCompilationArtifact> builds = await compilerService
            .ListCompilationsAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken)
            .ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(protocolVersion))
        {
            string trimmed = protocolVersion.Trim();
            builds = [.. builds.Where(b => string.Equals(b.ProtocolVersion, trimmed, StringComparison.Ordinal))];
        }

        return TypedResults.Ok(builds);
    }

    private static async Task<IResult> AnalyzeAmendmentImpactAsync(
        [FromBody] AmendmentImpactRequest request,
        [FromServices] IBlueprintCompilerService compilerService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "Requested tenant scope does not match the authenticated caller tenant.");
        }

        try
        {
            AmendmentBlastRadiusReport report = await compilerService
                .AnalyzeAmendmentImpactAsync(caller, request, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(report);
        }
        catch (BlueprintSimulationException ex)
        {
            return TypedResults.Problem(
                statusCode: ex.StatusCode,
                title: ex.ErrorCode,
                detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "BLUEPRINT.INVALID_REQUEST",
                detail: ex.Message);
        }
    }

    private static async Task<IResult> ListAmendmentImpactsAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IBlueprintCompilerService compilerService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<AmendmentBlastRadiusReport> impacts = await compilerService
            .ListAmendmentImpactsAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(impacts);
    }
}
