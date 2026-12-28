using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
            .RequireGxPCapability("blueprint.compilations.write", static context => BodyStudy<BlueprintCompilationRequest>(context, static r => r.StudyKey))
            .Produces<BlueprintCompilationArtifact>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        group.MapGet("/compilations", ListCompilationsAsync)
            .WithName("BlueprintListCompilations")
            .RequireGxPCapability("blueprint.compilations.read", QueryStudy)
            .Produces<IReadOnlyList<BlueprintCompilationArtifact>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/compilations/{buildId:guid}", GetCompilationAsync)
            .WithName("BlueprintGetCompilation")
            .RequireGxPCapability("blueprint.compilations.read")
            .RequireGxPRecordScope(new BlueprintBuildScopeFilter("blueprint.compilations.read"))
            .Produces<BlueprintCompilationDetail>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/compilations/{buildId:guid}/artifacts/{artifactType}", DownloadCompilationArtifactAsync)
            .WithName("BlueprintDownloadCompilationArtifact")
            .RequireGxPCapability("blueprint.compilations.read")
            .RequireGxPRecordScope(new BlueprintBuildScopeFilter("blueprint.compilations.read"))
            .Produces(StatusCodes.Status200OK, contentType: "application/json")
            .Produces(StatusCodes.Status200OK, contentType: "application/xml")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/compilations/{buildId:guid}/promote", PromoteCompilationAsync)
            .WithName("BlueprintPromoteCompilation")
            .RequireGxPCapability("blueprint.compilations.promote")
            .RequireGxPRecordScope(new BlueprintBuildScopeFilter("blueprint.compilations.promote"))
            .RequireGxPProductSignature(
                "blueprint.compilations.promote",
                static http => http.Request.Path.Value ?? "/api/v1/blueprint/compilations/promote")
            .Produces<BlueprintPromotionResult>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status423Locked)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPost("/amendments/impact", AnalyzeAmendmentImpactAsync)
            .WithName("BlueprintAnalyzeAmendmentImpact")
            .RequireGxPCapability("blueprint.amendments.analyze", static context => BodyStudy<AmendmentImpactRequest>(context, static r => r.StudyKey))
            .Produces<AmendmentBlastRadiusReport>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status423Locked);

        group.MapGet("/amendments/impact", ListAmendmentImpactsAsync)
            .WithName("BlueprintListAmendmentImpacts")
            .RequireGxPCapability("blueprint.amendments.read", QueryStudy)
            .Produces<IReadOnlyList<AmendmentBlastRadiusReport>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapBlueprintAssuranceEndpoints();

        return endpoints;
    }

    /// <summary>The study the request body acts on, so a study named elsewhere in the request cannot authorize it.</summary>
    private static string? BodyStudy<TRequest>(EndpointFilterInvocationContext context, Func<TRequest, ClinicalStudyId> study) =>
        context.Arguments.OfType<TRequest>().FirstOrDefault() is { } request && !study(request).IsEmpty
            ? study(request).ToString()
            : null;

    /// <summary>The study the list is read for, so a study named elsewhere in the request cannot authorize it.</summary>
    private static string? QueryStudy(EndpointFilterInvocationContext context) =>
        context.Arguments.OfType<Guid>().FirstOrDefault() is var studyKey && studyKey != Guid.Empty
            ? new ClinicalStudyId(studyKey).ToString()
            : null;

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

    private static async Task<IResult> GetCompilationAsync(
        [FromRoute] Guid buildId,
        [FromServices] IBlueprintCompilerService compilerService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        BlueprintCompilationDetail? detail = await compilerService
            .GetCompilationAsync(caller.TenantId, buildId, cancellationToken)
            .ConfigureAwait(false);
        if (detail is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "BLUEPRINT.BUILD_NOT_FOUND",
                detail: $"Blueprint compilation build '{buildId:D}' was not found.");
        }

        return TypedResults.Ok(detail);
    }

    private static async Task<IResult> DownloadCompilationArtifactAsync(
        [FromRoute] Guid buildId,
        [FromRoute] string artifactType,
        [FromServices] IBlueprintCompilerService compilerService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        BlueprintArtifactDownload? download;
        try
        {
            download = await compilerService
                .GetCompilationArtifactAsync(caller.TenantId, buildId, artifactType, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "BLUEPRINT.INVALID_ARTIFACT_TYPE",
                detail: ex.Message);
        }

        if (download is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "BLUEPRINT.ARTIFACT_NOT_FOUND",
                detail: $"Compiled artifact '{artifactType}' for build '{buildId:D}' was not found.");
        }

        httpContext.Response.Headers.ETag = $"\"{download.Sha256}\"";
        httpContext.Response.Headers["X-Content-SHA256"] = download.Sha256;
        byte[] payloadBytes = Encoding.UTF8.GetBytes(download.Content);
        return TypedResults.File(
            payloadBytes,
            contentType: download.ContentType,
            fileDownloadName: download.FileName);
    }

    private static async Task<IResult> PromoteCompilationAsync(
        [FromRoute] Guid buildId,
        [FromBody] BlueprintPromotionRequest request,
        [FromServices] IBlueprintPromotionService promotionService,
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

        string verifiedSigner = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? signatureTokenId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);

        try
        {
            BlueprintPromotionResult result = await promotionService
                .PromoteBuildAsync(caller, buildId, request, verifiedSigner, signatureTokenId, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(result);
        }
        catch (BlueprintPromotionException ex)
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
