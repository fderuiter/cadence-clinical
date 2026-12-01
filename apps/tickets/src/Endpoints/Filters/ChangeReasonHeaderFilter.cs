using System.Threading.Tasks;

using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Http;

namespace Cadence.Apps.Tickets.Endpoints.Filters;

/// <summary>
/// Rejects mutating ticket requests whose <c>X-Change-Reason</c> header is missing, blank, or malformed (ADR-2495).
/// Runs as an endpoint filter after authorization so route-authorization probes can verify RBAC policies cleanly.
/// </summary>
public sealed class ChangeReasonHeaderFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (ChangeReasonHeader.ValidateRequired(context.HttpContext.Request, minLength: 10) is { } problem)
        {
            return problem;
        }

        return await next(context).ConfigureAwait(false);
    }
}
