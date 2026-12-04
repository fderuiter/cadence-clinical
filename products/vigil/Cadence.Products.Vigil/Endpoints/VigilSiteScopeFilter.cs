using System;
using System.Globalization;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Vigil.Endpoints;

internal sealed class VigilSiteScopeFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        var scope = http.RequestServices.GetRequiredService<IGxPScopeGuard>();
        GxPCallerContext caller = scope.ResolveCaller(http);
        if (string.IsNullOrWhiteSpace(caller.ActorId))
        {
            return ValueTask.FromResult<object?>(TypedResults.Unauthorized());
        }

        string? study = Convert.ToString(http.Request.RouteValues["studyKey"], CultureInfo.InvariantCulture);
        string? site = Convert.ToString(http.Request.RouteValues["siteKey"], CultureInfo.InvariantCulture);
        if (caller.IsParticipant || !Guid.TryParse(study, out Guid studyId) || studyId == Guid.Empty
            || !Guid.TryParse(site, out Guid siteId) || siteId == Guid.Empty
            || !scope.CanAccessStudy(caller, studyId.ToString("D")) || !scope.CanAccessSite(caller, siteId.ToString("D")))
        {
            return ValueTask.FromResult<object?>(TypedResults.StatusCode(403));
        }

        return next(context);
    }
}
