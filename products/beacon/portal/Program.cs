using System;
using System.Globalization;
using System.Net.Http;
using System.Threading.RateLimiting;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

long maxRequestBodySizeBytes = builder.Configuration.GetValue<long?>("BeaconPortal:MaxRequestBodySizeBytes")
    ?? BeaconInternalEdgeProtocol.DefaultMaxBodyBytes;
if (maxRequestBodySizeBytes <= 0)
{
    maxRequestBodySizeBytes = BeaconInternalEdgeProtocol.DefaultMaxBodyBytes;
}

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Limits.MaxRequestBodySize = maxRequestBodySizeBytes;
});

builder.Services.TryAddSingleton<IClock>(SystemClock.Instance);
builder.Services.AddHttpContextAccessor();

// Trusted reverse-proxy forwarded headers resolved before anonymous ingress rate limiting.
BeaconPortalForwardedHeadersOptions forwardedHeadersConfig =
    BeaconPortalForwardedHeadersOptions.FromConfiguration(builder.Configuration);
forwardedHeadersConfig.Validate();
builder.Services.Configure<ForwardedHeadersOptions>(options => forwardedHeadersConfig.ApplyTo(options));

bool isDevOrTest = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Test");

// Configure dedicated participant OIDC authentication (and Development/Test-only HMAC fallback).
// Outside Development/Test, OIDC_AUTHORITY is mandatory and HMAC fallback is refused at startup (PLAT-NFR-701).
builder.Services.AddOptions<BeaconPortalAuthOptions>()
    .Configure<IConfiguration>((options, cfg) =>
    {
        options.OidcAuthority ??= cfg["OIDC_AUTHORITY"] ?? cfg["BeaconPortal:OidcAuthority"];
        string? audience = cfg["OIDC_AUDIENCE"] ?? cfg["BeaconPortal:OidcAudience"];
        if (!string.IsNullOrWhiteSpace(audience))
        {
            options.OidcAudience = audience.Trim();
        }

        string? requireHttps = cfg["OIDC_REQUIRE_HTTPS_METADATA"] ?? cfg["BeaconPortal:OidcRequireHttpsMetadata"];
        if (bool.TryParse(requireHttps, out bool parsedHttps))
        {
            options.RequireHttpsMetadata = parsedHttps;
        }

        options.OidcValidIssuer ??= cfg["BeaconPortal:OidcValidIssuer"];
        options.ParticipantTokenSecret ??= cfg["BEACON_PORTAL_PARTICIPANT_TOKEN_SECRET"]
            ?? cfg["BeaconPortal:ParticipantTokenSecret"];
    })
    .Validate(
        options => isDevOrTest || string.IsNullOrWhiteSpace(options.ParticipantTokenSecret),
        "Cadence.Beacon.Portal refuses HMAC participant token fallback (BEACON_PORTAL_PARTICIPANT_TOKEN_SECRET / BeaconPortal:ParticipantTokenSecret) outside Development/Test.")
    .Validate(
        options => isDevOrTest || !string.IsNullOrWhiteSpace(options.OidcAuthority),
        "Cadence.Beacon.Portal requires OIDC_AUTHORITY (or BeaconPortal:OidcAuthority) outside Development/Test.")
    .Validate(
        options => isDevOrTest || options.RequireHttpsMetadata,
        "Cadence.Beacon.Portal requires HTTPS OIDC metadata (OIDC_REQUIRE_HTTPS_METADATA=true) outside Development/Test.")
    .Validate(
        options => !isDevOrTest
            || !string.IsNullOrWhiteSpace(options.OidcAuthority)
            || options.OidcSigningKey is not null
            || (options.ParticipantTokenSecret is { Length: >= BeaconPortalAuthOptions.MinimumSecretLength }),
        "Cadence.Beacon.Portal requires OIDC_AUTHORITY (or BeaconPortal:OidcAuthority) or an explicit BeaconPortal:ParticipantTokenSecret of at least 32 characters.")
    .ValidateOnStart();

builder.Services.AddSingleton<OidcParticipantTokenValidator>();
builder.Services.AddSingleton<IParticipantTokenValidator>(sp =>
{
    BeaconPortalAuthOptions authOptions = sp.GetRequiredService<IOptions<BeaconPortalAuthOptions>>().Value;
    OidcParticipantTokenValidator oidcValidator = sp.GetRequiredService<OidcParticipantTokenValidator>();
    IClock clock = sp.GetRequiredService<IClock>();

    HmacParticipantTokenValidator? hmacValidator = isDevOrTest && !string.IsNullOrWhiteSpace(authOptions.ParticipantTokenSecret)
        ? new HmacParticipantTokenValidator(authOptions.ParticipantTokenSecret, clock)
        : null;

    return new CompositeParticipantTokenValidator(oidcValidator, hmacValidator);
});

