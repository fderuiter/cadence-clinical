using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing.Security;
using Cadence.Topology;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.TestSupport.E2E;

/// <summary>
/// Multi-host E2E signing proxy that stands in for Keycloak and the API Gateway during live browser-to-PostgreSQL
/// tests without MSW. Routes browser requests to live .NET host handlers via <see cref="ServiceTopology.Services"/>
/// longest-prefix matching, supports persona context switching (<c>POST /__e2e__/persona</c>,
/// <c>GET /__e2e__/session</c>, <c>X-E2E-Persona</c>), and issues real HS256 <c>X-Sig-Token</c> step-up tokens at
/// <c>POST /api/v1/auth/signature-verification</c> using <see cref="SigTokenIssuer"/>.
/// </summary>
public sealed class LiveStackSigningProxy : IAsyncDisposable
{
    private static readonly string[] PassthroughRequestHeaders =
    [
        "Idempotency-Key",
        "If-Match",
        "If-None-Match",
        "Accept",
        "Accept-Language",
    ];

    private static readonly string[] PassthroughResponseHeaders =
    [
        "Location",
        "ETag",
        "Cache-Control",
        "X-Request-Id",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly WebApplication _app;
    private readonly IReadOnlyList<ServiceRoute> _routes;
    private readonly HttpClient? _defaultClient;
    private readonly Dictionary<string, GatewayIdentity> _personas;
    private readonly byte[] _secretBytes;
    private readonly IClock _clock;
    private readonly object _personaLock = new();
    private GatewayIdentity _activePersona;

    private LiveStackSigningProxy(
        WebApplication app,
        Uri listenUri,
        IReadOnlyList<ServiceRoute> routes,
        HttpClient? defaultClient,
        GatewayIdentity initialPersona,
        Dictionary<string, GatewayIdentity> personas,
        byte[] secretBytes,
        IClock clock)
    {
        _app = app;
        BaseUri = listenUri;
        _routes = routes;
        _defaultClient = defaultClient;
        _activePersona = initialPersona;
        _personas = personas;
        _secretBytes = secretBytes;
        _clock = clock;
    }

    /// <summary>The base URL the proxy is listening on (for example <c>http://127.0.0.1:8000</c>).</summary>
    public Uri BaseUri { get; private set; }

    /// <summary>The currently active caller identity signed onto forwarded requests.</summary>
    public GatewayIdentity ActivePersona
    {
        get
        {
            lock (_personaLock)
            {
                return _activePersona;
            }
        }
    }

    /// <summary>Switches the active caller identity for subsequent proxied requests.</summary>
    public void SetPersona(GatewayIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        lock (_personaLock)
        {
            _activePersona = identity;
        }
    }

    /// <summary>Registers a named persona that browser specs can switch to via <c>POST /__e2e__/persona</c>.</summary>
    public void RegisterPersona(string key, GatewayIdentity identity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(identity);
        lock (_personaLock)
        {
            _personas[key] = identity;
        }
    }

    /// <summary>
    /// Starts a live signing proxy listening on <paramref name="listenUrl"/> (default <c>http://127.0.0.1:0</c>
    /// for an ephemeral port, or <c>http://localhost:8000</c> for Vite's default proxy target).
    /// </summary>
    /// <param name="serviceClients">Map of <see cref="CadenceService.Name"/> to an <see cref="HttpClient"/> backed by that host's handler.</param>
    /// <param name="initialPersona">Initial caller identity signed onto forwarded requests.</param>
    /// <param name="personas">Optional named personas selectable via <c>POST /__e2e__/persona</c> or <c>X-E2E-Persona</c>.</param>
    /// <param name="defaultClient">Optional fallback client when only a single host is registered.</param>
    /// <param name="listenUrl">URL to bind Kestrel to.</param>
    /// <param name="gatewaySecret">Shared HMAC and HS256 secret (defaults to <see cref="TestSecurityContext.GatewaySecret"/>).</param>
    /// <param name="clock">Clock for gateway timestamps and HS256 token issuance (defaults to <see cref="SystemClock.Instance"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<LiveStackSigningProxy> StartAsync(
        IReadOnlyDictionary<string, HttpClient> serviceClients,
        GatewayIdentity initialPersona,
        IReadOnlyDictionary<string, GatewayIdentity>? personas = null,
        HttpClient? defaultClient = null,
        string? listenUrl = null,
        string gatewaySecret = TestSecurityContext.GatewaySecret,
        IClock? clock = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(serviceClients);
        ArgumentNullException.ThrowIfNull(initialPersona);

        string effectiveListenUrl = string.IsNullOrWhiteSpace(listenUrl)
            ? new UriBuilder(Uri.UriSchemeHttp, IPAddress.Loopback.ToString(), 0).Uri.GetLeftPart(UriPartial.Authority)
            : listenUrl;

        var routes = BuildServiceRoutes(serviceClients);
        var personaMap = new Dictionary<string, GatewayIdentity>(StringComparer.OrdinalIgnoreCase);
        if (personas is not null)
        {
            foreach (var (key, identity) in personas)
            {
                personaMap[key] = identity;
            }
        }

        personaMap.TryAdd(initialPersona.UserId, initialPersona);

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls(effectiveListenUrl);
        var app = builder.Build();

        LiveStackSigningProxy? proxy = null;

        app.MapGet("/__e2e__/session", (HttpContext context) =>
        {
            var identity = proxy!.ResolvePersona(context.Request);
            return Results.Json(new
            {
                authenticated = true,
                user_id = identity.UserId,
                username = identity.UserId,
                roles = identity.Roles,
                tenant_id = identity.TenantId,
                site_ids = identity.SiteIds,
                study_ids = identity.StudyIds ?? [],
                product_families = identity.ProductFamilies ?? [],
            }, JsonOptions);
        });

        app.MapPost("/__e2e__/persona", async (HttpContext context) =>
        {
            using var doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
            var root = doc.RootElement;
            var current = proxy!.ActivePersona;

            if (root.TryGetProperty("persona", out var personaProp) && personaProp.ValueKind == JsonValueKind.String)
            {
                string key = personaProp.GetString() ?? string.Empty;
                if (proxy.TryGetPersona(key, out var named))
                {
                    proxy.SetPersona(named);
                    return Results.Json(new { switched = true, user_id = named.UserId, roles = named.Roles }, JsonOptions);
                }
            }

            string userId = current.UserId;
            if (root.TryGetProperty("user_id", out var uidProp) && uidProp.ValueKind == JsonValueKind.String)
            {
                userId = uidProp.GetString() ?? current.UserId;
            }
            else if (root.TryGetProperty("username", out var unameProp) && unameProp.ValueKind == JsonValueKind.String)
            {
                userId = unameProp.GetString() ?? current.UserId;
            }

            IReadOnlyList<string> roles = root.TryGetProperty("roles", out var rolesProp) && rolesProp.ValueKind == JsonValueKind.Array
                ? rolesProp.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray()
                : current.Roles;

            IReadOnlyList<string> siteIds = root.TryGetProperty("site_ids", out var sitesProp) && sitesProp.ValueKind == JsonValueKind.Array
                ? sitesProp.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToArray()
                : current.SiteIds;

            string? tenantId = root.TryGetProperty("tenant_id", out var tenantProp) && tenantProp.ValueKind == JsonValueKind.String
                ? tenantProp.GetString()
                : current.TenantId;

            var updated = current with
            {
                UserId = userId,
                Roles = roles,
                SiteIds = siteIds,
                TenantId = tenantId,
            };
            proxy.SetPersona(updated);
            return Results.Json(new { switched = true, user_id = updated.UserId, roles = updated.Roles }, JsonOptions);
        });

        app.MapPost("/api/v1/auth/signature-verification", async (HttpContext context) =>
        {
            var identity = proxy!.ResolvePersona(context.Request);
            if (!SigTokenIssuer.MayObtainSignatureToken(identity.Roles))
            {
                context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    detail = "Auditors and inspectors are prohibited from obtaining e-signature tokens.",
                    error = "AUDITOR_SIGNATURE_FORBIDDEN",
                }, JsonOptions, context.RequestAborted);
                return;
            }

            using var doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
            var root = doc.RootElement;
            string action = root.TryGetProperty("action", out var actionProp) && actionProp.ValueKind == JsonValueKind.String
                ? actionProp.GetString() ?? string.Empty
                : string.Empty;
            string semanticAction = root.TryGetProperty("semantic_action", out var semProp) && semProp.ValueKind == JsonValueKind.String
                ? semProp.GetString() ?? string.Empty
                : string.Empty;
            string? batchId = root.TryGetProperty("batch_id", out var batchProp) && batchProp.ValueKind == JsonValueKind.String
                ? batchProp.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(action) || string.IsNullOrWhiteSpace(semanticAction))
            {
                context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
                await context.Response.WriteAsJsonAsync(new
                {
                    detail = "Both action and semantic_action are required to issue X-Sig-Token.",
                }, JsonOptions, context.RequestAborted);
                return;
            }

