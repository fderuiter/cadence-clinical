using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Cadence.Apps.Gateway;

/// <summary>
/// Tracks privileged session activity timestamps against <see cref="IClock"/> to enforce the 15-minute
/// inactivity cut-off across both direct API requests and refresh attempts (PLAT-FEAT-701).
/// </summary>
public interface ISessionActivityTracker
{
    bool TryGetLastActivity(string sessionKey, out DateTimeOffset lastActivityAt);
    void RecordActivity(string sessionKey, DateTimeOffset at);
    void Clear(string sessionKey);

    ValueTask<SessionActivityLookupResult> GetLastActivityAsync(
        string tenantId,
        string sessionKey,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new SessionActivityLookupResult(
            true,
            TryGetLastActivity(sessionKey, out DateTimeOffset last) ? last : null));

    ValueTask<bool> RecordActivityAsync(
        string tenantId,
        string sessionKey,
        string actorId,
        DateTimeOffset at,
        CancellationToken cancellationToken = default)
    {
        RecordActivity(sessionKey, at);
        return ValueTask.FromResult(true);
    }

    ValueTask<bool> ClearAsync(
        string tenantId,
        string sessionKey,
        DateTimeOffset clearedAt,
        CancellationToken cancellationToken = default)
    {
        Clear(sessionKey);
        return ValueTask.FromResult(true);
    }
}

public sealed class InMemorySessionActivityTracker : ISessionActivityTracker
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastActivity = new(StringComparer.Ordinal);

    public bool TryGetLastActivity(string sessionKey, out DateTimeOffset lastActivityAt) =>
        _lastActivity.TryGetValue(sessionKey, out lastActivityAt);

    public void RecordActivity(string sessionKey, DateTimeOffset at)
    {
        if (!string.IsNullOrWhiteSpace(sessionKey))
        {
            _lastActivity[sessionKey] = at.ToUniversalTime();
        }
    }

    public void Clear(string sessionKey)
    {
        if (!string.IsNullOrWhiteSpace(sessionKey))
        {
            _lastActivity.TryRemove(sessionKey, out _);
        }
    }
}

/// <summary>
/// Gateway middleware enforcing PLAT-FEAT-701 session ceilings (5-minute access token lifetime, privileged MFA,
/// 15-minute inactivity cut-off, 8-hour absolute privileged session ceiling) and 1-second Kernel authority freshness
/// via <see cref="IClock"/>.
/// @req:PRD-SYS-053
/// </summary>
public static class GatewaySessionPolicyMiddleware
{
    /// <summary>Maximum allowed lifetime of an access token (<c>exp - iat</c>).</summary>
    public static readonly TimeSpan MaxAccessTokenLifetime = TimeSpan.FromMinutes(5);

    /// <summary>Maximum allowed inactivity window for a privileged session before reauthentication is required.</summary>
    public static readonly TimeSpan MaxPrivilegedInactivity = TimeSpan.FromMinutes(15);

    /// <summary>Maximum absolute duration of a privileged session measured from <c>auth_time</c>.</summary>
    public static readonly TimeSpan MaxPrivilegedSessionDuration = TimeSpan.FromHours(8);

    internal const string ResolvedAuthorityCheckedAtItemKey = "Cadence.Gateway.ResolvedAuthorityCheckedAt";

