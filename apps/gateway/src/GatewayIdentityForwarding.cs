using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Yarp.ReverseProxy.Transforms;
using Yarp.ReverseProxy.Transforms.Builder;

namespace Cadence.Apps.Gateway;

/// <summary>
/// The secret the gateway signs forwarded identity with. Bound from <c>GATEWAY_SECRET</c>; no default.
/// </summary>
public sealed class GatewaySigningOptions
{
    private string? _secret;
    private byte[] _secretBytes = [];

    public string? Secret
    {
        get => _secret;
        set
        {
            _secret = value;
            _secretBytes = string.IsNullOrEmpty(value) ? [] : GatewayIdentity.EncodeSecret(value);
        }
    }

    /// <summary>Cached UTF-8 bytes of <see cref="Secret"/>, or empty when unset.</summary>
    public ReadOnlyMemory<byte> SecretBytes => _secretBytes;

    internal byte[] GetSecretBytes() => _secretBytes;
}

/// <summary>
/// Turns the caller's validated OIDC token into the signed identity headers downstream services trust, and
/// makes sure nothing the browser sent can masquerade as that identity.
/// @req:PRD-SYS-053
/// </summary>
public static class GatewayIdentityForwarding
{
    public const string RoleClaimType = "role";

    private static readonly string[] ChangeReasonHeaders = [GatewayHeaders.ChangeReason, "X-Reason-For-Change"];

    private static readonly string[] StrippedRequestHeaders =
    [
        .. GatewayHeaders.GatewayAsserted,
        GatewayHeaders.ChangeReason,
        GatewayHeaders.SigToken,
        "Authorization",
    ];

