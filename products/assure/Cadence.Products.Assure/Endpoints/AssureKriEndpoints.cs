using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Assure.Endpoints;

internal static class AssureKriEndpoints
{
    internal static RouteGroupBuilder MapAssureKriEndpoints(this RouteGroupBuilder group)
    {
        RouteGroupBuilder kri = group.MapGroup("/kri");

        kri.MapPost("/policies", CreatePolicyAsync)
            .WithName("AssureCreateKriPolicy")
            .RequireGxPCapability("assure.kri.write")
            .Produces<KriPolicySummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status423Locked);

        kri.MapGet("/policies", ListPoliciesAsync)
            .WithName("AssureListKriPolicies")
            .RequireGxPCapability("assure.kri.read")
            .Produces<IReadOnlyList<KriPolicySummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        kri.MapPost("/mappings", CreateMeasureMappingAsync)
            .WithName("AssureCreateKriMeasureMapping")
            .RequireGxPCapability("assure.kri.write")
            .Produces<KriMeasureMappingSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status423Locked);

        kri.MapGet("/mappings", ListMeasureMappingsAsync)
            .WithName("AssureListKriMeasureMappings")
            .RequireGxPCapability("assure.kri.read")
            .Produces<IReadOnlyList<KriMeasureMappingSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        kri.MapPost("/evaluations", EvaluateSignalsAsync)
            .WithName("AssureEvaluateKriSignals")
            .RequireGxPCapability("assure.kri.evaluate")
            .Produces<KriSignalEvaluationSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status423Locked);

        kri.MapGet("/evaluations", ListSignalEvaluationsAsync)
            .WithName("AssureListKriSignalEvaluations")
            .RequireGxPCapability("assure.kri.read")
            .Produces<IReadOnlyList<KriSignalEvaluationSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        kri.MapPost("/evaluations/{evaluationId:guid}/reviews", RecordSignalReviewAsync)
            .WithName("AssureRecordKriSignalReview")
            .RequireGxPCapability("assure.kri.review")
            .Produces<KriSignalReviewSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status423Locked);

        kri.MapGet("/evaluations/{evaluationId:guid}/reviews", ListSignalReviewsAsync)
            .WithName("AssureListKriSignalReviews")
            .RequireGxPCapability("assure.kri.read")
            .Produces<IReadOnlyList<KriSignalReviewSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return group;
    }

    private static async Task<IResult> CreatePolicyAsync(
        [FromBody] KriPolicyRequest request,
        [FromServices] IAssureKriMonitoringService kriService,
        [FromServices] AssureDbContext db,
        [FromServices] IGxPClock clock,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (AssureEndpointGuards.ValidateTenantAndStudyScope(scopeGuard, caller, request.TenantKey, request.StudyKey) is { } scopeError)
        {
            return scopeError;
        }

        if (!AssureEndpointGuards.TryRequireChangeReason(httpContext, out string changeReason, out IResult? reasonError))
        {
            return reasonError!;
        }

        if (!AssureEndpointGuards.TryRequireIdempotencyKey(httpContext, out string idempotencyKey, out IResult? idemError))
        {
            return idemError!;
        }

        try
        {
            KriPolicyRequest effective = request with { ReasonForChange = changeReason };
            return await AssureEndpointGuards.ExecuteIdempotentAsync(
                db, clock, caller, request.StudyKey, "POST:/kri/policies", idempotencyKey, changeReason,
                ct => kriService.CreatePolicyAsync(caller, effective, ct),
                cancellationToken).ConfigureAwait(false);
        }
        catch (StudyLockActiveException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status423Locked, title: ex.ErrorCode, detail: ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "ASSURE.INVALID_KRI_POLICY", detail: ex.Message);
        }
    }

    private static async Task<IResult> ListPoliciesAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IAssureKriMonitoringService kriService,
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

        IReadOnlyList<KriPolicySummary> policies = await kriService
            .ListPoliciesAsync(caller.TenantId, studyId, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(policies);
    }

    private static async Task<IResult> CreateMeasureMappingAsync(
        [FromBody] KriMeasureMappingRequest request,
        [FromServices] IAssureKriMonitoringService kriService,
        [FromServices] AssureDbContext db,
        [FromServices] IGxPClock clock,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (AssureEndpointGuards.ValidateTenantAndStudyScope(scopeGuard, caller, request.TenantKey, request.StudyKey) is { } scopeError)
        {
            return scopeError;
        }

        if (!AssureEndpointGuards.TryRequireChangeReason(httpContext, out string changeReason, out IResult? reasonError))
        {
            return reasonError!;
        }

        if (!AssureEndpointGuards.TryRequireIdempotencyKey(httpContext, out string idempotencyKey, out IResult? idemError))
        {
            return idemError!;
        }

        try
        {
            KriMeasureMappingRequest effective = request with { ReasonForChange = changeReason };
            return await AssureEndpointGuards.ExecuteIdempotentAsync(
                db, clock, caller, request.StudyKey, "POST:/kri/mappings", idempotencyKey, changeReason,
                ct => kriService.CreateMeasureMappingAsync(caller, effective, ct),
                cancellationToken).ConfigureAwait(false);
        }
        catch (StudyLockActiveException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status423Locked, title: ex.ErrorCode, detail: ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "ASSURE.INVALID_KRI_MAPPING", detail: ex.Message);
        }
    }

    private static async Task<IResult> ListMeasureMappingsAsync(
        [FromQuery] Guid studyKey,
        [FromQuery] Guid? policyId,
        [FromServices] IAssureKriMonitoringService kriService,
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

        IReadOnlyList<KriMeasureMappingSummary> mappings = await kriService
            .ListMeasureMappingsAsync(caller.TenantId, studyId, policyId, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(mappings);
    }

    private static async Task<IResult> EvaluateSignalsAsync(
        [FromBody] KriSignalEvaluationRequest request,
        [FromServices] IAssureKriMonitoringService kriService,
        [FromServices] AssureDbContext db,
        [FromServices] IGxPClock clock,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (AssureEndpointGuards.ValidateTenantAndStudyScope(scopeGuard, caller, request.TenantKey, request.StudyKey) is { } scopeError)
        {
            return scopeError;
        }

        if (!AssureEndpointGuards.TryRequireChangeReason(httpContext, out string changeReason, out IResult? reasonError))
        {
            return reasonError!;
        }

        if (!AssureEndpointGuards.TryRequireIdempotencyKey(httpContext, out string idempotencyKey, out IResult? idemError))
        {
            return idemError!;
        }

        try
        {
            KriSignalEvaluationRequest effective = request with { ReasonForChange = changeReason };
            return await AssureEndpointGuards.ExecuteIdempotentAsync(
                db, clock, caller, request.StudyKey, "POST:/kri/evaluations", idempotencyKey, changeReason,
                ct => kriService.EvaluateSignalsAsync(caller, effective, ct),
                cancellationToken).ConfigureAwait(false);
        }
        catch (StudyLockActiveException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status423Locked, title: ex.ErrorCode, detail: ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "ASSURE.INVALID_KRI_EVALUATION", detail: ex.Message);
        }
    }

    private static async Task<IResult> ListSignalEvaluationsAsync(
        [FromQuery] Guid studyKey,
        [FromQuery] Guid? policyId,
        [FromServices] IAssureKriMonitoringService kriService,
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

        IReadOnlyList<KriSignalEvaluationSummary> evaluations = await kriService
            .ListSignalEvaluationsAsync(caller.TenantId, studyId, policyId, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(evaluations);
    }

    private static async Task<IResult> RecordSignalReviewAsync(
        Guid evaluationId,
        [FromBody] KriSignalReviewRequest request,
        [FromServices] IAssureKriMonitoringService kriService,
        [FromServices] AssureDbContext db,
        [FromServices] IGxPClock clock,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (AssureEndpointGuards.ValidateTenantAndStudyScope(scopeGuard, caller, request.TenantKey, request.StudyKey) is { } scopeError)
        {
            return scopeError;
        }

        if (!AssureEndpointGuards.TryRequireChangeReason(httpContext, out string changeReason, out IResult? reasonError))
        {
            return reasonError!;
        }

        if (!AssureEndpointGuards.TryRequireIdempotencyKey(httpContext, out string idempotencyKey, out IResult? idemError))
        {
            return idemError!;
        }

        try
        {
            KriSignalReviewRequest effective = request with { EvaluationId = evaluationId, ReasonForChange = changeReason };
            return await AssureEndpointGuards.ExecuteIdempotentAsync(
                db, clock, caller, request.StudyKey, $"POST:/kri/evaluations/{evaluationId:D}/reviews", idempotencyKey, changeReason,
                ct => kriService.RecordSignalReviewAsync(caller, effective, ct),
                cancellationToken).ConfigureAwait(false);
        }
        catch (StudyLockActiveException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status423Locked, title: ex.ErrorCode, detail: ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "ASSURE.KRI_EVALUATION_NOT_FOUND", detail: ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "ASSURE.INVALID_KRI_REVIEW", detail: ex.Message);
        }
    }

    private static async Task<IResult> ListSignalReviewsAsync(
        Guid evaluationId,
        [FromQuery] Guid studyKey,
        [FromServices] IAssureKriMonitoringService kriService,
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

        IReadOnlyList<KriSignalReviewSummary> reviews = await kriService
            .ListSignalReviewsAsync(caller.TenantId, studyId, evaluationId, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(reviews);
    }
}
