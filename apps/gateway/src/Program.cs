using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.RateLimiting;

using Cadence.Apps.Gateway;
using Cadence.Apps.Gateway.Signatures;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.DataProtection;
using Cadence.Telemetry;
using Cadence.Topology;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Yarp.ReverseProxy.Configuration;

var builder = WebApplication.CreateBuilder(args);
builder.AddCadenceWebDefaults();
builder.AddCadenceDataProtection();
builder.AddGatewayDevelopmentOpenApi();

// Callers authenticate with a Keycloak-issued bearer token. OIDC_AUTHORITY (the issuer browsers see) is
// required and the host refuses to start without it. OIDC_METADATA_ADDRESS optionally points discovery at
// an internal URL (for example the Keycloak container). OIDC_AUDIENCE is the API audience only the web
// client's tokens carry; outside Development it is required, so a token issued to another client in the
// realm (such as the password-grant e-signature client) is refused (#5037). It is validated whenever set.
string oidcAuthority = builder.Configuration["OIDC_AUTHORITY"] is { Length: > 0 } authority
    ? authority
    : throw new InvalidOperationException("OIDC_AUTHORITY must be set to the Keycloak realm URL (for example http://keycloak:8080/realms/cadence).");
string? oidcAudience = builder.Configuration["OIDC_AUDIENCE"];
if (string.IsNullOrWhiteSpace(oidcAudience) && !builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException(
        "OIDC_AUDIENCE must be set outside Development to the API audience the web client's tokens carry (for example cadence-api).");
}

bool isDevOrTest = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Test");
string? oidcMetadataAddress = builder.Configuration["OIDC_METADATA_ADDRESS"];
bool requireHttpsMetadata = builder.Configuration.GetValue("OIDC_REQUIRE_HTTPS_METADATA", true);
if (!isDevOrTest && !requireHttpsMetadata)
{
    throw new InvalidOperationException(
        "OIDC_REQUIRE_HTTPS_METADATA must be true outside Development/Test.");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = oidcAuthority;
        if (!string.IsNullOrWhiteSpace(oidcMetadataAddress))
        {
            options.MetadataAddress = oidcMetadataAddress;
        }

        options.RequireHttpsMetadata = requireHttpsMetadata;
        options.MapInboundClaims = false;
        options.TokenValidationParameters.ValidIssuer = oidcAuthority;
        options.TokenValidationParameters.NameClaimType = CadenceClaimTypes.Subject;
        options.TokenValidationParameters.RoleClaimType = GatewayIdentityForwarding.RoleClaimType;
        options.TokenValidationParameters.ValidateAudience = !string.IsNullOrWhiteSpace(oidcAudience);
        options.TokenValidationParameters.ValidAudience = oidcAudience;
        options.Events = new JwtBearerEvents { OnTokenValidated = GatewayIdentityForwarding.AddKeycloakRealmRoles };
    });

builder.Services.AddAuthorization(options =>
    options.FallbackPolicy = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
        .RequireAuthenticatedUser()
        .Build());

// Downstream services only trust identity headers signed with this secret.
builder.Services.AddOptions<GatewaySigningOptions>()
    .Configure(options => options.Secret = builder.Configuration["GATEWAY_SECRET"])
    .Validate(
        options => options.Secret is { Length: >= GatewayAuthenticationOptions.MinimumSecretLength },
        $"GATEWAY_SECRET must be set to a secret of at least {GatewayAuthenticationOptions.MinimumSecretLength} characters.")
    .ValidateOnStart();

// E-signature step-up: signers re-enter their password, which is checked with Keycloak through a client
// reserved for that purpose (direct access grants only), before a single-use X-Sig-Token is issued.
builder.Services.AddOptions<SignatureCredentialOptions>()
    .Configure(options =>
    {
        options.TokenEndpoint = SignatureCredentialOptions.TryResolveTokenEndpoint(
            builder.Configuration["OIDC_TOKEN_ENDPOINT"], oidcMetadataAddress, oidcAuthority, out var endpoint)
            ? endpoint
            : null;
        options.ClientId = builder.Configuration["OIDC_SIGNATURE_CLIENT_ID"] is { Length: > 0 } clientId
            ? clientId
            : SignatureCredentialOptions.DefaultClientId;
        options.ClientSecret = builder.Configuration["OIDC_SIGNATURE_CLIENT_SECRET"];
    })
    .ValidateDataAnnotations()
    .Validate(
        options => options.TokenEndpoint is { IsAbsoluteUri: true } uri
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps),
        "OIDC_TOKEN_ENDPOINT must resolve to an absolute http or https URI.")
    .Validate(
        options => isDevOrTest || options.TokenEndpoint is { IsAbsoluteUri: true, Scheme: "https" },
        "OIDC_TOKEN_ENDPOINT must use https outside Development/Test.")
    .Validate(
        options => !string.IsNullOrWhiteSpace(options.ClientId),
        "OIDC_SIGNATURE_CLIENT_ID must not be empty or whitespace.")
    .ValidateOnStart();
