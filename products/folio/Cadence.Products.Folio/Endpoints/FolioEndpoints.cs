using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Folio.Contracts;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Folio.Endpoints;

/// <summary>
/// Minimal API route registrations for Cadence Folio eCRF forms, edit checks, queries, SDV, eSource,
/// and subject enrollment synchronization under <c>/api/v1/folio</c>.
/// </summary>
public static partial class FolioEndpoints
{
    /// <summary>
    /// Maps all Cadence Folio endpoints guarded by <c>RequireAuthorization</c> and <c>RequireGxPCapability</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapFolioEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/folio")
            .WithTags("Folio");

        group.MapPost("/forms", OpenFormAsync)
            .WithName("FolioOpenForm")
            .RequireGxPCapability("folio.forms.write")
            .Produces<FolioFormSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/forms", ListFormsAsync)
            .WithName("FolioListForms")
            .RequireGxPCapability("folio.forms.read")
            .Produces<IReadOnlyList<FolioFormSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/forms/observations", RecordObservationAsync)
            .WithName("FolioRecordObservation")
            .RequireGxPCapability("folio.forms.write")
            .Produces<FolioFormSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/forms/sign", SignFormAsync)
            .WithName("FolioSignForm")
            .RequireGxPCapability("folio.forms.sign")
            .Produces<FolioFormSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/edit-checks", EvaluateEditCheckAsync)
            .WithName("FolioEvaluateEditCheck")
            .RequireGxPCapability("folio.edit_checks.execute")
            .Produces<FolioEditCheckSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/edit-checks", ListEditChecksAsync)
            .WithName("FolioListEditChecks")
            .RequireGxPCapability("folio.edit_checks.read")
            .Produces<IReadOnlyList<FolioEditCheckSummary>>(StatusCodes.Status200OK);

        group.MapPost("/queries", RaiseQueryAsync)
            .WithName("FolioRaiseQuery")
            .RequireGxPCapability("folio.queries.write")
            .Produces<FolioQuerySummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/queries/answer", AnswerQueryAsync)
            .WithName("FolioAnswerQuery")
            .RequireGxPCapability("folio.queries.write")
            .Produces<FolioQuerySummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/queries/close", CloseQueryAsync)
            .WithName("FolioCloseQuery")
            .RequireGxPCapability("folio.queries.close")
            .Produces<FolioQuerySummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/queries", ListQueriesAsync)
            .WithName("FolioListQueries")
            .RequireGxPCapability("folio.queries.read")
            .Produces<IReadOnlyList<FolioQuerySummary>>(StatusCodes.Status200OK);

        MapReviewAndSyncEndpoints(group);
        group.MapFolioSynonymRoutes();
        return endpoints;
    }

    private static async Task<IResult> OpenFormAsync(
        [FromBody] FolioOpenFormRequest request,
        [FromServices] IFolioFormService formService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        try
        {
            return TypedResults.Ok(await formService.OpenFormAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_FORM_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ListFormsAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IFolioFormService formService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        return TypedResults.Ok(await formService.ListFormsAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken).ConfigureAwait(false));
    }

    private static async Task<IResult> RecordObservationAsync(
        [FromBody] FolioRecordObservationRequest request,
        [FromServices] IFolioFormService formService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        try
        {
            return TypedResults.Ok(await formService.RecordObservationAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFoundProblem("FOLIO.FORM_NOT_FOUND", ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return ConflictProblem("FOLIO.CONCURRENCY_CONFLICT", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_OBSERVATION_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> SignFormAsync(
        [FromBody] FolioSignFormRequest request,
        [FromServices] IFolioFormService formService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        try
        {
            return TypedResults.Ok(await formService.SignFormAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFoundProblem("FOLIO.FORM_NOT_FOUND", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_SIGN_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> EvaluateEditCheckAsync(
        [FromBody] FolioEvaluateEditCheckRequest request,
        [FromServices] IFolioEditCheckService editCheckService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        try
        {
            return TypedResults.Ok(await editCheckService.EvaluateAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFoundProblem("FOLIO.FORM_NOT_FOUND", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_EDIT_CHECK_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ListEditChecksAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IFolioEditCheckService editCheckService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        return TypedResults.Ok(await editCheckService.ListResultsAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken).ConfigureAwait(false));
    }

    private static async Task<IResult> RaiseQueryAsync(
        [FromBody] FolioRaiseQueryRequest request,
        [FromServices] IFolioQueryService queryService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        try
        {
            return TypedResults.Ok(await queryService.RaiseQueryAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFoundProblem("FOLIO.FORM_NOT_FOUND", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_QUERY_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> AnswerQueryAsync(
        [FromBody] FolioAnswerQueryRequest request,
        [FromServices] IFolioQueryService queryService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        try
        {
            return TypedResults.Ok(await queryService.AnswerQueryAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFoundProblem("FOLIO.QUERY_NOT_FOUND", ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return ConflictProblem("FOLIO.QUERY_STATE_INVALID", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_QUERY_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> CloseQueryAsync(
        [FromBody] FolioCloseQueryRequest request,
        [FromServices] IFolioQueryService queryService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        try
        {
            return TypedResults.Ok(await queryService.CloseQueryAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFoundProblem("FOLIO.QUERY_NOT_FOUND", ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return ConflictProblem("FOLIO.QUERY_STATE_INVALID", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_QUERY_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ListQueriesAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IFolioQueryService queryService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        return TypedResults.Ok(await queryService.ListQueriesAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken).ConfigureAwait(false));
    }

    private static IResult TenantMismatchProblem() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Forbidden",
            detail: "Requested tenant scope does not match the authenticated caller tenant.");

    private static IResult BadRequestProblem(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: title, detail: detail);

    private static IResult NotFoundProblem(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: title, detail: detail);

    private static IResult ConflictProblem(string title, string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: title, detail: detail);
}
