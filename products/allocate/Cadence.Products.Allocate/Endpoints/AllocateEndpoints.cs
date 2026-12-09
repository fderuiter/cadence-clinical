using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Unblinding;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Allocate.Endpoints;

/// <summary>
/// Minimal API route registrations for Cadence Allocate under <c>/api/v1/allocate</c>
/// guarded by <c>RequireAuthorization</c>, <c>RequireGxPCapability</c>, and <c>RequireGxPProductSignature</c>.
/// </summary>
public static partial class AllocateEndpoints
{
    /// <summary>
    /// Maps governed randomization, IP kit supply custody, CGT, medical device, and dedicated emergency
    /// unblinding vault routes under <c>/api/v1/allocate</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapAllocateEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/allocate")
            .WithTags("Allocate");

        group.MapPost("/unblinding/emergency", ExecuteEmergencyUnblindingAsync)
            .WithName("AllocateEmergencyUnblinding")
            .RequireGxPCapability(AllocateUnblindingVault.EmergencyUnblindCapability)
            .AddEndpointFilter(RecordUnblindingAttestationFailureFilterAsync)
            .RequireGxPProductSignature(
                AllocateUnblindingVault.EmergencyUnblindCapability,
                static http => http.Request.Path.Value ?? "/api/v1/allocate/unblinding/emergency")
            .Produces<EmergencyUnblindingReceipt>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/unblinding/evidence/{unblindingEventId:guid}", GetRestrictedUnblindingEvidenceAsync)
            .WithName("AllocateGetRestrictedUnblindingEvidence")
            .RequireGxPCapability(AllocateUnblindingVault.OversightEvidenceCapability)
            .Produces<RestrictedUnblindingEvidence>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        MapRandomizationEndpoints(group);
        MapIpKitEndpoints(group);
        MapCgtEndpoints(group);
        MapDeviceEndpoints(group);

        return endpoints;
    }

    private static async ValueTask<object?> RecordUnblindingAttestationFailureFilterAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        object? result = await next(context).ConfigureAwait(false);
        if (result is IStatusCodeHttpResult { StatusCode: StatusCodes.Status401Unauthorized })
        {
            try
            {
                IGxPScopeGuard scopeGuard = context.HttpContext.RequestServices.GetRequiredService<IGxPScopeGuard>();
                IAllocateUnblindingVault vault = context.HttpContext.RequestServices.GetRequiredService<IAllocateUnblindingVault>();
                GxPCallerContext caller = scopeGuard.ResolveCaller(context.HttpContext);
                EmergencyUnblindingRequest? request = context.Arguments.OfType<EmergencyUnblindingRequest>().FirstOrDefault();
                string? rawSigToken = context.HttpContext.Request.Headers["X-Sig-Token"].FirstOrDefault();
                string decision = string.IsNullOrWhiteSpace(rawSigToken)
                    ? AllocateUnblindingAttempt.DecisionDeniedInvalidRequest
                    : AllocateUnblindingAttempt.DecisionDeniedReplay;

                await vault.RecordFailedAttemptAsync(
                    caller,
                    request?.StudyCode,
                    request?.AllocationId == Guid.Empty ? null : request?.AllocationId,
                    decision,
                    "Emergency unblinding X-Sig-Token attestation rejected or replayed.",
                    rawSigToken,
                    context.HttpContext.RequestAborted).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Fail closed: preserve 401 response and zero disclosure even if evidence store is unavailable.
            }
        }

        return result;
    }

    private static async Task<IResult> ExecuteEmergencyUnblindingAsync(
        [FromBody] EmergencyUnblindingRequest request,
        [FromServices] IAllocateUnblindingVault vault,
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
            return TypedResults.Ok(await vault.ExecuteEmergencyUnblindingAsync(caller, verifiedRequest, cancellationToken).ConfigureAwait(false));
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

    private static async Task<IResult> GetRestrictedUnblindingEvidenceAsync(
        [FromRoute] Guid unblindingEventId,
        [FromServices] IAllocateUnblindingVault vault,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        try
        {
            RestrictedUnblindingEvidence? evidence = await vault
                .GetRestrictedEvidenceAsync(caller, unblindingEventId, cancellationToken)
                .ConfigureAwait(false);
            return evidence is null
                ? ProblemResponse(StatusCodes.Status404NotFound, "ALLOCATE.UNBLINDING_EVIDENCE_NOT_FOUND", $"Unblinding evidence '{unblindingEventId:D}' was not found.")
                : TypedResults.Ok(evidence);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ProblemResponse(StatusCodes.Status403Forbidden, "ALLOCATE.UNBLINDING_OVERSIGHT_FORBIDDEN", ex.Message);
        }
    }

    private static IResult TenantMismatchProblem() =>
        ProblemResponse(
            StatusCodes.Status403Forbidden,
            "Forbidden",
            "Requested tenant scope does not match the authenticated caller tenant.");

    private static IResult ProblemResponse(int statusCode, string title, string detail) =>
        TypedResults.Problem(statusCode: statusCode, title: title, detail: detail);
}
