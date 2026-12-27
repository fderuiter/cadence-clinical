using System;
using System.Linq;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Blueprint.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Blueprint.Endpoints;

/// <summary>
/// Authorizes a route that names a build against the study the build belongs to. The route carries no study, so without
/// this a caller could name a study of their own in the query and reach a build of any other. A build the caller may not
/// reach is answered exactly like one that does not exist.
/// </summary>
/// <param name="capability">The capability the caller needs in the build's study.</param>
internal sealed class BlueprintBuildScopeFilter(string capability) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        GxPCallerContext caller = http.RequestServices.GetRequiredService<IGxPScopeGuard>().ResolveCaller(http);
        if (!Guid.TryParse(http.GetRouteValue("buildId")?.ToString(), out Guid buildId))
        {
            return NotFound(buildId);
        }

        ClinicalStudyId studyKey = await http.RequestServices.GetRequiredService<BlueprintDbContext>().ProtocolBuilds
            .AsNoTracking()
            .Where(b => b.TenantId == caller.TenantId && b.Id == buildId)
            .Select(b => b.StudyKey)
            .FirstOrDefaultAsync(http.RequestAborted)
            .ConfigureAwait(false);
        bool authorized = !studyKey.IsEmpty && await http.RequestServices.GetRequiredService<IGxPAuthorityEvaluator>()
            .IsAuthorizedAsync(caller, capability, studyKey.ToString(), http.RequestAborted)
            .ConfigureAwait(false);
        return authorized ? await next(context).ConfigureAwait(false) : NotFound(buildId);
    }

    private static IResult NotFound(Guid buildId) => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "BLUEPRINT.BUILD_NOT_FOUND",
        detail: $"Blueprint compilation build '{buildId:D}' was not found.");
}
