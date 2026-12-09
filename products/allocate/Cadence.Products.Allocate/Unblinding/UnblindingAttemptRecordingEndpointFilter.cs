using System;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Allocate.Unblinding;

/// <summary>
/// Outer endpoint filter on <c>POST /api/v1/allocate/unblinding/emergency</c> that records failed,
/// denied, or replayed single-use attestation attempts into append-only restricted evidence
/// (<see cref="AllocateUnblindingAttempt"/>) with zero treatment disclosure.
/// </summary>
internal sealed class UnblindingAttemptRecordingEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        object? result = await next(context).ConfigureAwait(false);

        if (result is IStatusCodeHttpResult { StatusCode: StatusCodes.Status401Unauthorized } statusResult)
        {
            HttpContext httpContext = context.HttpContext;
            var scopeGuard = httpContext.RequestServices.GetService<IGxPScopeGuard>();
            var vault = httpContext.RequestServices.GetService<IAllocateUnblindingVault>() as AllocateUnblindingVault;
            if (scopeGuard is not null && vault is not null)
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                if (!caller.TenantId.IsEmpty && !string.IsNullOrWhiteSpace(caller.ActorId))
                {
                    EmergencyUnblindingRequest? request = FindRequestArgument(context);
                    string rawSigToken = httpContext.Request.Headers[GatewayHeaders.SigToken].ToString();
                    string? tokenHash = string.IsNullOrWhiteSpace(rawSigToken)
                        ? null
                        : AllocateUnblindingVault.ComputeSha256(rawSigToken.Trim());

                    string failureReason = string.IsNullOrWhiteSpace(rawSigToken)
                        ? "Missing X-Sig-Token for emergency unblinding."
                        : "Single-use X-Sig-Token failed verification or was replayed.";

                    await vault.RecordFailedAttemptAsync(
                        caller.TenantId,
                        request?.StudyCode ?? "UNKNOWN",
                        request?.AllocationId is { } id && id != Guid.Empty ? id : null,
                        caller.ActorId,
                        AllocateUnblindingAttempt.OutcomeReplayedOrInvalidAttestation,
                        failureReason,
                        tokenHash,
                        httpContext.RequestAborted).ConfigureAwait(false);
                }
            }

            return statusResult;
        }

        return result;
    }

    private static EmergencyUnblindingRequest? FindRequestArgument(EndpointFilterInvocationContext context)
    {
        foreach (object? arg in context.Arguments)
        {
            if (arg is EmergencyUnblindingRequest request)
            {
                return request;
            }
        }

        return null;
    }
}
