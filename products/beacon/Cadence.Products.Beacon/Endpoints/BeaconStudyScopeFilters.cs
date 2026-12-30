using System;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Security;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Cadence.Products.Beacon.Endpoints;

/// <summary>
/// Endpoint filter enforcing exact non-wildcard participant study membership on
/// <c>/internal/v1/beacon/participant/studies/{studyKey:guid}/*</c> routes.
/// </summary>
internal sealed class InternalParticipantStudyScopeEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext httpContext = context.HttpContext;
        GxPCallerContext? caller = BeaconInternalEdgeContext.ResolveCaller(httpContext);
        if (caller is null
            || !BeaconRouteStudyKeyResolver.TryGetStudyKey(httpContext, out Guid studyKey)
            || !BeaconStudyScopeGuard.CanParticipantAccessStudy(caller, studyKey))
        {
            return BeaconStudyScopeGuard.ScopeDeniedProblem("Participant is not assigned to the requested study.");
        }

        return await next(context).ConfigureAwait(false);
    }
}

/// <summary>
/// Endpoint filter enforcing <see cref="IGxPScopeGuard.CanAccessStudy"/> and participant site scope
/// (<see cref="BeaconStaffSiteScopeGuard"/>) on <c>/api/v1/beacon/studies/{studyKey:guid}/*</c> staff routes.
/// </summary>
internal sealed class StaffStudyScopeEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext httpContext = context.HttpContext;
        IGxPScopeGuard scopeGuard = httpContext.RequestServices.GetRequiredService<IGxPScopeGuard>();
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (string.IsNullOrWhiteSpace(caller.ActorId))
        {
            return TypedResults.StatusCode(StatusCodes.Status401Unauthorized);
        }

        if (caller.IsParticipant
            || !BeaconRouteStudyKeyResolver.TryGetStudyKey(httpContext, out Guid studyKey)
            || !scopeGuard.CanAccessStudy(caller, studyKey.ToString("D")))
        {
            return BeaconStudyScopeGuard.ScopeDeniedProblem("Staff caller is not authorized for the requested study scope.");
        }

        if (BeaconRouteStudyKeyResolver.TryGetParticipantKey(httpContext, out Guid participantKey, out bool participantKeyInvalid))
        {
            if (participantKeyInvalid)
            {
                return BeaconStudyScopeGuard.ScopeDeniedProblem("Staff caller is not authorized for the requested participant scope.");
            }

            BeaconStaffSiteScopeGuard siteScopeGuard = httpContext.RequestServices.GetRequiredService<BeaconStaffSiteScopeGuard>();
            bool canAccessParticipant = await siteScopeGuard
                .CanAccessParticipantAsync(
                    caller,
                    caller.TenantId,
                    new ClinicalStudyId(studyKey),
                    new ClinicalParticipantId(participantKey),
                    scopeGuard,
                    httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (!canAccessParticipant)
            {
                return BeaconStudyScopeGuard.ScopeDeniedProblem("Staff caller is not authorized for the participant's assigned site.");
            }
        }

        return await next(context).ConfigureAwait(false);
    }
}

internal static class BeaconRouteStudyKeyResolver
{
    public static bool TryGetStudyKey(HttpContext httpContext, out Guid studyKey)
    {
        if (httpContext.Request.RouteValues.TryGetValue("studyKey", out object? rawStudyKey))
        {
            if (rawStudyKey is Guid guid && guid != Guid.Empty)
            {
                studyKey = guid;
                return true;
            }

            if (rawStudyKey is string str && Guid.TryParse(str, out Guid parsed) && parsed != Guid.Empty)
            {
                studyKey = parsed;
                return true;
            }
        }

        studyKey = Guid.Empty;
        return false;
    }

    public static bool TryGetParticipantKey(HttpContext httpContext, out Guid participantKey, out bool invalid)
    {
        if (httpContext.Request.RouteValues.TryGetValue("participantKey", out object? rawRoute))
        {
            if (rawRoute is Guid guid && guid != Guid.Empty)
            {
                participantKey = guid;
                invalid = false;
                return true;
            }

            if (rawRoute is string str && Guid.TryParse(str, out Guid parsed) && parsed != Guid.Empty)
            {
                participantKey = parsed;
                invalid = false;
                return true;
            }

            participantKey = Guid.Empty;
            invalid = true;
            return true;
        }

        if (httpContext.Request.Query.TryGetValue("participantKey", out StringValues queryValues)
            && !StringValues.IsNullOrEmpty(queryValues))
        {
            string? rawQuery = queryValues.ToString();
            if (!string.IsNullOrWhiteSpace(rawQuery))
            {
                if (Guid.TryParse(rawQuery.Trim(), out Guid parsed) && parsed != Guid.Empty)
                {
                    participantKey = parsed;
                    invalid = false;
                    return true;
                }

                participantKey = Guid.Empty;
                invalid = true;
                return true;
            }
        }

        participantKey = Guid.Empty;
        invalid = false;
        return false;
    }
}