    /// <summary>
    /// Keycloak puts realm roles in a nested <c>realm_access.roles</c> JSON claim; flatten them into plain
    /// <see cref="RoleClaimType"/> claims so authorization and forwarding see them.
    /// </summary>
    public static Task AddKeycloakRealmRoles(TokenValidatedContext context)
    {
        if (context.Principal?.Identity is not ClaimsIdentity identity)
        {
            return Task.CompletedTask;
        }

        foreach (var realmAccess in identity.FindAll("realm_access").ToList())
        {
            try
            {
                using var document = JsonDocument.Parse(realmAccess.Value);
                if (document.RootElement.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array)
                {
                    foreach (var role in roles.EnumerateArray())
                    {
                        if (role.GetString() is { Length: > 0 } name && !identity.HasClaim(RoleClaimType, name))
                        {
                            identity.AddClaim(new Claim(RoleClaimType, name));
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // A malformed realm_access claim grants no roles.
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Builds the identity to forward from the authenticated user and the request's own change-reason and
    /// e-signature step-up headers. Returns <c>null</c> when the token carries no subject.
    /// </summary>
    public static GatewayIdentity? CreateIdentity(HttpContext httpContext)
    {
        var user = httpContext.User;
        string? subject = user.FindFirst(CadenceClaimTypes.Subject)?.Value;
        if (string.IsNullOrWhiteSpace(subject))
        {
            return null;
        }

        var roles = user.FindAll(RoleClaimType).Select(c => c.Value)
            .Where(r => !string.IsNullOrWhiteSpace(r) && !r.Contains(','))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var sites = user.FindAll(CadenceClaimTypes.SiteId).Select(c => c.Value)
            .Where(s => !string.IsNullOrWhiteSpace(s) && !s.Contains(','))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        // The studies the caller is assigned to (or "*"), as the sign-in token lists them; none means study-scoped routes
        // are denied (ADR-2516).
        var studies = user.FindAll(CadenceClaimTypes.StudyIds).Select(c => c.Value)
            .Where(s => !string.IsNullOrWhiteSpace(s) && !s.Contains(','))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        // The tenant comes from the sign-in token alone; a token without one forwards no tenant (#5038).
        string? tenant = user.FindFirst(CadenceClaimTypes.TenantId)?.Value is { } t && !string.IsNullOrWhiteSpace(t) ? t : null;
        bool unblinded = string.Equals(user.FindFirst(CadenceClaimTypes.UnblindedAccess)?.Value, "true", StringComparison.OrdinalIgnoreCase);

        string? changeReason = null;
        foreach (string header in ChangeReasonHeaders)
        {
            if (ChangeReasonHeader.TryDecode(httpContext.Request.Headers[header].ToString(), out string? reason)
                && !string.IsNullOrWhiteSpace(reason))
            {
                changeReason = reason;
                break;
            }
        }

        SmartLaunchContext? smartLaunch = ExtractSmartLaunchContext(user, httpContext);

        return new GatewayIdentity(
            UserId: subject,
            Roles: roles,
            SiteIds: sites,
            SponsorId: user.FindFirst(CadenceClaimTypes.SponsorId)?.Value,
            UnblindedAccess: unblinded,
            TenantId: tenant,
            ChangeReason: changeReason,
            SigToken: httpContext.Request.Headers[GatewayHeaders.SigToken].ToString(),
            StudyIds: studies,
            SmartLaunch: smartLaunch);
    }

    private static SmartLaunchContext? ExtractSmartLaunchContext(ClaimsPrincipal user, HttpContext httpContext)
    {
        string? clientId = FirstNonBlank(user, "client_id", "azp");
        var scopes = ExtractScopes(user);
        string? patientId = FirstNonBlank(user, "patient", "launch_patient", "fhir_patient");
        DateTimeOffset? authTime = TryReadAuthTime(user);
        var amr = ExtractAmr(user);
        string? sessionId = FirstNonBlank(user, "sid", "jti");
        DateTimeOffset? authorityCheckedAt =
            httpContext.Items[GatewaySessionPolicyMiddleware.ResolvedAuthorityCheckedAtItemKey] is DateTimeOffset checkedAt
                ? checkedAt
                : null;

        bool hasDelegatedOrSessionPosture =
            clientId is not null
            || scopes.Count > 0
            || patientId is not null
            || authTime.HasValue
            || amr.Count > 0
            || sessionId is not null
            || authorityCheckedAt.HasValue;

        if (!hasDelegatedOrSessionPosture)
        {
            return null;
        }

        string? issuer = FirstNonBlank(user, "iss");
        return new SmartLaunchContext(
            Issuer: issuer,
            ClientId: clientId,
            Scopes: scopes,
            PatientId: patientId,
            AuthenticatedAt: authTime,
            Amr: amr,
            SessionId: sessionId,
            AuthorityCheckedAt: authorityCheckedAt);
    }

    private static string? FirstNonBlank(ClaimsPrincipal user, params string[] claimTypes)
    {
        foreach (string type in claimTypes)
        {
            string? value = user.FindFirst(type)?.Value;
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static IReadOnlyList<string> ExtractScopes(ClaimsPrincipal user)
    {
        var scopes = new List<string>();
        foreach (var claim in user.Claims)
        {
            if (!string.Equals(claim.Type, "scope", StringComparison.Ordinal)
                && !string.Equals(claim.Type, "scp", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(claim.Value))
            {
                continue;
            }

            scopes.AddRange(SmartLaunchContext.ParseScopes(claim.Value));
        }

        return scopes.Distinct(StringComparer.Ordinal).OrderBy(static s => s, StringComparer.Ordinal).ToArray();
    }

    private static IReadOnlyList<string> ExtractAmr(ClaimsPrincipal user)
    {
        var methods = new List<string>();
        foreach (var claim in user.FindAll("amr"))
        {
            string raw = claim.Value?.Trim() ?? string.Empty;
            if (raw.Length == 0)
            {
                continue;
            }

            if (raw.StartsWith('['))
            {
                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in doc.RootElement.EnumerateArray())
                        {
                            if (el.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(el.GetString()))
                            {
                                methods.Add(el.GetString()!.Trim().ToLowerInvariant());
                            }
                        }

                        continue;
                    }
                }
                catch (JsonException)
                {
                    // Fall through to plain token parsing.
                }
            }

            methods.AddRange(SmartLaunchContext.ParseAmr(raw).Select(static m => m.ToLowerInvariant()));
        }

        return methods.Distinct(StringComparer.Ordinal).OrderBy(static m => m, StringComparer.Ordinal).ToArray();
    }

    private static DateTimeOffset? TryReadAuthTime(ClaimsPrincipal user)
    {
        string? raw = user.FindFirst("auth_time")?.Value;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long unixSeconds))
        {
            return DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        }

        return SmartLaunchContext.TryParseTimestamp(raw.Trim(), out var parsed) ? parsed : null;
    }

    /// <summary>
    /// Answers <c>400</c> when a request's reason for change is in the RFC 8187 form but malformed, so a bad
    /// encoding is reported as such instead of being forwarded without its reason (ADR-2495).
    /// </summary>
    public static IApplicationBuilder UseChangeReasonValidation(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            foreach (string header in ChangeReasonHeaders)
            {
                if (!ChangeReasonHeader.TryDecode(context.Request.Headers[header].ToString(), out _))
                {
                    await TypedResults.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Malformed reason for change",
                        detail: $"{header} must be printable ASCII or RFC 8187 \"UTF-8''\" followed by percent-encoded UTF-8.")
                        .ExecuteAsync(context).ConfigureAwait(false);
                    return;
                }
            }

            await next(context).ConfigureAwait(false);
        });

    private const string ResolvedPostureItemKey = "Cadence.Gateway.ResolvedTenantPosture";

    /// <summary>
    /// Resolves and caches the caller workspace's commercial posture before proxying any tenant-scoped <c>/api/v1/*</c>
    /// request, failing closed with <c>503 Service Unavailable</c> whenever the kernel posture probe fails so the
    /// gateway never defaults an unknown workspace to writable or entitled.
    /// </summary>
    public static IApplicationBuilder UseTenantEntitlementPosture(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (RequiresDownstreamPostureLookup(context.Request))
            {
                var identity = CreateIdentity(context);
                if (identity is not null && !string.IsNullOrWhiteSpace(identity.TenantId))
                {
                    var entitlementCache = context.RequestServices.GetService<ITenantEntitlementCache>();
                    if (entitlementCache is null)
                    {
                        await WritePostureUnavailableAsync(context).ConfigureAwait(false);
                        return;
                    }

                    try
                    {
                        var posture = await entitlementCache
                            .GetPostureAsync(identity.TenantId, context.RequestAborted)
                            .ConfigureAwait(false);
                        context.Items[ResolvedPostureItemKey] = posture;
                    }
                    catch (GatewayEntitlementUnavailableException)
                    {
                        await WritePostureUnavailableAsync(context).ConfigureAwait(false);
                        return;
                    }
                }
            }

            await next(context).ConfigureAwait(false);
        });

    /// <summary>
    /// Registers the proxy transform: strip every client-supplied identity header and the bearer token, then
    /// attach freshly signed identity headers (including fail-closed <c>X-Tenant-Read-Only</c>,
    /// <c>X-Tenant-Product-Families</c>, and optional <c>X-Tenant-Scoping</c>) for the authenticated caller, and evict
    /// cached tenant state immediately after commercial tier or activation changes.
    /// </summary>
    public static void AddSignedIdentityTransform(TransformBuilderContext builderContext)
    {
        builderContext.AddRequestTransform(async transformContext =>
        {
            var proxyHeaders = transformContext.ProxyRequest.Headers;
            foreach (string header in StrippedRequestHeaders)
            {
                proxyHeaders.Remove(header);
            }

            var identity = CreateIdentity(transformContext.HttpContext);
            if (identity is null)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(identity.TenantId))
            {
                TenantPosture? posture = transformContext.HttpContext.Items[ResolvedPostureItemKey] as TenantPosture;
                if (posture is null && RequiresDownstreamPostureLookup(transformContext.HttpContext.Request))
                {
                    var entitlementCache = transformContext.HttpContext.RequestServices.GetRequiredService<ITenantEntitlementCache>();
                    posture = await entitlementCache.GetPostureAsync(
                        identity.TenantId,
                        transformContext.HttpContext.RequestAborted).ConfigureAwait(false);
                }

                if (posture is not null)
                {
                    identity = identity with
                    {
                        TenantReadOnly = posture.IsReadOnly,
                        ProductFamilies = posture.ProductFamilies,
                        TenantScoping = posture.Scoping,
                    };
                }
            }

            var signing = transformContext.HttpContext.RequestServices.GetRequiredService<IOptions<GatewaySigningOptions>>().Value;
            var clock = transformContext.HttpContext.RequestServices.GetService<IClock>() ?? SystemClock.Instance;
            IReadOnlyDictionary<string, string> signed = identity.ToSignedHeaders(
                clock.UtcNow, signing.GetSecretBytes());

            foreach (var (name, value) in signed)
            {
                proxyHeaders.TryAddWithoutValidation(name, value);
            }
        });

        builderContext.AddResponseTransform(transformContext =>
        {
            if (IsCommercialStateMutation(transformContext.HttpContext.Request))
            {
                var entitlementCache = transformContext.HttpContext.RequestServices.GetService<ITenantEntitlementCache>();
                if (entitlementCache is not null)
                {
                    string? tenantId = transformContext.HttpContext.User.FindFirst(CadenceClaimTypes.TenantId)?.Value;
                    if (!string.IsNullOrWhiteSpace(tenantId))
                    {
                        entitlementCache.Evict(tenantId);
                    }
                    else
                    {
                        entitlementCache.EvictAll();
                    }
                }
            }

            return ValueTask.CompletedTask;
        });
    }