// Mediated HTTP forwarding to Cadence.Platform.Host internal participant endpoints.
builder.Services.AddOptions<BeaconInternalClientOptions>()
    .Configure<IConfiguration>((options, cfg) =>
    {
        options.InternalBackendUrl ??= cfg[BeaconInternalEdgeProtocol.InternalUrlEnvironmentVariable]
            ?? cfg[BeaconInternalEdgeProtocol.InternalUrlConfigurationKey]
            ?? (isDevOrTest ? "http://localhost:8020" : null);
        options.InternalEdgeKey ??= cfg[BeaconInternalEdgeProtocol.InternalKeyEnvironmentVariable]
            ?? cfg[BeaconInternalEdgeProtocol.InternalKeyConfigurationKey];
        int? timeoutSeconds = cfg.GetValue<int?>("BeaconPortal:InternalClientTimeoutSeconds");
        if (timeoutSeconds is > 0)
        {
            options.Timeout = TimeSpan.FromSeconds(timeoutSeconds.Value);
        }
    })
    .Validate(
        options => isDevOrTest || MediatedSigTokenUseStoreOptions.IsValidEndpoint(options.InternalBackendUrl, requireHttps: true),
        $"Cadence.Beacon.Portal requires {BeaconInternalEdgeProtocol.InternalUrlEnvironmentVariable} (or {BeaconInternalEdgeProtocol.InternalUrlConfigurationKey}) as an absolute https URI outside Development/Test.")
    .Validate(
        options => string.IsNullOrWhiteSpace(options.InternalBackendUrl)
            || MediatedSigTokenUseStoreOptions.IsValidEndpoint(options.InternalBackendUrl, requireHttps: !isDevOrTest),
        $"{BeaconInternalEdgeProtocol.InternalUrlEnvironmentVariable} (or {BeaconInternalEdgeProtocol.InternalUrlConfigurationKey}) must be an absolute https URI outside Development/Test (or http/https in Development/Test).")
    .Validate(
        options => isDevOrTest
            ? options.InternalEdgeKey is null || options.InternalEdgeKey.Trim().Length >= BeaconInternalEdgeProtocol.MinimumKeyLength
            : options.InternalEdgeKey is not null && options.InternalEdgeKey.Trim().Length >= BeaconInternalEdgeProtocol.MinimumKeyLength,
        $"{BeaconInternalEdgeProtocol.InternalKeyEnvironmentVariable} (or {BeaconInternalEdgeProtocol.InternalKeyConfigurationKey}) must be at least {BeaconInternalEdgeProtocol.MinimumKeyLength} characters (required outside Development/Test).")
    .Validate<IConfiguration>(
        (options, cfg) => BeaconInternalClientOptions.IsDistinctEdgeKey(options.InternalEdgeKey, cfg),
        $"{BeaconInternalEdgeProtocol.InternalKeyEnvironmentVariable} must be cryptographically distinct from GATEWAY_SECRET and {ParticipantSignatureSigningOptions.ConfigurationKey}.")
    .ValidateOnStart();

builder.Services.AddHttpClient<BeaconInternalParticipantClient>((sp, client) =>
{
    BeaconInternalClientOptions clientOptions = sp.GetRequiredService<IOptions<BeaconInternalClientOptions>>().Value;
    string target;
    if (!string.IsNullOrWhiteSpace(clientOptions.InternalBackendUrl))
    {
        target = clientOptions.InternalBackendUrl.Trim();
    }
    else if (isDevOrTest)
    {
        target = "http://localhost:8020";
    }
    else
    {
        throw new InvalidOperationException(
            $"{BeaconInternalEdgeProtocol.InternalUrlEnvironmentVariable} is required outside Development/Test.");
    }

    client.BaseAddress = new Uri(target, UriKind.Absolute);
    client.Timeout = clientOptions.Timeout > TimeSpan.Zero
        ? clientOptions.Timeout
        : BeaconInternalClientOptions.DefaultTimeout;
}).ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler
{
    AllowAutoRedirect = false,
});

// Isolated participant step-up signature verification & DB-free mediated single-use token store.
builder.Services.AddParticipantSignatureVerification(builder.Configuration, builder.Environment);
builder.Services.AddOptions<MediatedSigTokenUseStoreOptions>()
    .Bind(builder.Configuration.GetSection(MediatedSigTokenUseStoreOptions.SectionName))
    .Validate(
        options => isDevOrTest || MediatedSigTokenUseStoreOptions.IsValidEndpoint(options.SigTokenStoreEndpoint, requireHttps: true),
        "Cadence.Beacon.Portal requires BeaconPortal:SigTokenStoreEndpoint (absolute https URI) outside Development/Test.")
    .Validate(
        options => string.IsNullOrWhiteSpace(options.SigTokenStoreEndpoint)
            || MediatedSigTokenUseStoreOptions.IsValidEndpoint(options.SigTokenStoreEndpoint, requireHttps: !isDevOrTest),
        "BeaconPortal:SigTokenStoreEndpoint must be an absolute https URI outside Development/Test (or http/https in Development/Test).")
    .ValidateOnStart();
