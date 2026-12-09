using System;
using System.Collections.Generic;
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
/// Minimal API route registrations for Cadence Assure quality governance, lock readiness, and inspection evidence.
/// </summary>
public static class AssureEndpoints
{
    public sealed record StudyLockRequest(
        ClinicalTenantId TenantKey,
        ClinicalStudyId StudyKey,
        string? SignerDisplayName,
        string ReasonForChange);

    public sealed record InspectionBinderRequest(
        ClinicalTenantId TenantKey,
        ClinicalStudyId StudyKey,
        string? SignerDisplayName,
        string ReasonForChange);

    /// <summary>
    /// Maps Assure endpoints under <c>/api/v1/assure</c> guarded by <c>RequireAuthorization</c>
    /// and <c>RequireGxPCapability</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapAssureEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/assure")
            .WithTags("Assure");

        group.MapPost("/ctq", RegisterCtqFactorAsync)
            .WithName("AssureRegisterCtq")
            .RequireGxPCapability("assure.ctq.write")
            .Produces<CtqFactorSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/ctq", ListCtqFactorsAsync)
            .WithName("AssureListCtq")
            .RequireGxPCapability("assure.ctq.read")
            .Produces<IReadOnlyList<CtqFactorSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/capas", OpenCapaAsync)
            .WithName("AssureOpenCapa")
            .RequireGxPCapability("assure.capa.write")
            .Produces<AssureCapaSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/capas", ListCapasAsync)
            .WithName("AssureListCapas")
            .RequireGxPCapability("assure.capa.read")
            .Produces<IReadOnlyList<AssureCapaSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/lock-readiness", EvaluateLockReadinessAsync)
            .WithName("AssureEvaluateLockReadiness")
            .RequireGxPCapability("assure.lock.readiness")
            .Produces<LockReadinessSnapshot>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/lock", LockStudyAsync)
            .WithName("AssureLockStudy")
            .RequireGxPCapability("assure.lock.enforce")
            .RequireGxPProductSignature("LOCK_STUDY_DATABASE", static http => http.Request.Path.Value ?? "/api/v1/assure/lock")
            .Produces<StudyLockEnforcementResult>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/inspection-binder", AssembleInspectionBinderAsync)
            .WithName("AssureAssembleInspectionBinder")
            .RequireGxPCapability("assure.inspection.export")
            .RequireGxPProductSignature("ATTEST_INSPECTION_BINDER", static http => http.Request.Path.Value ?? "/api/v1/assure/inspection-binder")
            .Produces<InspectionEvidenceBinder>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return endpoints;
    }

    private static async Task<IResult> RegisterCtqFactorAsync(
        [FromBody] CtqFactorRegistration request,
        [FromServices] IAssureQualityService qualityService,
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
            CtqFactorSummary factor = await qualityService
                .RegisterCtqFactorAsync(caller, request, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(factor);
        }
        catch (StudyLockActiveException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: ex.ErrorCode,
                detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ASSURE.INVALID_REQUEST",
                detail: ex.Message);
        }
    }

    private static async Task<IResult> ListCtqFactorsAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IAssureQualityService qualityService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<CtqFactorSummary> factors = await qualityService
            .ListCtqFactorsAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(factors);
    }

    private static async Task<IResult> OpenCapaAsync(
        [FromBody] AssureCapaRequest request,
        [FromServices] IAssureQualityService qualityService,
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
            AssureCapaSummary capa = await qualityService
                .OpenCapaAsync(caller, request, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(capa);
        }
        catch (StudyLockActiveException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: ex.ErrorCode,
                detail: ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ASSURE.INVALID_CAPA_REQUEST",
                detail: ex.Message);
        }
    }

    private static async Task<IResult> ListCapasAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IAssureQualityService qualityService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<AssureCapaSummary> capas = await qualityService
            .ListCapasAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(capas);
    }

    private static async Task<IResult> EvaluateLockReadinessAsync(
        [FromBody] LockReadinessRequest request,
        [FromServices] IAssureQualityService qualityService,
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
            LockReadinessSnapshot snapshot = await qualityService
                .EvaluateLockReadinessAsync(caller, request, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(snapshot);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ASSURE.INVALID_REQUEST",
                detail: ex.Message);
        }
    }

    private static async Task<IResult> LockStudyAsync(
        [FromBody] StudyLockRequest request,
        [FromServices] IAssureQualityService qualityService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        string verifiedSignerDisplayName = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        StudyLockEnforcementResult result = await qualityService
            .LockStudyAsync(caller, request.TenantKey, request.StudyKey, verifiedSignerDisplayName, request.ReasonForChange, cancellationToken)
            .ConfigureAwait(false);

        if (!result.IsLocked || !string.IsNullOrEmpty(result.ErrorCode))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.ErrorCode ?? "ASSURE.LOCK_REFUSED",
                detail: result.Message);
        }

        return TypedResults.Ok(result);
    }

    private static async Task<IResult> AssembleInspectionBinderAsync(
        [FromBody] InspectionBinderRequest request,
        [FromServices] IAssureQualityService qualityService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        string verifiedSignerDisplayName = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        try
        {
            InspectionEvidenceBinder binder = await qualityService
                .AssembleInspectionBinderAsync(caller, request.TenantKey, request.StudyKey, verifiedSignerDisplayName, request.ReasonForChange, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(binder);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ASSURE.INVALID_REQUEST",
                detail: ex.Message);
        }
    }

    private static IResult TenantMismatchProblem() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Forbidden",
            detail: "Requested tenant scope does not match the authenticated caller tenant.");
}