    private static readonly HashSet<string> PrivilegedRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        RoleNormalization.ROLE_SYSADMIN,
        RoleNormalization.ROLE_SPONSOR_ADMIN,
        RoleNormalization.ROLE_SPONSOR_DESIGNER,
        RoleNormalization.ROLE_SPONSOR_DM,
        RoleNormalization.ROLE_INVESTIGATOR,
        RoleNormalization.ROLE_UNBLINDED_STATISTICIAN,
        RoleNormalization.ROLE_EMERGENCY_UNBLINDER,
        RoleNormalization.ROLE_IDMC,
        "admin",
        "platform_admin",
        "sysadmin",
        "sponsor_admin",
        "pi",
        "principal_investigator",
    };

    /// <summary>Returns true when any of <paramref name="roles"/> is a privileged clinical or administrative role.</summary>
    public static bool IsPrivilegedRoleSet(IEnumerable<string>? roles)
    {
        if (roles is null)
        {
            return false;
        }

        var normalized = RoleNormalization.GetNormalizedRoles(roles);
        return roles.Any(static r => PrivilegedRoles.Contains(r.Trim()))
            || normalized.Any(static r => PrivilegedRoles.Contains(r));
    }

    /// <summary>Computes the canonical activity-tracking key for a session.</summary>
    public static string BuildSessionKey(
        string? tenantId,
        string subject,
        string? sessionId,
        DateTimeOffset? authenticatedAt = null)
    {
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            return $"sid:{sessionId.Trim()}";
        }

        if (authenticatedAt.HasValue)
        {
            return $"auth:{tenantId?.Trim() ?? string.Empty}:{subject.Trim()}:{authenticatedAt.Value.ToUniversalTime().ToUnixTimeSeconds()}";
        }

        return $"sub:{tenantId?.Trim() ?? string.Empty}:{subject.Trim()}";
    }

    public static IApplicationBuilder UseAuthorityFreshnessAndSessionPolicy(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.User.Identity is not { IsAuthenticated: true }
                || !RequiresPolicyEvaluation(context.Request))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            var clock = context.RequestServices.GetService<IClock>() ?? SystemClock.Instance;
            var now = clock.UtcNow;

            var identity = GatewayIdentityForwarding.CreateIdentity(context);
            if (identity is null)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            bool isPrivileged = IsPrivilegedRoleSet(identity.Roles);

            // 1. Enforce 5-minute access token lifetime ceiling (exp - iat <= 5m) and expiry via IClock.
            if (ValidateAccessTokenLifetime(context.User, isPrivileged, now) is { } tokenFailure)
            {
                await WriteProblemAsync(context, tokenFailure.StatusCode, tokenFailure.Code, tokenFailure.Title, tokenFailure.Detail)
                    .ConfigureAwait(false);
                return;
            }

            var freshnessService = context.RequestServices.GetService<IAuthorityFreshnessService>();
            var options = context.RequestServices.GetService<IOptions<GatewayAuthorityFreshnessOptions>>()?.Value
                ?? new GatewayAuthorityFreshnessOptions();
            var activityTracker = context.RequestServices.GetService<ISessionActivityTracker>();

            DateTimeOffset? effectiveAuthTime = identity.SmartLaunch?.AuthenticatedAt
                ?? (TryReadUnixSecondsClaim(context.User, "iat", out var tokenIat) ? tokenIat : null);

            // 2. Immediate enforcement of any already-known revocation (session or actor).
            if (freshnessService is not null
                && freshnessService.IsKnownRevoked(
                    identity.TenantId,
                    identity.UserId,
                    identity.SmartLaunch?.SessionId,
                    now,
                    effectiveAuthTime))
            {
                await WriteProblemAsync(
                    context,
                    StatusCodes.Status401Unauthorized,
                    "K.Authority.Revoked",
                    "Session or authority revoked",
                    "The caller's session or delegated authority has been revoked and requires reauthentication.")
                    .ConfigureAwait(false);
                return;
            }

            // 3. Privileged session ceilings (MFA, 8-hour absolute ceiling, 15-minute inactivity cut-off).
            if (isPrivileged
                && await EvaluatePrivilegedSessionAsync(context, identity, activityTracker, options, now).ConfigureAwait(false) is { } sessionFailure)
            {
                await WriteProblemAsync(context, sessionFailure.StatusCode, sessionFailure.Code, sessionFailure.Title, sessionFailure.Detail)
                    .ConfigureAwait(false);
                return;
            }

            // 4. Cross-host Kernel authority freshness within 1-second bound (fail closed).
            if (!string.IsNullOrWhiteSpace(identity.TenantId)
                && RequiresAuthorityFreshnessCheck(context.Request, identity, isPrivileged, options))
            {
                if (freshnessService is null)
                {
                    await WriteProblemAsync(
                        context,
                        StatusCodes.Status503ServiceUnavailable,
                        "K.Authority.FreshnessUnavailable",
                        "Authority freshness unavailable",
                        "Current grant state could not be confirmed within the 1-second freshness bound.")
                        .ConfigureAwait(false);
                    return;
                }

                string? studyId = TryExtractStudyId(context.Request);
                var decision = await freshnessService.VerifyAsync(
                    identity.TenantId,
                    identity.UserId,
                    identity.SmartLaunch?.SessionId,
                    context.RequestAborted,
                    studyId,
                    effectiveAuthTime).ConfigureAwait(false);

                if (!decision.IsCurrent || decision.IsRevoked || !decision.HasActiveGrant)
                {
                    await WriteProblemAsync(
                        context,
                        decision.StatusCode,
                        decision.FailureCode ?? "K.Authority.Denied",
                        decision.IsRevoked ? "Authority revoked" : "Authority freshness unavailable",
                        decision.FailureDetail ?? "Current grant state could not be confirmed.")
                        .ConfigureAwait(false);
                    return;
                }

                context.Items[ResolvedAuthorityCheckedAtItemKey] = decision.EvaluatedAt;
            }

            if (isPrivileged && activityTracker is not null && !string.IsNullOrWhiteSpace(identity.TenantId))
            {
                string sessionKey = BuildSessionKey(
                    identity.TenantId,
                    identity.UserId,
                    identity.SmartLaunch?.SessionId,
                    identity.SmartLaunch?.AuthenticatedAt);
                bool recorded = await activityTracker
                    .RecordActivityAsync(identity.TenantId, sessionKey, identity.UserId, now, context.RequestAborted)
                    .ConfigureAwait(false);
                if (!recorded)
                {
                    await WriteProblemAsync(
                        context,
                        StatusCodes.Status503ServiceUnavailable,
                        "K.Authority.SessionControlUnavailable",
                        "Session control plane unavailable",
                        "Durable privileged session activity could not be confirmed within the 1-second bound.")
                        .ConfigureAwait(false);
                    return;
                }
            }

            await next(context).ConfigureAwait(false);
        });

    private static PolicyFailure? ValidateAccessTokenLifetime(ClaimsPrincipal user, bool isPrivileged, DateTimeOffset now)
    {
        bool hasIat = TryReadUnixSecondsClaim(user, "iat", out var issuedAt);
        bool hasExp = TryReadUnixSecondsClaim(user, "exp", out var expiresAt);

        if (isPrivileged && (!hasIat || !hasExp))
        {
            return new PolicyFailure(
                StatusCodes.Status401Unauthorized,
                "ACCESS_TOKEN_CLAIMS_REQUIRED",
                "Access credential timestamps required",
                "Privileged access credentials must include valid 'iat' and 'exp' claims.");
        }

        if (hasExp && now >= expiresAt)
        {
            return new PolicyFailure(
                StatusCodes.Status401Unauthorized,
                "ACCESS_TOKEN_EXPIRED",
                "Access credential expired",
                "Access credential has expired; a new authentication or valid refresh is required.");
        }

        if (hasExp && ((hasIat && (expiresAt - issuedAt) > MaxAccessTokenLifetime)
            || (!hasIat && (expiresAt - now) > MaxAccessTokenLifetime)))
        {
            return new PolicyFailure(
                StatusCodes.Status401Unauthorized,
                "ACCESS_TOKEN_LIFETIME_EXCEEDED",
                "Access credential lifetime exceeded",
                "Access credentials must expire no later than 5 minutes after issuance.");
        }

        return null;
    }

    private static async ValueTask<PolicyFailure?> EvaluatePrivilegedSessionAsync(
        HttpContext context,
        GatewayIdentity identity,
        ISessionActivityTracker? tracker,
        GatewayAuthorityFreshnessOptions options,
        DateTimeOffset now)
    {
        var smart = identity.SmartLaunch;

        // Privileged roles always fail closed when MFA is missing or unverified, regardless of strict flag.
        if (smart is null || !smart.HasMfa())
        {
            return new PolicyFailure(
                StatusCodes.Status403Forbidden,
                "PRIVILEGED_MFA_REQUIRED",
                "Multi-factor authentication required",
                "Privileged operations require a verified multi-factor authentication posture.");
        }

        // Privileged roles always require auth_time to enforce the 8-hour absolute session ceiling.
        if (smart.AuthenticatedAt is not { } authTime)
        {
            return new PolicyFailure(
                StatusCodes.Status401Unauthorized,
                "PRIVILEGED_AUTH_TIME_REQUIRED",
                "Privileged authentication timestamp required",
                "Privileged sessions must carry an 'auth_time' claim to enforce the 8-hour session ceiling.");
        }

        if (options.EnforceStrictPrivilegedSessions && string.IsNullOrWhiteSpace(smart.SessionId))
        {
            return new PolicyFailure(
                StatusCodes.Status401Unauthorized,
                "PRIVILEGED_SESSION_ID_REQUIRED",
                "Privileged session identifier required",
                "Privileged sessions must carry an IdP 'sid' claim when strict session enforcement is enabled.");
        }

        // 8-hour absolute privileged session ceiling from auth_time.
        if ((now - authTime) >= MaxPrivilegedSessionDuration)
        {
            return new PolicyFailure(
                StatusCodes.Status401Unauthorized,
                "SESSION_ABSOLUTE_CEILING_EXCEEDED",
                "Privileged session ceiling exceeded",
                "Privileged sessions cannot extend past 8 hours from authentication; new authentication is required.");
        }

        // 15-minute inactivity cut-off for privileged sessions (keyed by sid, or tenant+subject+auth_time).
        string sessionKey = BuildSessionKey(identity.TenantId, identity.UserId, smart.SessionId, authTime);
        if (tracker is not null && !string.IsNullOrWhiteSpace(identity.TenantId))
        {
            SessionActivityLookupResult lookup = await tracker
                .GetLastActivityAsync(identity.TenantId, sessionKey, context.RequestAborted)
                .ConfigureAwait(false);
            if (!lookup.IsAvailable)
            {
                return new PolicyFailure(
                    StatusCodes.Status503ServiceUnavailable,
                    "K.Authority.SessionControlUnavailable",
                    "Session control plane unavailable",
                    "Durable privileged session activity could not be confirmed within the 1-second bound.");
            }

            if (lookup.LastActivityAt is { } lastActivity)
            {
                if ((now - lastActivity) >= MaxPrivilegedInactivity)
                {
                    await tracker.ClearAsync(identity.TenantId, sessionKey, now, context.RequestAborted).ConfigureAwait(false);
                    return new PolicyFailure(
                        StatusCodes.Status401Unauthorized,
                        "SESSION_INACTIVITY_TIMEOUT",
                        "Privileged session inactive",
                        "Privileged session exceeded the 15-minute inactivity cut-off; new authentication is required.");
                }

                return null;
            }
        }

        if ((now - authTime) >= MaxPrivilegedInactivity
            && IsMutatingMethod(context.Request.Method))
        {
            // If no prior activity was recorded and auth_time itself is >= 15 minutes old on a privileged change,
            // require fresh authentication.
            return new PolicyFailure(
                StatusCodes.Status401Unauthorized,
                "PRIVILEGED_REAUTH_REQUIRED",
                "Privileged reauthentication required",
                "Privileged changes require fresh authentication within the 15-minute activity window.");
        }

        return null;
    }

    private static string? TryExtractStudyId(HttpRequest request)
    {
        if (request.Query.TryGetValue("study_id", out var queryStudy) && !string.IsNullOrWhiteSpace(queryStudy.ToString()))
        {
            return queryStudy.ToString().Trim();
        }

        if (request.Query.TryGetValue("studyId", out var camelStudy) && !string.IsNullOrWhiteSpace(camelStudy.ToString()))
        {
            return camelStudy.ToString().Trim();
        }

        string path = request.Path.Value ?? string.Empty;
        const string segment = "/studies/";
        int idx = path.IndexOf(segment, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            int start = idx + segment.Length;
            int end = path.IndexOf('/', start);
            string candidate = end >= 0 ? path[start..end] : path[start..];
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return Uri.UnescapeDataString(candidate).Trim();
            }
        }

        return null;
    }

    private static bool RequiresPolicyEvaluation(HttpRequest request) =>
        request.Path.StartsWithSegments("/api/v1", StringComparison.OrdinalIgnoreCase)
        && !request.Path.Equals("/api/v1/status", StringComparison.OrdinalIgnoreCase)
        && !request.Path.StartsWithSegments("/api/v1/auth/refresh", StringComparison.OrdinalIgnoreCase);

    private static bool RequiresAuthorityFreshnessCheck(
        HttpRequest request,
        GatewayIdentity identity,
        bool isPrivileged,
        GatewayAuthorityFreshnessOptions options)
    {
        if (request.Path.StartsWithSegments("/api/v1/signatures", StringComparison.OrdinalIgnoreCase)
            || request.Path.StartsWithSegments("/api/v1/auth/signature-verification", StringComparison.OrdinalIgnoreCase)
            || request.Path.StartsWithSegments("/api/v1/kernel/onboarding/trial", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (isPrivileged || options.EnforceAllTenantRoutes)
        {
            return true;
        }

        if (identity.SmartLaunch is { HasDelegatedSmartContext: true })
        {
            return true;
        }

        string path = request.Path.Value ?? string.Empty;
        return path.StartsWith("/api/v1/interop/esource", StringComparison.OrdinalIgnoreCase)
            || (path.StartsWith("/api/v1/kernel/studies/", StringComparison.OrdinalIgnoreCase)
                && path.EndsWith("/exports", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsMutatingMethod(string method) =>
        HttpMethods.IsPost(method)
        || HttpMethods.IsPut(method)
        || HttpMethods.IsPatch(method)
        || HttpMethods.IsDelete(method);

    private static bool TryReadUnixSecondsClaim(ClaimsPrincipal user, string claimType, out DateTimeOffset value)
    {
        value = default;
        string? raw = user.FindFirst(claimType)?.Value;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long seconds))
        {
            value = DateTimeOffset.FromUnixTimeSeconds(seconds);
            return true;
        }

        return false;
    }

    private static async Task WriteProblemAsync(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";
        await JsonSerializer.SerializeAsync(
            context.Response.Body,
            new
            {
                type = $"https://cadence.clinical/errors/{code}",
                title,
                status = statusCode,
                detail,
                code,
            },
            cancellationToken: context.RequestAborted).ConfigureAwait(false);
    }

    private readonly record struct PolicyFailure(int StatusCode, string Code, string Title, string Detail);
}
