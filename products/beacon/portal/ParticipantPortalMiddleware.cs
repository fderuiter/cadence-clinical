using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

namespace Cadence.Beacon.Portal;

internal static class ParticipantPortalHttpContextKeys
{
    internal const string CallerItemKey = "BeaconPortal.ValidatedParticipantCaller";
    internal const string AuthFailureStatusKey = "BeaconPortal.AuthFailureStatus";
}

internal sealed class ParticipantPortalPerimeterMiddleware(
    RequestDelegate next,
    IParticipantTokenValidator tokenValidator)
{
    internal static readonly string[] ForbiddenStaffPrefixes =
    [
        "/api/v1/beacon",
        "/api/v1/ai",
        "/api/v1/core",
        "/api/v1/allocate",
        "/api/v1/atlas",
        "/api/v1/folio",
        "/api/v1/blueprint",
        "/api/v1/assure",
        "/api/v1/vigil",
        "/api/v1/lens",
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        string path = context.Request.Path.Value ?? string.Empty;

        if (IsPublicHealthPath(path))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        foreach (string staffPrefix in ForbiddenStaffPrefixes)
        {
            if (path.StartsWith(staffPrefix, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    title = "Forbidden",
                    status = StatusCodes.Status403Forbidden,
                    detail = "Staff and blinding routes are physically isolated from Cadence.Beacon.Portal.",
                }).ConfigureAwait(false);
                return;
            }
        }

        if (!path.StartsWith("/api/v1/participant", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        string? token = ExtractBearerToken(context.Request);
        if (string.IsNullOrWhiteSpace(token))
        {
            context.Items[ParticipantPortalHttpContextKeys.AuthFailureStatusKey] = StatusCodes.Status401Unauthorized;
            await next(context).ConfigureAwait(false);
            return;
        }

        ParticipantCallerIdentity? validated = await tokenValidator
            .ValidateAsync(token, context.RequestAborted)
            .ConfigureAwait(false);
        if (validated is null)
        {
            context.Items[ParticipantPortalHttpContextKeys.AuthFailureStatusKey] = StatusCodes.Status403Forbidden;
            await next(context).ConfigureAwait(false);
            return;
        }

        context.Items[ParticipantPortalHttpContextKeys.CallerItemKey] = validated;
        context.User = BuildParticipantPrincipal(validated);
        await next(context).ConfigureAwait(false);
    }

    internal static bool IsPublicHealthPath(string path) =>
        path.Equals("/healthz/live", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/healthz/ready", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/status", StringComparison.OrdinalIgnoreCase);

    private static ClaimsPrincipal BuildParticipantPrincipal(ParticipantCallerIdentity caller)
    {
        string displayName = string.IsNullOrWhiteSpace(caller.DisplayName) ? caller.ActorId : caller.DisplayName.Trim();
        var claims = new List<Claim>
        {
            new("sub", caller.ActorId),
            new(ClaimTypes.NameIdentifier, caller.ActorId),
            new("tenant_id", caller.TenantId.Value.ToString("D")),
            new(ClaimTypes.Name, displayName),
            new("username", displayName),
        };
        foreach (string role in caller.Roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var identity = new ClaimsIdentity(claims, "BeaconParticipantBearer", "sub", ClaimTypes.Role);
        return new ClaimsPrincipal(identity);
    }

    private static string? ExtractBearerToken(HttpRequest request)
    {
        string authHeader = request.Headers.Authorization.ToString();
        if (authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return authHeader["Bearer ".Length..].Trim();
        }

        string headerToken = request.Headers["X-Participant-Token"].ToString();
        return string.IsNullOrWhiteSpace(headerToken) ? null : headerToken.Trim();
    }
}

internal sealed class ParticipantAuthEnforcementMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Items.TryGetValue(ParticipantPortalHttpContextKeys.AuthFailureStatusKey, out object? rawStatus)
            && rawStatus is int statusCode)
        {
            context.Response.StatusCode = statusCode;
            if (statusCode == StatusCodes.Status403Forbidden)
            {
                await context.Response.WriteAsJsonAsync(new
                {
                    title = "Forbidden",
                    status = StatusCodes.Status403Forbidden,
                    detail = "A valid participant-scoped credential is required on Cadence.Beacon.Portal.",
                }).ConfigureAwait(false);
            }

            return;
        }

        await next(context).ConfigureAwait(false);
    }
}
