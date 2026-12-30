using System;
using System.Collections.Generic;
using System.Linq;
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

/// <summary>
/// Minimal API route registrations for Cadence Assure quality governance, lock readiness,
/// study lock enforcement, inspection evidence, KRI monitoring, and release disposition.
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
        string ReasonForChange,
        string? StudyCode = null,
        DateTimeOffset? PinnedCutAtUtc = null);

    public sealed record CloseCapaRequest(
        ClinicalTenantId TenantKey,
        ClinicalStudyId StudyKey,
        string? ResolutionReason);

    /// <summary>
    /// Maps Assure endpoints under <c>/api/v1/assure</c> guarded by <c>RequireAuthorization</c>,
    /// <c>RequireGxPCapability</c>, <c>CanAccessStudy</c>, <c>X-Change-Reason</c>, and <c>Idempotency-Key</c>.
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

        group.MapPost("/capas/{capaId:guid}/close", CloseCapaAsync)
            .WithName("AssureCloseCapa")
            .RequireGxPCapability("assure.capa.write")
            .Produces<AssureCapaSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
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
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/inspection-binder", AssembleInspectionBinderAsync)
            .WithName("AssureAssembleInspectionBinder")
            .RequireGxPCapability("assure.inspection.export")
            .RequireGxPProductSignature("ATTEST_INSPECTION_BINDER", static http => http.Request.Path.Value ?? "/api/v1/assure/inspection-binder")
            .Produces<InspectionBinderSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapAssureBinderEndpoints();
        group.MapAssureKriEndpoints();
        group.MapAssureDispositionEndpoints();

        return endpoints;
    }

    private static async Task<IResult> RegisterCtqFactorAsync(
        [FromBody] CtqFactorRegistration request,
        [FromServices] IAssureQualityService qualityService,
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
            CtqFactorRegistration effective = request with { ReasonForChange = changeReason };
            return await AssureEndpointGuards.ExecuteIdempotentAsync(
                db, clock, caller, request.StudyKey, "POST:/ctq", idempotencyKey, changeReason,
                ct => qualityService.RegisterCtqFactorAsync(caller, effective, ct),
                cancellationToken).ConfigureAwait(false);
        }
        catch (StudyLockActiveException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: ex.ErrorCode, detail: ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "ASSURE.INVALID_REQUEST", detail: ex.Message);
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
        var studyId = new ClinicalStudyId(studyKey);
        if (AssureEndpointGuards.ValidateStudyScope(scopeGuard, caller, studyId) is { } scopeError)
        {
            return scopeError;
        }

        IReadOnlyList<CtqFactorSummary> factors = await qualityService
            .ListCtqFactorsAsync(caller.TenantId, studyId, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(factors);
    }

    private static async Task<IResult> OpenCapaAsync(
        [FromBody] AssureCapaRequest request,
        [FromServices] IAssureQualityService qualityService,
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
            AssureCapaRequest effective = request with { ReasonForChange = changeReason };
            return await AssureEndpointGuards.ExecuteIdempotentAsync(
                db, clock, caller, request.StudyKey, "POST:/capas", idempotencyKey, changeReason,
                ct => qualityService.OpenCapaAsync(caller, effective, ct),
                cancellationToken).ConfigureAwait(false);
        }
        catch (StudyLockActiveException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: ex.ErrorCode, detail: ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "ASSURE.INVALID_CAPA_REQUEST", detail: ex.Message);
        }
    }

    private static async Task<IResult> CloseCapaAsync(
        Guid capaId,
        [FromBody] CloseCapaRequest request,
        [FromServices] IAssureQualityService qualityService,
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
            string effectiveReason = string.IsNullOrWhiteSpace(request.ResolutionReason)
                ? changeReason
                : request.ResolutionReason.Trim();
            return await AssureEndpointGuards.ExecuteIdempotentAsync(
                db, clock, caller, request.StudyKey, $"POST:/capas/{capaId:D}/close", idempotencyKey, changeReason,
                ct => qualityService.CloseCapaAsync(caller, request.TenantKey, request.StudyKey, capaId, effectiveReason, ct),
                cancellationToken).ConfigureAwait(false);
        }
        catch (StudyLockActiveException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: ex.ErrorCode, detail: ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "ASSURE.CAPA_NOT_FOUND", detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "ASSURE.INVALID_CAPA_REQUEST", detail: ex.Message);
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
        var studyId = new ClinicalStudyId(studyKey);
        if (AssureEndpointGuards.ValidateStudyScope(scopeGuard, caller, studyId) is { } scopeError)
        {
            return scopeError;
        }

        IReadOnlyList<AssureCapaSummary> capas = await qualityService
            .ListCapasAsync(caller.TenantId, studyId, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(capas);
    }

    private static async Task<IResult> EvaluateLockReadinessAsync(
        [FromBody] LockReadinessRequest request,
        [FromServices] IAssureQualityService qualityService,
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
            LockReadinessRequest effective = request with { ReasonForChange = changeReason };
            return await AssureEndpointGuards.ExecuteIdempotentAsync(
                db, clock, caller, request.StudyKey, "POST:/lock-readiness", idempotencyKey, changeReason,
                ct => qualityService.EvaluateLockReadinessAsync(caller, effective, ct),
                cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "ASSURE.INVALID_REQUEST", detail: ex.Message);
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

        string verifiedSignerDisplayName = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? sigToken = httpContext.Request.Headers[AssureEndpointGuards.SigTokenHeaderName].FirstOrDefault();
        string? signatureTokenId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);

        StudyLockEnforcementResult result = await qualityService
            .LockStudyAsync(caller, request.TenantKey, request.StudyKey, verifiedSignerDisplayName, changeReason, sigToken, idempotencyKey, signatureTokenId, cancellationToken)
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
        [FromServices] IAssureInspectionBinderService binderService,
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

        string verifiedSignerDisplayName = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? signatureTokenId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);
        try
        {
            return await AssureEndpointGuards.ExecuteIdempotentAsync(
                db, clock, caller, request.StudyKey, "POST:/inspection-binder", idempotencyKey, changeReason,
                ct => binderService.AssemblePersistedBinderAsync(
                    caller,
                    request.TenantKey,
                    request.StudyKey,
                    request.StudyCode,
                    verifiedSignerDisplayName,
                    changeReason,
                    signatureTokenId,
                    ct,
                    request.PinnedCutAtUtc),
                cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "ASSURE.INVALID_REQUEST", detail: ex.Message);
        }
    }
}
