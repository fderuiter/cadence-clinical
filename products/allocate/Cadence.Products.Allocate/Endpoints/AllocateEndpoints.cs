using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Unblinding;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Allocate.Endpoints;

/// <summary>
/// Minimal API route registrations for Cadence Allocate under <c>/api/v1/allocate</c>
/// guarded by <c>RequireAuthorization</c> and <c>RequireGxPCapability</c>.
/// </summary>
public static partial class AllocateEndpoints
{
    public sealed record ReconcileKitRequest(
        ClinicalTenantId TenantKey,
        ClinicalStudyId StudyKey,
        string ReasonForChange);

    /// <summary>
    /// Maps blinded randomization, supply custody, and emergency unblinding routes under <c>/api/v1/allocate</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapAllocateEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/allocate")
            .WithTags("Allocate");

        group.MapPost("/schemes", RegisterSchemeAsync)
            .WithName("AllocateRegisterScheme")
            .RequireGxPCapability("allocate.randomization.write")
            .Produces<RandomizationSchemeSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/randomizations", AssignParticipantAsync)
            .WithName("AllocateAssignParticipant")
            .RequireGxPCapability("allocate.randomization.write")
            .Produces<RandomizationReceipt>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/allocations", ListBlindedAllocationsAsync)
            .WithName("AllocateListBlindedAllocations")
            .RequireGxPCapability("allocate.randomization.read")
            .Produces<IReadOnlyList<BlindedAllocationSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/unblinding/emergency", ExecuteEmergencyUnblindingAsync)
            .WithName("AllocateEmergencyUnblinding")
            .AddEndpointFilter(RecordFailedEmergencyUnblindingFilterAsync)
            .RequireGxPCapability(AllocateUnblindingService.EmergencyUnblindCapability)
            .RequireGxPProductSignature("EMERGENCY_UNBLIND", static http => http.Request.Path.Value ?? "/api/v1/allocate/unblinding/emergency")
            .Produces<EmergencyUnblindingReceipt>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/unblinding/evidence/{unblindingEventId:guid}", GetRestrictedUnblindingEvidenceAsync)
            .WithName("AllocateGetRestrictedUnblindingEvidence")
            .RequireGxPCapability(AllocateUnblindingService.EvidenceReadCapability)
            .Produces<RestrictedUnblindingEvidenceSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/supply/receive", ReceiveKitAsync)
            .WithName("AllocateReceiveSupplyKit")
            .RequireGxPCapability("allocate.supply.write")
            .Produces<SupplyKitCustodySummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/supply/dispense", DispenseKitAsync)
            .WithName("AllocateDispenseSupplyKit")
            .RequireGxPCapability("allocate.supply.write")
            .Produces<SupplyKitCustodySummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/supply/{kitId:guid}/reconcile", ReconcileKitAsync)
            .WithName("AllocateReconcileSupplyKit")
            .RequireGxPCapability("allocate.supply.write")
            .Produces<SupplyKitCustodySummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/supply", ListKitsAsync)
            .WithName("AllocateListSupplyKits")
            .RequireGxPCapability("allocate.supply.read")
            .Produces<IReadOnlyList<SupplyKitCustodySummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        MapRandomizationEndpoints(group);
        MapIpKitEndpoints(group);
        MapCgtEndpoints(group);
        MapDeviceEndpoints(group);

