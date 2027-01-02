using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Execution;

/// <summary>
/// Authorizes an enrollment transition route against the target enrollment's canonical <c>(StudyId, SiteId)</c>
/// scope via <see cref="IGxPAuthorityEvaluator.IsAuthorizedForAllAsync"/> (K-SCOPE-1, FOLI-FEAT-704).
/// An enrollment the caller may not reach is answered with <c>404 Not Found</c>, identical to a nonexistent
/// enrollment, preventing existence oracle leaks.
/// </summary>
/// <param name="capability">The GxP capability required on the enrollment's study and site scope.</param>
/// <param name="readIdFromRoute">
/// <see langword="true"/> to read <c>enrollmentId</c> from the route values (Core route);
/// <see langword="false"/> to read <c>EnrollmentId</c> from the bound request body (Folio route).
/// </param>
public sealed class GxPEnrollmentRecordScopeFilter(string capability, bool readIdFromRoute) : IEndpointFilter
{
    private readonly string _capability = string.IsNullOrWhiteSpace(capability)
        ? throw new ArgumentException("Capability must be non-empty.", nameof(capability))
        : capability.Trim();

    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        HttpContext http = context.HttpContext;
        GxPCallerContext caller = http.RequestServices.GetRequiredService<IGxPScopeGuard>().ResolveCaller(http);
        if (!TryResolveEnrollmentId(context, http, out Guid enrollmentId) || enrollmentId == Guid.Empty)
        {
            return NotFound(enrollmentId);
        }

        IGxPEnrollmentService enrollmentService = http.RequestServices.GetRequiredService<IGxPEnrollmentService>();
        GxPEnrollmentRecord? record = await enrollmentService
            .GetAsync(caller.TenantId, enrollmentId, http.RequestAborted)
            .ConfigureAwait(false);
        if (record is null)
        {
            return NotFound(enrollmentId);
        }

        IReadOnlyList<GxPScopeReference> scopes =
        [
            new GxPScopeReference(GxPScopeKind.Study, record.StudyId.Value.ToString("D")),
            new GxPScopeReference(GxPScopeKind.Site, record.SiteId.Value.ToString("D")),
        ];

        IGxPAuthorityEvaluator evaluator = http.RequestServices.GetRequiredService<IGxPAuthorityEvaluator>();
        bool authorized = await evaluator
            .IsAuthorizedForAllAsync(caller, _capability, scopes, http.RequestAborted)
            .ConfigureAwait(false);

        return authorized ? await next(context).ConfigureAwait(false) : NotFound(enrollmentId);
    }

    private bool TryResolveEnrollmentId(EndpointFilterInvocationContext context, HttpContext http, out Guid enrollmentId)
    {
        if (readIdFromRoute)
        {
            return Guid.TryParse(http.GetRouteValue("enrollmentId")?.ToString(), out enrollmentId);
        }

        for (int i = 0; i < context.Arguments.Count; i++)
        {
            object? arg = context.Arguments[i];
            if (arg is null)
            {
                continue;
            }

            PropertyInfo? prop = arg.GetType().GetProperty("EnrollmentId", BindingFlags.Public | BindingFlags.Instance);
            if (prop is not null && prop.PropertyType == typeof(Guid) && prop.GetValue(arg) is Guid id)
            {
                enrollmentId = id;
                return true;
            }
        }

        enrollmentId = Guid.Empty;
        return false;
    }

    private static IResult NotFound(Guid enrollmentId) => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "CORE.ENROLLMENT_NOT_FOUND",
        detail: $"Enrollment '{enrollmentId:D}' was not found.");
}
