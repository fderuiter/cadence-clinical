using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Quality;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Assure.Endpoints;

/// <summary>
/// Minimal API route registrations for persisted Assure PDF/A-2b inspection binder
/// listing, metadata retrieval, binary download, and 1-byte tamper verification.
/// </summary>
internal static class AssureBinderEndpoints
{
    public static RouteGroupBuilder MapAssureBinderEndpoints(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/inspection-binders", ListInspectionBindersAsync)
            .WithName("AssureListInspectionBinders")
            .RequireGxPCapability("assure.inspection.export")
            .Produces<InspectionBinderListPage>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/inspection-binders/{binderId:guid}", GetInspectionBinderAsync)
            .WithName("AssureGetInspectionBinder")
            .RequireGxPCapability("assure.inspection.export")
            .Produces<InspectionBinderDetail>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/inspection-binders/{binderId:guid}/download", DownloadInspectionBinderAsync)
            .WithName("AssureDownloadInspectionBinder")
            .RequireGxPCapability("assure.inspection.export")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/inspection-binders/{binderId:guid}/verify", VerifyInspectionBinderAsync)
            .WithName("AssureVerifyInspectionBinder")
            .RequireGxPCapability("assure.inspection.export")
            .Produces<InspectionBinderVerificationResult>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/inspection-binders/{binderId:guid}/proofs", GetInspectionBinderProofsAsync)
            .WithName("AssureGetInspectionBinderProofs")
            .RequireGxPCapability("assure.inspection.export")
            .Produces<InspectionBinderMerkleProofPage>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/binders/{binderId:guid}/proofs", GetInspectionBinderProofsAsync)
            .WithName("AssureGetBinderProofs")
            .RequireGxPCapability("assure.inspection.export")
            .Produces<InspectionBinderMerkleProofPage>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return group;
    }

    private static async Task<IResult> ListInspectionBindersAsync(
        [FromQuery] Guid studyKey,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromServices] IAssureInspectionBinderService binderService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        var studyId = new ClinicalStudyId(studyKey);
        if (AssureEndpointGuards.ValidateStudyScope(scopeGuard, caller, studyId) is { } scopeError)
        {
            return scopeError;
        }

        InspectionBinderListPage result = await binderService
            .ListInspectionBindersAsync(caller.TenantId, studyId, page ?? 1, pageSize ?? 25, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(result);
    }

    private static async Task<IResult> GetInspectionBinderAsync(
        Guid binderId,
        [FromServices] IAssureInspectionBinderService binderService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        InspectionBinderDetail? detail = await binderService
            .GetInspectionBinderAsync(caller.TenantId, binderId, cancellationToken)
            .ConfigureAwait(false);
        if (detail is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "ASSURE.BINDER_NOT_FOUND",
                detail: $"Inspection binder {binderId:D} was not found.");
        }

        if (AssureEndpointGuards.ValidateStudyScope(scopeGuard, caller, detail.Summary.StudyKey) is { } scopeError)
        {
            return scopeError;
        }

        return TypedResults.Ok(detail);
    }

    private static async Task<IResult> DownloadInspectionBinderAsync(
        Guid binderId,
        [FromServices] IAssureInspectionBinderService binderService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        InspectionBinderDetail? detail = await binderService
            .GetInspectionBinderAsync(caller.TenantId, binderId, cancellationToken)
            .ConfigureAwait(false);
        if (detail is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "ASSURE.BINDER_NOT_FOUND",
                detail: $"Inspection binder {binderId:D} was not found.");
        }

        if (AssureEndpointGuards.ValidateStudyScope(scopeGuard, caller, detail.Summary.StudyKey) is { } scopeError)
        {
            return scopeError;
        }

        InspectionBinderDownload? download = await binderService
            .DownloadInspectionBinderAsync(caller.TenantId, binderId, cancellationToken)
            .ConfigureAwait(false);
        if (download is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "ASSURE.BINDER_NOT_FOUND",
                detail: $"Inspection binder {binderId:D} binary payload was not found.");
        }

        httpContext.Response.Headers["X-Content-SHA256"] = download.Sha256Digest;
        return TypedResults.File(download.PdfBytes, download.ContentType, download.FileName);
    }

    private static async Task<IResult> VerifyInspectionBinderAsync(
        Guid binderId,
        [FromServices] IAssureInspectionBinderService binderService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        InspectionBinderDetail? detail = await binderService
            .GetInspectionBinderAsync(caller.TenantId, binderId, cancellationToken)
            .ConfigureAwait(false);
        if (detail is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "ASSURE.BINDER_NOT_FOUND",
                detail: $"Inspection binder {binderId:D} was not found.");
        }

        if (AssureEndpointGuards.ValidateStudyScope(scopeGuard, caller, detail.Summary.StudyKey) is { } scopeError)
        {
            return scopeError;
        }

        InspectionBinderVerificationResult? result = await binderService
            .VerifyInspectionBinderAsync(caller.TenantId, binderId, cancellationToken)
            .ConfigureAwait(false);
        return result is null
            ? TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "ASSURE.BINDER_NOT_FOUND")
            : TypedResults.Ok(result);
    }

    private static async Task<IResult> GetInspectionBinderProofsAsync(
        Guid binderId,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromServices] IAssureInspectionBinderService binderService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        InspectionBinderDetail? detail = await binderService
            .GetInspectionBinderAsync(caller.TenantId, binderId, cancellationToken)
            .ConfigureAwait(false);
        if (detail is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "ASSURE.BINDER_NOT_FOUND",
                detail: $"Inspection binder {binderId:D} was not found.");
        }

        if (AssureEndpointGuards.ValidateStudyScope(scopeGuard, caller, detail.Summary.StudyKey) is { } scopeError)
        {
            return scopeError;
        }

        InspectionBinderMerkleProofPage? proofsPage = await binderService
            .GetInspectionBinderProofsAsync(caller.TenantId, binderId, page ?? 1, pageSize ?? 50, cancellationToken)
            .ConfigureAwait(false);
        return proofsPage is null
            ? TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "ASSURE.BINDER_NOT_FOUND")
            : TypedResults.Ok(proofsPage);
    }
}
