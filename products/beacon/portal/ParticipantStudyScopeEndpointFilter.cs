using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Endpoint filter enforcing exact non-wildcard participant study membership on all
/// <c>/api/v1/participant/studies/{studyKey:guid}/*</c> BFF routes before forwarding or consuming step-up signature tokens.
/// </summary>
internal sealed class ParticipantStudyScopeEndpointFilter : IEndpointFilter
{
    internal const string ScopeDeniedCode = "BEACON.SCOPE_DENIED";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext httpContext = context.HttpContext;
        if (!httpContext.Items.TryGetValue(ParticipantPortalHttpContextKeys.CallerItemKey, out object? raw)
            || raw is not ParticipantCallerIdentity caller
            || caller.TenantId.IsEmpty
            || string.IsNullOrWhiteSpace(caller.ParticipantSubject))
        {
            return ScopeDeniedProblem("Participant portal routes require an authenticated participant-scoped identity.");
        }

        if (!TryGetRouteStudyKey(httpContext, out Guid studyKey)
            || !HasExplicitStudyAssignment(caller.AssignedStudies, studyKey))
        {
            return ScopeDeniedProblem("Participant is not assigned to the requested study.");
        }

        return await next(context).ConfigureAwait(false);
    }

    internal static bool HasExplicitStudyAssignment(IReadOnlySet<string>? assignedStudies, Guid studyKey)
    {
        if (studyKey == Guid.Empty || assignedStudies is null || assignedStudies.Count == 0)
        {
            return false;
        }

        foreach (string assigned in assignedStudies)
        {
            if (string.IsNullOrWhiteSpace(assigned))
            {
                continue;
            }

            string trimmed = assigned.Trim();
            if (string.Equals(trimmed, "*", StringComparison.Ordinal))
            {
                continue;
            }

            if (Guid.TryParse(trimmed, out Guid parsed) && parsed == studyKey)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryGetRouteStudyKey(HttpContext httpContext, out Guid studyKey)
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

    private static IResult ScopeDeniedProblem(string detail) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: ScopeDeniedCode,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["error"] = ScopeDeniedCode });
}