builder.Services.AddHttpClient<ICredentialVerifier, KeycloakCredentialVerifier>(client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddOptions<GatewaySignatureAssuranceOptions>()
    .Configure(options => options.RequireStepUpMfaForAllSigningRoles = builder.Configuration.GetValue(
        "GATEWAY_SIGNATURE_MFA_ENFORCEMENT",
        !builder.Environment.IsDevelopment()));
builder.Services.AddSingleton<IClock>(SystemClock.Instance);
// A tighter per-signer limit on password re-checks, on top of the gateway-wide limit (AddGatewayRateLimiting).
builder.Services.Configure<RateLimiterOptions>(options =>
{
    options.AddPolicy(SignatureTokenEndpoints.RateLimitPolicy, httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.User.FindFirst(CadenceClaimTypes.Subject)?.Value ?? string.Empty,
        _ => new FixedWindowRateLimiterOptions { PermitLimit = SignatureTokenEndpoints.AttemptsPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

// Each service's address. In all environments, any configured URL that is not an absolute http(s) URI
// fails startup immediately. Outside Development, ServiceTier.CoreHost URLs (kernel, platform-host) fail
// closed when omitted, while ServiceTier.LegacyTransitional services are cleanly omitted when unconfigured.
// In Development, missing URLs fall back to service.LocalUrl for local parity.
string? TryResolveServiceUrl(CadenceService service)
{
    if (builder.Configuration[service.UrlVariable] is not { Length: > 0 } url)
    {
        if (builder.Environment.IsDevelopment())
        {
            return service.LocalUrl.ToString();
        }

        return service.Tier == ServiceTier.CoreHost
            ? throw new InvalidOperationException($"{service.UrlVariable} must be set to the service's base URL outside Development.")
            : null;
    }

    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
    {
        throw new InvalidOperationException($"{service.UrlVariable} must be an absolute http or https URL (was '{url}').");
    }

    if (!isDevOrTest && uri.Scheme != Uri.UriSchemeHttps)
    {
        throw new InvalidOperationException($"{service.UrlVariable} must use https outside Development/Test (was '{url}').");
    }

    return url;
}

// The routes and clusters come from the service topology manifest (#5315). Every route must lead to paths its service
// maps; tests/Cadence.UnitTests/Gateway/GatewayRouteCoverageTests.cs checks both directions.
var resolvedServices = new List<(CadenceService Service, string Url)>(ServiceTopology.Services.Count);
var omittedLegacyServices = new List<string>();
foreach (CadenceService service in ServiceTopology.Services)
{
    string? resolvedUrl = TryResolveServiceUrl(service);
    if (resolvedUrl is null)
    {
        omittedLegacyServices.Add(service.Name);
        continue;
    }

    resolvedServices.Add((service, resolvedUrl));
}

var routes = resolvedServices
    .SelectMany(entry => entry.Service.RoutePrefixes.Select(prefix => new RouteConfig
    {
        RouteId = $"{entry.Service.Name}-{prefix.Replace('/', '-')}-route",
        ClusterId = entry.Service.ClusterId,
        Match = new RouteMatch { Path = $"/api/v1/{prefix}/{{**catch-all}}" },
    }))
    .ToArray();

builder.Services.AddGatewayClusterOptions(builder.Configuration);
var clusterEndpoints = resolvedServices
    .Select(entry => (entry.Service.ClusterId, entry.Url))
    .ToArray();

string kernelServiceUrl = TryResolveServiceUrl(ServiceTopology.Get(PlatformProductCatalog.KernelHostServiceName))!;
builder.Services.AddHttpClient(GatewayTenantEntitlementCache.HttpClientName, client =>
{
    client.BaseAddress = new Uri(kernelServiceUrl, UriKind.Absolute);
    client.Timeout = TimeSpan.FromSeconds(3);
});
builder.Services.TryAddSingleton<ITenantEntitlementCache, GatewayTenantEntitlementCache>();

builder.Services.AddOptions<GatewayAuthorityFreshnessOptions>()
    .Configure(options =>
    {
        options.EnforceAllTenantRoutes = builder.Configuration.GetValue(
            "GATEWAY_AUTHORITY_FRESHNESS_ENABLED",
            !builder.Environment.IsDevelopment());
        options.EnforceStrictPrivilegedSessions = builder.Configuration.GetValue(
            "GATEWAY_PRIVILEGED_SESSION_ENFORCEMENT",
            !builder.Environment.IsDevelopment());
    });
builder.Services.AddHttpClient(GatewayAuthorityFreshnessService.HttpClientName, client =>
{
    client.BaseAddress = new Uri(kernelServiceUrl, UriKind.Absolute);
    client.Timeout = GatewayAuthorityFreshnessService.FreshnessBound;
});
builder.Services.AddOptions<OidcSessionBrokerOptions>()
    .Configure(options =>
    {
        if (SignatureCredentialOptions.TryResolveTokenEndpoint(
            builder.Configuration["OIDC_TOKEN_ENDPOINT"], oidcMetadataAddress, oidcAuthority, out var tokenEndpoint))
        {
            options.TokenEndpoint = tokenEndpoint;
            options.LogoutEndpoint = OidcSessionBrokerOptions.DeriveSiblingEndpoint(tokenEndpoint, "logout");
            options.RevocationEndpoint = OidcSessionBrokerOptions.DeriveSiblingEndpoint(tokenEndpoint, "revoke");
        }

        options.ClientId = builder.Configuration["OIDC_WEB_CLIENT_ID"] is { Length: > 0 } webClientId
            ? webClientId
            : OidcSessionBrokerOptions.DefaultClientId;
        options.ClientSecret = builder.Configuration["OIDC_WEB_CLIENT_SECRET"];
    });
builder.Services.AddHttpClient<IOidcSessionBroker, KeycloakOidcSessionBroker>(client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.TryAddSingleton<IAuthorityFreshnessService, GatewayAuthorityFreshnessService>();
builder.Services.TryAddSingleton<ISessionActivityTracker, KernelSessionActivityTracker>();
builder.Services.TryAddSingleton<IRefreshTokenFamilyService, KernelRefreshTokenFamilyService>();

builder.Services.AddGatewayRateLimiting(builder.Configuration);

builder.Services.AddSingleton<IProxyConfigProvider>(sp =>
    new GatewayProxyConfigProvider(routes, clusterEndpoints, sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<GatewayClusterOptions>>()));
builder.Services.AddReverseProxy()
    .AddTransforms(GatewayIdentityForwarding.AddSignedIdentityTransform);

var app = builder.Build();
if (omittedLegacyServices.Count > 0)
{
    app.Logger.LogInformation(
        "Omitted {OmittedCount} unconfigured LegacyTransitional gateway services outside Development: {OmittedServices}",
        omittedLegacyServices.Count,
        string.Join(", ", omittedLegacyServices));
}

app.UseCadenceWebDefaults();
app.UseAuthentication();
// After authentication, so each signed-in caller has their own limit; before authorization, so a flood of
// bad tokens is limited per client address too.
app.UseRateLimiter();
app.UseAuthorization();
app.UseChangeReasonValidation();
app.UseAuthorityFreshnessAndSessionPolicy();
app.UseTenantEntitlementPosture();

app.MapGet("/healthz", () => TypedResults.Ok(new { status = "healthy", service = "Cadence.Apps.Gateway", version = "10.0" }))
    .WithName("HealthCheck")
    .WithSummary("Gateway liveness and readiness probe.")
    .AllowAnonymous();

var api = app.MapGroup("/api/v1");
api.MapGet("/status", () => TypedResults.Ok(new { mode = "Active", gateway = "Cadence.Gateway.NET10" }))
    .WithName("GatewayStatus")
    .WithSummary("Returns gateway dispatch status.")
    .AllowAnonymous();

app.MapGatewayDevelopmentOpenApi(TryResolveServiceUrl);
app.MapSignatureTokenEndpoints();
app.MapRefreshTokenEndpoints();
app.MapReverseProxy();

await app.RunAsync();

namespace Cadence.Apps.Gateway
{
    public partial class Program
    {
        protected Program()
        {
        }
    }
}
