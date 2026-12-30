using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;

namespace Cadence.Beacon.Portal;

internal static class ParticipantPortalHttpContextKeys
{
    internal const string CallerItemKey = "BeaconPortal.ValidatedParticipantCaller";
    internal const string AuthFailureStatusKey = "BeaconPortal.AuthFailureStatus";
}

internal sealed class ParticipantPortalPerimeterMiddleware(
    RequestDelegate next,
    IParticipantTokenValidator tokenValidator,
    IConfiguration configuration)
{
    private readonly long _maxRequestBodySizeBytes = ResolveMaxRequestBodySize(configuration);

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
        IHttpMaxRequestBodySizeFeature? bodySizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (bodySizeFeature is { IsReadOnly: false })
        {
            bodySizeFeature.MaxRequestBodySize = _maxRequestBodySizeBytes;
        }

        if (context.Request.ContentLength.HasValue && context.Request.ContentLength.Value > _maxRequestBodySizeBytes)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            context.Response.ContentType = "application/problem+json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new
            {
                title = "Payload Too Large",
                status = StatusCodes.Status413PayloadTooLarge,
                detail = "Request body exceeds the maximum permitted size for Cadence.Beacon.Portal.",
            }).ConfigureAwait(false);
            return;
        }

        string path = context.Request.Path.Value ?? string.Empty;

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

        BeaconEdgeAllowlistDecision allowlistDecision = BeaconPublicEdgeAllowlist.Evaluate(path, context.Request.Method);
        switch (allowlistDecision.Outcome)
        {
            case BeaconEdgeAllowlistOutcome.AllowedPublicHealth:
                await next(context).ConfigureAwait(false);
                return;
            case BeaconEdgeAllowlistOutcome.MethodNotAllowed:
                if (!string.IsNullOrEmpty(allowlistDecision.AllowHeaderValue))
                {
                    context.Response.Headers.Allow = allowlistDecision.AllowHeaderValue;
                }

                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                return;
            case BeaconEdgeAllowlistOutcome.NotFound:
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            case BeaconEdgeAllowlistOutcome.AllowedParticipant:
                break;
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
        BeaconPublicEdgeAllowlist.IsPublicHealthPath(path);

    private static long ResolveMaxRequestBodySize(IConfiguration configuration)
    {
        long? configured = configuration.GetValue<long?>("BeaconPortal:MaxRequestBodySizeBytes");
        return configured is > 0 ? configured.Value : BeaconInternalEdgeProtocol.DefaultMaxBodyBytes;
    }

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
