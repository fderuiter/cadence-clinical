using System;
using System.Linq;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Atlas.Endpoints;

/// <summary>
/// Authorizes a monitoring route naming a <c>visitId</c> against the persisted visit's owning study and site.
/// Because the route carries no study or site key, missing and unauthorized visits both return <c>404 Not Found</c>
/// to prevent cross-study/cross-site IDOR enumeration.
/// </summary>
/// <param name="capability">The GxP capability required for the visit's owning study.</param>
internal sealed class AtlasMonitoringVisitScopeFilter(string capability) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        IGxPScopeGuard scopeGuard = http.RequestServices.GetRequiredService<IGxPScopeGuard>();
        GxPCallerContext caller = scopeGuard.ResolveCaller(http);

        if (!Guid.TryParse(http.GetRouteValue("visitId")?.ToString(), out Guid visitId))
        {
            return NotFound(visitId);
        }

        var scope = await http.RequestServices.GetRequiredService<AtlasDbContext>().MonitoringVisitRecords
            .AsNoTracking()
            .Where(v => v.TenantId == caller.TenantId && v.Id == visitId)
            .Select(v => new { v.StudyKey, v.SiteKey })
            .FirstOrDefaultAsync(http.RequestAborted)
            .ConfigureAwait(false);

        if (scope is null || scope.StudyKey.IsEmpty || scope.SiteKey.IsEmpty)
        {
            return NotFound(visitId);
        }

        string studyKeyText = scope.StudyKey.Value.ToString("D");
        string siteKeyText = scope.SiteKey.Value.ToString("D");
        if (!scopeGuard.CanAccessStudy(caller, studyKeyText) || !scopeGuard.CanAccessSite(caller, siteKeyText))
        {
            return NotFound(visitId);
        }

        bool authorized = await http.RequestServices.GetRequiredService<IGxPAuthorityEvaluator>()
            .IsAuthorizedAsync(caller, capability, studyKeyText, http.RequestAborted)
            .ConfigureAwait(false);

        return authorized ? await next(context).ConfigureAwait(false) : NotFound(visitId);
    }

    private static IResult NotFound(Guid visitId) => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "ATLAS.MONITORING_VISIT_NOT_FOUND",
        detail: $"Monitoring visit '{visitId:D}' was not found.");
}
