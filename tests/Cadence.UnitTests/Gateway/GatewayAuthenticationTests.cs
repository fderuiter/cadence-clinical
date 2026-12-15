using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;

using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

using Xunit;

namespace Cadence.UnitTests.Gateway;

/// <summary>
/// Runs the real gateway in front of a header-echoing downstream service and checks that it only forwards
/// callers holding a valid OIDC token, replaces any identity headers the client sent with ones derived from
/// that token, and signs them so downstream services can verify them.
/// </summary>
public sealed class GatewayAuthenticationTests(GatewayAuthenticationTests.GatewayFixture fixture)
    : IClassFixture<GatewayAuthenticationTests.GatewayFixture>
{
    private const string ProxiedPath = "/api/v1/beacon/subjects/s-1";

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task Healthz_WithoutToken_IsAnonymous()
    {
        using var client = fixture.Gateway.CreateClient();

        var response = await client.GetAsync("/healthz", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task ProxiedRoute_WithoutToken_Returns401AndIsNotForwarded()
    {
        using var client = fixture.Gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ProxiedPath);
        request.Headers.Add(GatewayHeaders.UserId, "attacker");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task ProxiedRoute_WithTokenFromUntrustedKey_Returns401()
    {
        using var client = fixture.Gateway.CreateClient();
        var untrusted = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("an-entirely-different-signing-key-0123456789")) { KeyId = "trusted" };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", GatewayFixture.CreateToken("cra-01", ["CRA"], untrusted));

        var response = await client.GetAsync(ProxiedPath, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task ProxiedRoute_WithValidToken_ForwardsSignedIdentityFromTokenOnly()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = fixture.Gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ProxiedPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", GatewayFixture.CreateToken("cra-01", ["CRA", "Monitor"], tenant: "tenant-a"));
        request.Headers.Add(GatewayHeaders.UserId, "someone-else");
        request.Headers.Add(GatewayHeaders.TenantId, "tenant-b");
        request.Headers.Add(GatewayHeaders.Roles, "Site Investigator");
        request.Headers.Add("X-User-Role", "admin");
        request.Headers.Add(GatewayHeaders.Signature, "deadbeef");
        request.Headers.Add(GatewayHeaders.ChangeReason, "Transcription error");

        var response = await client.SendAsync(request, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, response.Headers.WwwAuthenticate.ToString());
        var echoed = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        var headers = new Dictionary<string, string>(echoed!, StringComparer.OrdinalIgnoreCase);

        headers[GatewayHeaders.UserId].Should().Be("cra-01");
        headers[GatewayHeaders.Roles].Should().Be("CRA,Monitor");
        headers[GatewayHeaders.TenantId].Should().Be("tenant-a");
        headers[GatewayHeaders.ChangeReason].Should().Be("Transcription error");
        headers.Should().NotContainKey("X-User-Role");
        headers.Should().NotContainKey("Authorization");

        HmacSigner.VerifyGatewaySignature(
            userId: headers[GatewayHeaders.UserId],
            roles: headers[GatewayHeaders.Roles],
            timestamp: headers[GatewayHeaders.Timestamp],
            signature: headers[GatewayHeaders.Signature],
            secret: GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret),
            changeReason: headers[GatewayHeaders.ChangeReason],
            tenantId: headers[GatewayHeaders.TenantId],
            tenantProductFamilies: headers[GatewayHeaders.TenantProductFamilies]).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task ProxiedRoute_WithEncodedNonLatinReason_ForwardsItEncodedAndSignsTheTypedText()
    {
        // #4895, ADR-2495: the browser sends RFC 8187 (lowercase hex here), the gateway signs what was typed
        // and forwards the canonical ASCII form the downstream decodes back to the same text.
        const string typed = "IRB approval — 治験";
        var ct = TestContext.Current.CancellationToken;
        using var client = fixture.Gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ProxiedPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", GatewayFixture.CreateToken("cra-01", ["CRA"]));
        request.Headers.Add(GatewayHeaders.ChangeReason, "utf-8''IRB%20approval%20%e2%80%94%20%e6%b2%bb%e9%a8%93");

        var response = await client.SendAsync(request, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var echoed = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        var headers = new Dictionary<string, string>(echoed!, StringComparer.OrdinalIgnoreCase);
        headers[GatewayHeaders.ChangeReason].Should().Be(ChangeReasonHeader.Encode(typed));

        HmacSigner.VerifyGatewaySignature(
            userId: headers[GatewayHeaders.UserId],
            roles: headers[GatewayHeaders.Roles],
            timestamp: headers[GatewayHeaders.Timestamp],
            signature: headers[GatewayHeaders.Signature],
            secret: GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret),
            changeReason: typed).Should().BeTrue();
    }

    /// <summary>
    /// A token that names no tenant forwards no tenant, and a tenant header the caller adds is dropped: there is no
    /// fallback tenant, so a kernel host refuses the caller (#5038).
    /// </summary>
    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task ProxiedRoute_WithATokenNamingNoTenant_ForwardsNoTenant()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = fixture.Gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ProxiedPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", GatewayFixture.CreateToken("cra-01", ["CRA"]));
        request.Headers.Add(GatewayHeaders.TenantId, "tenant-b");

        var response = await client.SendAsync(request, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var echoed = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        var headers = new Dictionary<string, string>(echoed!, StringComparer.OrdinalIgnoreCase);
        headers.Should().NotContainKey(GatewayHeaders.TenantId);
        HmacSigner.VerifyGatewaySignature(
            userId: headers[GatewayHeaders.UserId],
            roles: headers[GatewayHeaders.Roles],
            timestamp: headers[GatewayHeaders.Timestamp],
            signature: headers[GatewayHeaders.Signature],
            secret: GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret)).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task ProxiedRoute_WithMalformedEncodedReason_Returns400AndIsNotForwarded()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = fixture.Gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ProxiedPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", GatewayFixture.CreateToken("cra-01", ["CRA"]));
        request.Headers.Add(GatewayHeaders.ChangeReason, "UTF-8''bad%ZZ");

        var response = await client.SendAsync(request, ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(ct)).Should().Contain("RFC 8187");
    }

    [Fact]
    [Trait("Category", "GxP_IQ")]
    public void HostStartup_WithoutOidcAuthority_FailsFast()
    {
        using var unconfigured = new WebApplicationFactory<Cadence.Apps.Gateway.Program>()
            .WithWebHostBuilder(builder => builder
                .UseSetting("OIDC_AUTHORITY", string.Empty)
                .UseTestGatewaySecret());

        Action start = () => unconfigured.CreateClient();

        start.Should().Throw<InvalidOperationException>().WithMessage("*OIDC_AUTHORITY*");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task ProxiedRoute_SignsTenantReadOnlyFromKernelEntitlementCache_StripsClientForgery_ExpiresAt30s_AndEvictsOnActivation()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Cadence.Testing.Time.FakeClock(SystemClock.Instance.UtcNow);
        var kernelHandler = new StubKernelEntitlementsHandler(clock) { IsReadOnly = true };

        using var gateway = fixture.Gateway.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IClock>(clock);
                services.AddHttpClient(Cadence.Apps.Gateway.GatewayTenantEntitlementCache.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => kernelHandler);
                services.AddHttpClient(Cadence.Apps.Gateway.GatewayAuthorityFreshnessService.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => kernelHandler);
            }));

        using var client = gateway.CreateClient();
        string token = GatewayFixture.CreateToken("admin-01", ["Sponsor Admin"], tenant: "trial-tenant-77");

        // 1. Client attempts to forge X-Tenant-Read-Only: false, but gateway overwrites with signed X-Tenant-Read-Only: true.
        using (var req1 = new HttpRequestMessage(HttpMethod.Get, ProxiedPath))
        {
            req1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req1.Headers.Add(GatewayHeaders.TenantReadOnly, "false");
            using var resp1 = await client.SendAsync(req1, ct);
            resp1.StatusCode.Should().Be(HttpStatusCode.OK);
            var headers1 = new Dictionary<string, string>(
                (await resp1.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct))!,
                StringComparer.OrdinalIgnoreCase);

            headers1[GatewayHeaders.TenantReadOnly].Should().Be("true");
            headers1[GatewayHeaders.TenantProductFamilies].Should().Be("Blueprint,Capture");
            kernelHandler.EntitlementLookupCount.Should().Be(1);
            kernelHandler.LastLookupUserId.Should().Be("svc:gateway-entitlements");
            kernelHandler.LastLookupPath.Should().Be("/api/v1/kernel/entitlements/posture");

            HmacSigner.VerifyGatewaySignature(
                userId: headers1[GatewayHeaders.UserId],
                roles: headers1[GatewayHeaders.Roles],
                timestamp: headers1[GatewayHeaders.Timestamp],
                signature: headers1[GatewayHeaders.Signature],
                secret: GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret),
                tenantId: headers1[GatewayHeaders.TenantId],
                tenantReadOnly: true,
                tenantProductFamilies: headers1[GatewayHeaders.TenantProductFamilies],
                authIssuer: headers1[GatewayHeaders.AuthIssuer],
                authTime: headers1[GatewayHeaders.AuthTime],
                authAmr: headers1[GatewayHeaders.AuthAmr],
                authorityCheckedAt: headers1.GetValueOrDefault(GatewayHeaders.AuthorityCheckedAt)).Should().BeTrue();
        }

        // 2. Within the 30-second TTL, flip upstream IsReadOnly -> false; gateway serves cached value without re-querying.
        kernelHandler.IsReadOnly = false;
        clock.Advance(TimeSpan.FromSeconds(20));

        using (var reqCached = new HttpRequestMessage(HttpMethod.Get, ProxiedPath))
        {
            reqCached.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var respCached = await client.SendAsync(reqCached, ct);
            respCached.StatusCode.Should().Be(HttpStatusCode.OK);
            var headersCached = new Dictionary<string, string>(
                (await respCached.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct))!,
                StringComparer.OrdinalIgnoreCase);

            headersCached[GatewayHeaders.TenantReadOnly].Should().Be("true", "30-second entitlement cache entry is still fresh at +20s");
            kernelHandler.EntitlementLookupCount.Should().Be(1);
        }

        // 3. Advancing past the 30-second TTL (+15s => +35s total) expires the cache entry and refreshes from kernel.
        clock.Advance(TimeSpan.FromSeconds(15));
        using (var reqRefreshed = new HttpRequestMessage(HttpMethod.Get, ProxiedPath))
        {
            reqRefreshed.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var respRefreshed = await client.SendAsync(reqRefreshed, ct);
            respRefreshed.StatusCode.Should().Be(HttpStatusCode.OK);
            var headersRefreshed = new Dictionary<string, string>(
                (await respRefreshed.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct))!,
                StringComparer.OrdinalIgnoreCase);

            headersRefreshed[GatewayHeaders.TenantReadOnly].Should().Be("false");
            HmacSigner.VerifyGatewaySignature(
                userId: headersRefreshed[GatewayHeaders.UserId],
                roles: headersRefreshed[GatewayHeaders.Roles],
                timestamp: headersRefreshed[GatewayHeaders.Timestamp],
                signature: headersRefreshed[GatewayHeaders.Signature],
                secret: GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret),
                tenantId: headersRefreshed[GatewayHeaders.TenantId],
                tenantReadOnly: false,
                tenantProductFamilies: headersRefreshed[GatewayHeaders.TenantProductFamilies],
                authIssuer: headersRefreshed[GatewayHeaders.AuthIssuer],
                authTime: headersRefreshed[GatewayHeaders.AuthTime],
                authAmr: headersRefreshed[GatewayHeaders.AuthAmr],
                authorityCheckedAt: headersRefreshed.GetValueOrDefault(GatewayHeaders.AuthorityCheckedAt)).Should().BeTrue();
            kernelHandler.EntitlementLookupCount.Should().Be(2);
        }

        // 4. Seed read-only = true into cache, then POST /api/v1/kernel/entitlements/activate -> immediate eviction without waiting 30s!
        kernelHandler.IsReadOnly = true;
        clock.Advance(TimeSpan.FromSeconds(31));
        using (var primeReq = new HttpRequestMessage(HttpMethod.Get, ProxiedPath))
        {
            primeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var primeResp = await client.SendAsync(primeReq, ct);
            primeResp.StatusCode.Should().Be(HttpStatusCode.OK);
            kernelHandler.EntitlementLookupCount.Should().Be(3);
        }

        kernelHandler.IsReadOnly = false;
        using (var activateReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/kernel/entitlements/activate")
        {
            Content = JsonContent.Create(new { tier = "Select" }),
        })
        {
            activateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var activateResp = await client.SendAsync(activateReq, ct);
            activateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Immediately (0s elapsed) the next proxied call re-queries kernel entitlements and sees TenantReadOnly == false!
        using var postActivateReq = new HttpRequestMessage(HttpMethod.Get, ProxiedPath);
        postActivateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var postActivateResp = await client.SendAsync(postActivateReq, ct);
        postActivateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var headersAfterActivate = new Dictionary<string, string>(
            (await postActivateResp.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct))!,
            StringComparer.OrdinalIgnoreCase);

        headersAfterActivate[GatewayHeaders.TenantReadOnly].Should().Be("false");
        kernelHandler.EntitlementLookupCount.Should().Be(4);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{\"title\":\"Error\"}")]
    [InlineData(HttpStatusCode.Forbidden, "{\"code\":\"K.Authorization.Denied\"}")]
    [InlineData(HttpStatusCode.OK, "{malformed-json")]
    public async Task ProxiedRoute_FailsClosedWith503_WhenKernelPostureEndpointIsUnavailableOrMalformed(
        HttpStatusCode upstreamStatus,
        string upstreamBody)
    {
        var ct = TestContext.Current.CancellationToken;
        var failingHandler = new StubKernelEntitlementsHandler
        {
            OverrideStatus = upstreamStatus,
            OverrideBody = upstreamBody,
        };

        using var gateway = fixture.Gateway.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient(Cadence.Apps.Gateway.GatewayTenantEntitlementCache.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => failingHandler);
            }));

        using var client = gateway.CreateClient();
        string token = GatewayFixture.CreateToken("cra-01", ["CRA"], tenant: $"fail-closed-{upstreamStatus}");
        using var req = new HttpRequestMessage(HttpMethod.Post, ProxiedPath)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);

        resp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
        body.Should().Contain("K.Commercial.EntitlementPostureUnavailable");
    }

    private sealed class StubKernelEntitlementsHandler(IClock? clock = null) : HttpMessageHandler
    {
        public bool IsReadOnly { get; set; }

        public HttpStatusCode? OverrideStatus { get; set; }

        public string? OverrideBody { get; set; }

        public int EntitlementLookupCount { get; private set; }

        public string? LastLookupUserId { get; private set; }

        public string? LastLookupPath { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            System.Threading.CancellationToken cancellationToken)
        {
            string path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/authority/freshness", StringComparison.OrdinalIgnoreCase))
            {
                DateTimeOffset now = (clock ?? SystemClock.Instance).UtcNow;
                string payload = System.Text.Json.JsonSerializer.Serialize(new
                {
                    actor_id = "actor",
                    tenant_id = "tenant",
                    has_active_grant = true,
                    active_grant_count = 1,
                    active_grant_refs = new[] { "grant:1@v1" },
                    evaluated_at = now,
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                });
            }

            if (path.EndsWith("/authority/sessions/activity", StringComparison.OrdinalIgnoreCase))
            {
                if (request.Method == HttpMethod.Get)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"session_key":"k","last_activity_at":null}""", Encoding.UTF8, "application/json"),
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }

            if (path.EndsWith("/authority/sessions/activity/clear", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }

            EntitlementLookupCount++;
            LastLookupPath = request.RequestUri?.AbsolutePath;
            LastLookupUserId = request.Headers.TryGetValues(GatewayHeaders.UserId, out var values) ? values.FirstOrDefault() : null;

            if (OverrideStatus.HasValue)
            {
                return Task.FromResult(new HttpResponseMessage(OverrideStatus.Value)
                {
                    Content = new StringContent(OverrideBody ?? string.Empty, Encoding.UTF8, "application/json"),
                });
            }

            string readOnlyLiteral = IsReadOnly ? "true" : "false";
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    $$"""{"is_read_only":{{readOnlyLiteral}},"product_families":["Blueprint","Capture"]}""",
                    Encoding.UTF8,
                    "application/json"),
            };
            return Task.FromResult(response);
        }
    }

    /// <summary>
    /// The gateway under test plus a real Kestrel downstream that answers every request with the headers it
    /// received, standing in for the execution service.
    /// </summary>
    public sealed class GatewayFixture : IAsyncLifetime
    {
        public const string Issuer = "https://keycloak.test/realms/cadence";

        public static readonly SymmetricSecurityKey SigningKey =
            new(Encoding.UTF8.GetBytes("cadence-gateway-test-token-signing-key-0123456789")) { KeyId = "trusted" };

        private WebApplication? _downstream;

        public WebApplicationFactory<Cadence.Apps.Gateway.Program> Gateway { get; private set; } = null!;

        public static string CreateToken(string subject, IReadOnlyList<string> roles, SecurityKey? key = null, string? tenant = null)
        {
            var now = SystemClock.Instance.UtcNow;
            var claims = new Dictionary<string, object>
            {
                ["realm_access"] = new Dictionary<string, object> { ["roles"] = roles },
            };
            if (Cadence.Apps.Gateway.GatewaySessionPolicyMiddleware.IsPrivilegedRoleSet(roles))
            {
                claims["auth_time"] = now.ToUnixTimeSeconds();
                claims["amr"] = new[] { "pwd", "mfa" };
            }
            if (tenant is not null)
            {
                claims["tenant_id"] = tenant;
            }

            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer,
                Subject = new ClaimsIdentity([new Claim("sub", subject)]),
                Claims = claims,
                Expires = now.UtcDateTime.AddMinutes(5),
                SigningCredentials = new SigningCredentials(key ?? SigningKey, SecurityAlgorithms.HmacSha256),
            });
        }

        public async ValueTask InitializeAsync()
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            _downstream = builder.Build();
            _downstream.MapGet("/api/v1/kernel/entitlements/posture", () =>
                Results.Content(
                    """{"is_read_only":false,"product_families":["Blueprint","Capture","Orbit","Engage","Allocate","Vigil","Lens","Assure"]}""",
                    "application/json"));
            _downstream.MapGet("/api/v1/kernel/authority/freshness", () =>
                Results.Json(new
                {
                    actor_id = "actor",
                    tenant_id = "tenant",
                    has_active_grant = true,
                    active_grant_count = 1,
                    active_grant_refs = new[] { "grant:1@v1" },
                    evaluated_at = SystemClock.Instance.UtcNow,
                }));
            _downstream.MapGet("/api/v1/kernel/authority/sessions/activity", (string session_key) =>
                Results.Json(new { session_key, last_activity_at = (DateTimeOffset?)null }));
            _downstream.MapPost("/api/v1/kernel/authority/sessions/activity", () => Results.NoContent());
            _downstream.MapPost("/api/v1/kernel/authority/sessions/activity/clear", () => Results.NoContent());
            _downstream.Map("/{**path}", (HttpContext context) =>
                TypedResults.Ok(context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString())));
            await _downstream.StartAsync();
            string downstreamUrl = _downstream.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.First();

            Gateway = new WebApplicationFactory<Cadence.Apps.Gateway.Program>().WithWebHostBuilder(host => host
                .UseSetting("OIDC_AUTHORITY", Issuer)
                .UseSetting("PLATFORM_HOST_SERVICE_URL", downstreamUrl)
                .UseSetting("KERNEL_SERVICE_URL", downstreamUrl)
                .UseTestGatewaySecret()
                .ConfigureTestServices(services =>
                    services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                    {
                        // Validate against a local key instead of fetching Keycloak's discovery document.
                        var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                        configuration.SigningKeys.Add(SigningKey);
                        options.Configuration = configuration;
                        options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                    })));
        }

        public async ValueTask DisposeAsync()
        {
            await Gateway.DisposeAsync();
            if (_downstream is not null)
            {
                await _downstream.DisposeAsync();
            }
        }
    }
}