        return endpoints;
    }

    private static async Task<IResult> RegisterSchemeAsync(
        [FromBody] RandomizationSchemeRegistration request,
        [FromServices] IAllocateRandomizationService service,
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
            return TypedResults.Ok(await service.RegisterSchemeAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (InvalidOperationException ex)
        {
            return ProblemResponse(StatusCodes.Status409Conflict, "ALLOCATE.SCHEME_CONFLICT", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return ProblemResponse(StatusCodes.Status400BadRequest, "ALLOCATE.INVALID_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> AssignParticipantAsync(
        [FromBody] RandomizationAssignmentRequest request,
        [FromServices] IAllocateRandomizationService service,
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
            return TypedResults.Ok(await service.AssignParticipantAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return ProblemResponse(StatusCodes.Status404NotFound, "ALLOCATE.SCHEME_NOT_FOUND", ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return ProblemResponse(StatusCodes.Status409Conflict, "ALLOCATE.DUPLICATE_PARTICIPANT", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return ProblemResponse(StatusCodes.Status400BadRequest, "ALLOCATE.INVALID_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ListBlindedAllocationsAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IAllocateRandomizationService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<BlindedAllocationSummary> allocations = await service
            .ListBlindedAllocationsAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(allocations);
    }

    private static async Task<IResult> ExecuteEmergencyUnblindingAsync(
        [FromBody] EmergencyUnblindingRequest request,
        [FromServices] IAllocateUnblindingService service,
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
        string? verifiedTokenId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);
        if (string.IsNullOrWhiteSpace(verifiedTokenId))
        {
            return ProblemResponse(
                StatusCodes.Status401Unauthorized,
                "REAUTHENTICATION_REQUIRED",
                "A verified single-use X-Sig-Token is required for emergency unblinding.");
        }

        EmergencyUnblindingRequest verifiedRequest = request with
        {
            SignerDisplayName = verifiedSignerDisplayName,
            StepUpVerificationToken = verifiedTokenId,
        };

        try
        {
            return TypedResults.Ok(await service.ExecuteEmergencyUnblindingAsync(caller, verifiedRequest, cancellationToken).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return ProblemResponse(StatusCodes.Status403Forbidden, "ALLOCATE.UNBLINDING_FORBIDDEN", ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return ProblemResponse(StatusCodes.Status404NotFound, "ALLOCATE.ALLOCATION_NOT_FOUND", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return ProblemResponse(StatusCodes.Status400BadRequest, "ALLOCATE.INVALID_UNBLINDING_REQUEST", ex.Message);
        }
    }

    private static async ValueTask<object?> RecordFailedEmergencyUnblindingFilterAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        object? result = await next(context).ConfigureAwait(false);
        if (result is IStatusCodeHttpResult { StatusCode: StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden } statusResult)
        {
            HttpContext httpContext = context.HttpContext;
            IGxPScopeGuard? scopeGuard = httpContext.RequestServices.GetService<IGxPScopeGuard>();
            IAllocateUnblindingService? service = httpContext.RequestServices.GetService<IAllocateUnblindingService>();
            if (scopeGuard is not null && service is not null && httpContext.User.Identity?.IsAuthenticated is true)
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                EmergencyUnblindingRequest? body = context.Arguments.OfType<EmergencyUnblindingRequest>().FirstOrDefault();
                ClinicalStudyId studyKey = body?.StudyKey ?? default;
                Guid? allocationId = body is not null && body.AllocationId != Guid.Empty ? body.AllocationId : null;
                string outcome = statusResult.StatusCode == StatusCodes.Status401Unauthorized
                    ? "REAUTHENTICATION_REQUIRED"
                    : "FORBIDDEN";
                string detail = statusResult.StatusCode == StatusCodes.Status401Unauthorized
                    ? "Missing, invalid, or replayed X-Sig-Token on emergency unblinding request."
                    : "Caller lacked effective study authority for emergency unblinding.";
                string? rawSigHeader = httpContext.Request.Headers["X-Sig-Token"].FirstOrDefault();
                await service.RecordFailedUnblindingAttemptAsync(
                    caller,
                    studyKey,
                    allocationId,
                    outcome,
                    detail,
                    rawSigHeader,
                    httpContext.RequestAborted).ConfigureAwait(false);
            }
        }

        return result;
    }

    private static async Task<IResult> GetRestrictedUnblindingEvidenceAsync(
        Guid unblindingEventId,
        [FromQuery] Guid studyKey,
        [FromServices] IAllocateUnblindingService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        try
        {
            RestrictedUnblindingEvidenceSummary summary = await service
                .GetRestrictedUnblindingEvidenceAsync(caller, new ClinicalStudyId(studyKey), unblindingEventId, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(summary);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ProblemResponse(StatusCodes.Status403Forbidden, "ALLOCATE.UNBLINDING_EVIDENCE_FORBIDDEN", ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return ProblemResponse(StatusCodes.Status404NotFound, "ALLOCATE.UNBLINDING_EVENT_NOT_FOUND", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return ProblemResponse(StatusCodes.Status400BadRequest, "ALLOCATE.INVALID_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ReceiveKitAsync(
        [FromBody] SupplyKitReceiptRequest request,
        [FromServices] IAllocateSupplyCustodyService service,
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
            return TypedResults.Ok(await service.ReceiveKitAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (InvalidOperationException ex)
        {
            return ProblemResponse(StatusCodes.Status409Conflict, "ALLOCATE.KIT_CONFLICT", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return ProblemResponse(StatusCodes.Status400BadRequest, "ALLOCATE.INVALID_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> DispenseKitAsync(
        [FromBody] SupplyKitDispenseRequest request,
        [FromServices] IAllocateSupplyCustodyService service,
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
            return TypedResults.Ok(await service.DispenseKitAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return ProblemResponse(StatusCodes.Status404NotFound, "ALLOCATE.KIT_NOT_FOUND", ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return ProblemResponse(StatusCodes.Status409Conflict, "ALLOCATE.KIT_STATE_INVALID", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return ProblemResponse(StatusCodes.Status400BadRequest, "ALLOCATE.INVALID_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ReconcileKitAsync(
        Guid kitId,
        [FromBody] ReconcileKitRequest request,
        [FromServices] IAllocateSupplyCustodyService service,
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
            return TypedResults.Ok(await service
                .ReconcileKitAsync(caller, request.TenantKey, request.StudyKey, kitId, request.ReasonForChange, cancellationToken)
                .ConfigureAwait(false));
        }
        catch (KeyNotFoundException ex)
        {
            return ProblemResponse(StatusCodes.Status404NotFound, "ALLOCATE.KIT_NOT_FOUND", ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return ProblemResponse(StatusCodes.Status409Conflict, "ALLOCATE.KIT_STATE_INVALID", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return ProblemResponse(StatusCodes.Status400BadRequest, "ALLOCATE.INVALID_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ListKitsAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IAllocateSupplyCustodyService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<SupplyKitCustodySummary> kits = await service
            .ListKitsAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(kits);
    }

    private static IResult TenantMismatchProblem() =>
        ProblemResponse(
            StatusCodes.Status403Forbidden,
            "Forbidden",
            "Requested tenant scope does not match the authenticated caller tenant.");

    private static IResult ProblemResponse(int statusCode, string title, string detail) =>
        TypedResults.Problem(statusCode: statusCode, title: title, detail: detail);
}
