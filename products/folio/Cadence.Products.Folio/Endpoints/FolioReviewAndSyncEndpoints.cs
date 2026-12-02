using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Folio.Contracts;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Folio.Endpoints;

public static partial class FolioEndpoints
{
    private static void MapReviewAndSyncEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/sdv", RecordSdvAsync)
            .WithName("FolioRecordSdv")
            .RequireGxPCapability("folio.sdv.write")
            .Produces<FolioSdvSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/sdv", ListSdvAsync)
            .WithName("FolioListSdv")
            .RequireGxPCapability("folio.sdv.read")
            .Produces<IReadOnlyList<FolioSdvSummary>>(StatusCodes.Status200OK);

        group.MapPost("/esource", AttestESourceAsync)
            .WithName("FolioAttestESource")
            .RequireGxPCapability("folio.esource.attest")
            .Produces<FolioESourceSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/esource", ListESourceAsync)
            .WithName("FolioListESource")
            .RequireGxPCapability("folio.esource.read")
            .Produces<IReadOnlyList<FolioESourceSummary>>(StatusCodes.Status200OK);

        group.MapPost("/subjects/screen", ScreenSubjectAsync)
            .WithName("FolioScreenSubject")
            .RequireGxPCapability("folio.subjects.write")
            .Produces<GxPEnrollmentRecord>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/subjects/status", TransitionSubjectStatusAsync)
            .WithName("FolioTransitionSubjectStatus")
            .RequireGxPCapability("folio.subjects.write")
            .Produces<GxPEnrollmentRecord>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/subjects", ListEnrollmentsAsync)
            .WithName("FolioListEnrollments")
            .RequireGxPCapability("folio.subjects.read")
            .Produces<IReadOnlyList<GxPEnrollmentRecord>>(StatusCodes.Status200OK);
    }

    private static async Task<IResult> RecordSdvAsync(
        [FromBody] FolioRecordSdvRequest request,
        [FromServices] IFolioSdvService sdvService,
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
            return TypedResults.Ok(await sdvService.RecordVerificationAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFoundProblem("FOLIO.FORM_NOT_FOUND", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_SDV_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ListSdvAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IFolioSdvService sdvService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        return TypedResults.Ok(await sdvService.ListVerificationsAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken).ConfigureAwait(false));
    }

    private static async Task<IResult> AttestESourceAsync(
        [FromBody] FolioESourceAttestationRequest request,
        [FromServices] IFolioESourceService eSourceService,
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
            return TypedResults.Ok(await eSourceService.AttestSourceAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFoundProblem("FOLIO.FORM_NOT_FOUND", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_ESOURCE_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ListESourceAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IFolioESourceService eSourceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        return TypedResults.Ok(await eSourceService.ListAttestationsAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken).ConfigureAwait(false));
    }

    private static async Task<IResult> ScreenSubjectAsync(
        [FromBody] FolioScreenSubjectRequest request,
        [FromServices] IFolioEnrollmentSyncService syncService,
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
            return TypedResults.Ok(await syncService.ScreenSubjectAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (InvalidOperationException ex)
        {
            return ConflictProblem("FOLIO.ENROLLMENT_CONFLICT", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_ENROLLMENT_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> TransitionSubjectStatusAsync(
        [FromBody] FolioTransitionSubjectStatusRequest request,
        [FromServices] IFolioEnrollmentSyncService syncService,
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
            return TypedResults.Ok(await syncService.TransitionSubjectStatusAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFoundProblem("FOLIO.ENROLLMENT_NOT_FOUND", ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return ConflictProblem("FOLIO.ENROLLMENT_TRANSITION_INVALID", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_ENROLLMENT_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ListEnrollmentsAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IFolioEnrollmentSyncService syncService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        return TypedResults.Ok(await syncService.ListEnrollmentsAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken).ConfigureAwait(false));
    }
}