    private static bool RequiresDownstreamPostureLookup(HttpRequest request) =>
        request.Path.StartsWithSegments("/api/v1", StringComparison.OrdinalIgnoreCase)
        && !request.Path.Equals("/api/v1/status", StringComparison.OrdinalIgnoreCase)
        && !request.Path.StartsWithSegments("/api/v1/signatures", StringComparison.OrdinalIgnoreCase)
        && !request.Path.StartsWithSegments("/api/v1/kernel/onboarding/trial", StringComparison.OrdinalIgnoreCase);

    private static async Task WritePostureUnavailableAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.ContentType = "application/problem+json";
        await JsonSerializer.SerializeAsync(
            context.Response.Body,
            new
            {
                type = "https://cadence.clinical/errors/K.Commercial.EntitlementPostureUnavailable",
                title = "Workspace entitlement posture unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "The gateway could not verify the workspace's commercial entitlement posture from the Clinical Kernel and failed closed.",
                code = "K.Commercial.EntitlementPostureUnavailable",
            },
            cancellationToken: context.RequestAborted).ConfigureAwait(false);
    }

    private static bool IsCommercialStateMutation(HttpRequest request) =>
        HttpMethods.IsPost(request.Method)
        && (request.Path.StartsWithSegments("/api/v1/kernel/entitlements/tier", StringComparison.OrdinalIgnoreCase)
            || request.Path.StartsWithSegments("/api/v1/kernel/entitlements/activate", StringComparison.OrdinalIgnoreCase)
            || request.Path.StartsWithSegments("/api/v1/kernel/onboarding/trial", StringComparison.OrdinalIgnoreCase));
}
