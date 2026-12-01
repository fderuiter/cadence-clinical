using System.Threading.Tasks;

using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Http;

namespace Cadence.Apps.Knowledge.Endpoints.Filters;

/// <summary>
/// Rejects mutating SOP requests whose <c>X-Change-Reason</c> header is missing, malformed,
/// or shorter than 10 characters (21 CFR Part 11 / ADR-2495).
/// </summary>
public sealed class KnowledgeChangeReasonFilter : IEndpointFilter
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