            string token = SigTokenIssuer.Issue(
                new SigTokenGrant(
                    identity.UserId,
                    identity.UserId,
                    identity.Roles.Select(r => r.ToLowerInvariant()).ToArray(),
                    action,
                    semanticAction,
                    batchId),
                proxy._clock.UtcNow,
                proxy._secretBytes);

            context.Response.Headers.CacheControl = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                sig_token = token,
                expires_in = (int)SigTokenClaims.Lifetime.TotalSeconds,
            }, JsonOptions, context.RequestAborted);
        });

        app.Map("/api/{**path}", async (HttpContext context) =>
        {
            await proxy!.ForwardAsync(context);
        });

        proxy = new LiveStackSigningProxy(
            app,
            new Uri(effectiveListenUrl, UriKind.Absolute),
            routes,
            defaultClient ?? (serviceClients.Count == 1 ? serviceClients.Values.First() : null),
            initialPersona,
            personaMap,
            GatewayIdentity.EncodeSecret(gatewaySecret),
            clock ?? SystemClock.Instance);

        await app.StartAsync(cancellationToken).ConfigureAwait(false);

        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
        string actualAddress = addresses?.FirstOrDefault() ?? effectiveListenUrl;
        proxy.BaseUri = new Uri(actualAddress, UriKind.Absolute);
        return proxy;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    private bool TryGetPersona(string key, out GatewayIdentity identity)
    {
        lock (_personaLock)
        {
            return _personas.TryGetValue(key, out identity!);
        }
    }

    private GatewayIdentity ResolvePersona(HttpRequest request)
    {
        if (request.Headers.TryGetValue("X-E2E-Persona", out var personaHeader))
        {
            string key = personaHeader.ToString().Trim();
            if (!string.IsNullOrEmpty(key) && TryGetPersona(key, out var named))
            {
                return named;
            }
        }

        return ActivePersona;
    }

    private HttpClient? ResolveClient(PathString path)
    {
        string value = path.Value ?? string.Empty;
        foreach (var route in _routes)
        {
            if (value.StartsWith(route.PrefixWithSlash, StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, route.PrefixExact, StringComparison.OrdinalIgnoreCase))
            {
                return route.Client;
            }
        }

        return _defaultClient;
    }

    private async Task ForwardAsync(HttpContext context)
    {
        var targetClient = ResolveClient(context.Request.Path);
        if (targetClient is null)
        {
            context.Response.StatusCode = (int)HttpStatusCode.BadGateway;
            await context.Response.WriteAsJsonAsync(new
            {
                detail = $"No live backend host registered in LiveStackSigningProxy for path '{context.Request.Path}'.",
            }, JsonOptions, context.RequestAborted);
            return;
        }

        var identity = ResolvePersona(context.Request);
        string? decodedReason = ChangeReasonHeader.Read(context.Request);
        string? sigToken = context.Request.Headers.TryGetValue(GatewayHeaders.SigToken, out var sigVals)
            ? sigVals.ToString()
            : null;

        var effectiveIdentity = identity with
        {
            ChangeReason = decodedReason,
            SigToken = string.IsNullOrWhiteSpace(sigToken) ? null : sigToken,
        };

        using var forward = new HttpRequestMessage(
            new HttpMethod(context.Request.Method),
            new Uri($"{context.Request.Path}{context.Request.QueryString}", UriKind.Relative));

        if (context.Request.ContentLength > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding"))
        {
            using var body = new MemoryStream();
            await context.Request.Body.CopyToAsync(body, context.RequestAborted);
            forward.Content = new ByteArrayContent(body.ToArray());
            forward.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(context.Request.ContentType ?? "application/json");
        }

        var signedHeaders = effectiveIdentity.ToSignedHeaders(_clock.UtcNow, _secretBytes);
        foreach (var (name, val) in signedHeaders)
        {
            forward.Headers.TryAddWithoutValidation(name, val);
        }

        foreach (var name in PassthroughRequestHeaders)
        {
            if (context.Request.Headers.TryGetValue(name, out var val))
            {
                forward.Headers.TryAddWithoutValidation(name, val.ToString());
            }
        }

        using var response = await targetClient.SendAsync(forward, context.RequestAborted);
        context.Response.StatusCode = (int)response.StatusCode;
        context.Response.ContentType = response.Content.Headers.ContentType?.ToString();

        foreach (var name in PassthroughResponseHeaders)
        {
            if (response.Headers.TryGetValues(name, out var values))
            {
                context.Response.Headers[name] = values.ToArray();
            }
            else if (response.Content.Headers.TryGetValues(name, out var contentValues))
            {
                context.Response.Headers[name] = contentValues.ToArray();
            }
        }

        await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
    }

    private static IReadOnlyList<ServiceRoute> BuildServiceRoutes(IReadOnlyDictionary<string, HttpClient> serviceClients)
    {
        var list = new List<ServiceRoute>();
        foreach (var service in ServiceTopology.Services)
        {
            if (!serviceClients.TryGetValue(service.Name, out var client))
            {
                continue;
            }

            foreach (var prefix in service.RoutePrefixes)
            {
                string exact = $"/api/v1/{prefix.Trim('/')}";
                list.Add(new ServiceRoute(exact, $"{exact}/", client));
            }
        }

        // Longest prefix wins (matching YARP gateway precedence, e.g. execution/forms over execution).
        return list.OrderByDescending(r => r.PrefixExact.Length).ToList();
    }

    private sealed record ServiceRoute(string PrefixExact, string PrefixWithSlash, HttpClient Client);
}