builder.Services.AddHttpClient(MediatedSigTokenUseStore.HttpClientName, static client =>
    client.Timeout = MediatedSigTokenUseStore.DefaultTimeout)
    .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler
    {
        AllowAutoRedirect = false,
    });
builder.Services.TryAddSingleton<MediatedSigTokenUseStore>();
builder.Services.TryAddSingleton<IDurableParticipantSigTokenUseStore>(sp => sp.GetRequiredService<MediatedSigTokenUseStore>());
builder.Services.TryAddSingleton<IParticipantSigTokenUseStore>(sp => sp.GetRequiredService<IDurableParticipantSigTokenUseStore>());
builder.Services.AddHostedService<ParticipantSigTokenUseStoreStartupCheck>();

// Built-in ASP.NET Core sliding-window rate limiting: IP-partitioned for anonymous ingress,
// (TenantId, ParticipantSubject)-partitioned for authenticated participant traffic.
int anonymousPermitLimit = builder.Configuration.GetValue("BeaconPortal:RateLimiting:AnonymousPermitLimit", 60);
int participantPermitLimit = builder.Configuration.GetValue("BeaconPortal:RateLimiting:ParticipantPermitLimit", 120);
int windowSeconds = builder.Configuration.GetValue("BeaconPortal:RateLimiting:WindowSeconds", 60);
int segmentsPerWindow = builder.Configuration.GetValue("BeaconPortal:RateLimiting:SegmentsPerWindow", 6);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        int retryAfterSeconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter)
            ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
            : Math.Max(1, windowSeconds);
        context.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.HttpContext.Response.WriteAsJsonAsync(
            new
            {
                title = "Too Many Requests",
                status = StatusCodes.Status429TooManyRequests,
                detail = "Participant edge rate limit exceeded. Retry after the indicated window.",
            },
            cancellationToken).ConfigureAwait(false);
    };

    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        string path = httpContext.Request.Path.Value ?? string.Empty;
        if (ParticipantPortalPerimeterMiddleware.IsPublicHealthPath(path))
        {
            return RateLimitPartition.GetNoLimiter("health");
        }

        if (httpContext.Items.TryGetValue(ParticipantPortalHttpContextKeys.CallerItemKey, out object? rawCaller)
            && rawCaller is ParticipantCallerIdentity caller)
        {
            string participantKey = $"participant:{caller.TenantId}:{caller.ParticipantSubject}";
            return RateLimitPartition.GetSlidingWindowLimiter(
                participantKey,
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, participantPermitLimit),
                    Window = TimeSpan.FromSeconds(Math.Max(1, windowSeconds)),
                    SegmentsPerWindow = Math.Max(1, segmentsPerWindow),
                    QueueLimit = 0,
                });
        }

        string clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetSlidingWindowLimiter(
            $"ip:{clientIp}",
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, anonymousPermitLimit),
                Window = TimeSpan.FromSeconds(Math.Max(1, windowSeconds)),
                SegmentsPerWindow = Math.Max(1, segmentsPerWindow),
                QueueLimit = 0,
            });
    });

    options.AddPolicy(ParticipantSignatureVerificationEndpoints.RateLimitPolicy, httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.User.FindFirst("sub")?.Value ?? "anonymous",
        static _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = ParticipantSignatureVerificationEndpoints.AttemptsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
});

WebApplication app = builder.Build();

app.UseForwardedHeaders();
app.UseMiddleware<ParticipantPortalPerimeterMiddleware>();
app.UseRateLimiter();
app.UseMiddleware<ParticipantAuthEnforcementMiddleware>();

app.MapGet("/healthz/live", () => TypedResults.Ok(new { status = "live", host = "Cadence.Beacon.Portal" }))
    .AllowAnonymous();

app.MapGet("/healthz/ready", () => TypedResults.Ok(new { status = "ready", host = "Cadence.Beacon.Portal" }))
    .AllowAnonymous();

app.MapGet("/status", () => TypedResults.Ok(new { service = "Cadence.Beacon.Portal", product = "beacon", isolation = "physical-public-edge" }))
    .AllowAnonymous();

app.MapParticipantSignatureVerificationEndpoints();
app.MapBeaconPortalBffEndpoints();

await app.RunAsync().ConfigureAwait(false);

/// <summary>
/// Host entry point type exposed for <c>WebApplicationFactory&lt;Program&gt;</c> perimeter tests.
/// </summary>
public partial class Program
{
    protected Program()
    {
    }
}
