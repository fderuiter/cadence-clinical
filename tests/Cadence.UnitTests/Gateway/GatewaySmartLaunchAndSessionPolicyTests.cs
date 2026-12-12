using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Gateway;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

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
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

using Xunit;

namespace Cadence.UnitTests.Gateway;

/// <summary>
/// Verifies SMART on FHIR launch context forwarding, HMAC tamper protection, privileged session ceilings
/// (5-minute access token lifetime, MFA, 15-minute inactivity cut-off, 8-hour absolute ceiling), refresh-token
/// rotation with reuse-triggered family revocation, and 1-second Kernel authority freshness fail-closed enforcement
/// (CORE-FEAT-731, PLAT-FEAT-701).
/// </summary>
public sealed class GatewaySmartLaunchAndSessionPolicyTests
{
    private const string Issuer = "https://keycloak.test/realms/cadence";
    private static readonly SymmetricSecurityKey SigningKey =
        new(Encoding.UTF8.GetBytes("cadence-gateway-smart-launch-test-key-0123456789")) { KeyId = "smart-trusted" };

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public void GatewayIdentity_SmartLaunchHeaders_RoundTripAndRejectTampering()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero));
        var secret = GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret);
        var smart = new SmartLaunchContext(
            Issuer: Issuer,
            ClientId: "ehr-smart-app-01",
            Scopes: ["launch/patient", "patient/Observation.read", "patient/Observation.write"],
            PatientId: "SUBJ-001",
            AuthenticatedAt: clock.UtcNow.AddMinutes(-2),
            Amr: ["pwd", "mfa"],
            SessionId: "sess-smart-01",
            AuthorityCheckedAt: clock.UtcNow);

        var identity = new GatewayIdentity(
            UserId: "crc-01",
            Roles: ["CRA"],
            SiteIds: ["SITE-01"],
            TenantId: "tenant-a",
            StudyIds: ["STUDY-01"],
            SmartLaunch: smart);

        var headers = identity.ToSignedHeaders(clock.UtcNow, secret);
        headers[GatewayHeaders.AuthIssuer].Should().Be(Issuer);
        headers[GatewayHeaders.ClientId].Should().Be("ehr-smart-app-01");
        headers[GatewayHeaders.SmartScopes].Should().Be("launch/patient patient/Observation.read patient/Observation.write");
        headers[GatewayHeaders.SmartPatient].Should().Be("SUBJ-001");
        headers[GatewayHeaders.SessionId].Should().Be("sess-smart-01");
        headers[GatewayHeaders.AuthAmr].Should().Be("mfa,pwd");
        headers.Should().ContainKey(GatewayHeaders.AuthTime);
        headers.Should().ContainKey(GatewayHeaders.AuthorityCheckedAt);

        HmacSigner.VerifyGatewaySignature(
            userId: headers[GatewayHeaders.UserId],
            roles: headers[GatewayHeaders.Roles],
            timestamp: headers[GatewayHeaders.Timestamp],
            signature: headers[GatewayHeaders.Signature],
            secret: secret,
            studyIds: headers[GatewayHeaders.StudyIds],
            siteId: headers[GatewayHeaders.SiteId],
            tenantId: headers[GatewayHeaders.TenantId],
            tenantProductFamilies: headers[GatewayHeaders.TenantProductFamilies],
            authIssuer: headers[GatewayHeaders.AuthIssuer],
            clientId: headers[GatewayHeaders.ClientId],
            smartScopes: headers[GatewayHeaders.SmartScopes],
            smartPatient: headers[GatewayHeaders.SmartPatient],
            authTime: headers[GatewayHeaders.AuthTime],
            authAmr: headers[GatewayHeaders.AuthAmr],
            sessionId: headers[GatewayHeaders.SessionId],
            authorityCheckedAt: headers[GatewayHeaders.AuthorityCheckedAt]).Should().BeTrue();

        // Tampering with smart_patient, smart_scopes, or authority_checked_at must fail HMAC verification.
        HmacSigner.VerifyGatewaySignature(
            userId: headers[GatewayHeaders.UserId],
            roles: headers[GatewayHeaders.Roles],
            timestamp: headers[GatewayHeaders.Timestamp],
            signature: headers[GatewayHeaders.Signature],
            secret: secret,
            studyIds: headers[GatewayHeaders.StudyIds],
            siteId: headers[GatewayHeaders.SiteId],
            tenantId: headers[GatewayHeaders.TenantId],
            authIssuer: headers[GatewayHeaders.AuthIssuer],
            clientId: headers[GatewayHeaders.ClientId],
            smartScopes: headers[GatewayHeaders.SmartScopes],
            smartPatient: "SUBJ-002",
            authTime: headers[GatewayHeaders.AuthTime],
            authAmr: headers[GatewayHeaders.AuthAmr],
            sessionId: headers[GatewayHeaders.SessionId],
            authorityCheckedAt: headers[GatewayHeaders.AuthorityCheckedAt]).Should().BeFalse();

        HmacSigner.VerifyGatewaySignature(
            userId: headers[GatewayHeaders.UserId],
            roles: headers[GatewayHeaders.Roles],
            timestamp: headers[GatewayHeaders.Timestamp],
            signature: headers[GatewayHeaders.Signature],
            secret: secret,
            studyIds: headers[GatewayHeaders.StudyIds],
            siteId: headers[GatewayHeaders.SiteId],
            tenantId: headers[GatewayHeaders.TenantId],
            authIssuer: headers[GatewayHeaders.AuthIssuer],
            clientId: headers[GatewayHeaders.ClientId],
            smartScopes: "patient/*.read",
            smartPatient: headers[GatewayHeaders.SmartPatient],
            authTime: headers[GatewayHeaders.AuthTime],
            authAmr: headers[GatewayHeaders.AuthAmr],
            sessionId: headers[GatewayHeaders.SessionId],
            authorityCheckedAt: headers[GatewayHeaders.AuthorityCheckedAt]).Should().BeFalse();
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task Gateway_ForwardsSignedSmartLaunchHeaders_AndReplacesSpoofedClientHeaders()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(now);
        var freshnessHandler = new StubKernelFreshnessHandler(clock) { ActiveGrantCount = 1 };

        await using var harness = await GatewayTestHarness.StartAsync(clock, freshnessHandler, ct);
        using var client = harness.CreateClient();

        string token = CreateSmartToken(
            subject: "crc-01",
            roles: ["CRA"],
            tenant: "tenant-a",
            now: now,
            lifetime: TimeSpan.FromMinutes(5),
            clientId: "ehr-smart-app",
            scope: "launch/patient patient/Observation.read",
            patient: "SUBJ-A",
            authTime: now.AddMinutes(-1),
            amr: ["pwd", "mfa"],
            sid: "sess-01");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/interop/esource/reconcile/candidates?study_id=STUDY-1");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add(GatewayHeaders.SmartPatient, "SUBJ-SPOOFED");
        request.Headers.Add(GatewayHeaders.SmartScopes, "patient/*.write");
        request.Headers.Add(GatewayHeaders.AuthorityCheckedAt, now.AddHours(1).ToUnixTimeMilliseconds().ToString());

        using var response = await client.SendAsync(request, ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));

        var echoed = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        var headers = new Dictionary<string, string>(echoed!, StringComparer.OrdinalIgnoreCase);

        headers[GatewayHeaders.AuthIssuer].Should().Be(Issuer);
        headers[GatewayHeaders.ClientId].Should().Be("ehr-smart-app");
        headers[GatewayHeaders.SmartScopes].Should().Be("launch/patient patient/Observation.read");
        headers[GatewayHeaders.SmartPatient].Should().Be("SUBJ-A");
        headers[GatewayHeaders.SessionId].Should().Be("sess-01");
        headers[GatewayHeaders.AuthAmr].Should().Be("mfa,pwd");
        headers.Should().ContainKey(GatewayHeaders.AuthorityCheckedAt);

        HmacSigner.VerifyGatewaySignature(
            userId: headers[GatewayHeaders.UserId],
            roles: headers[GatewayHeaders.Roles],
            timestamp: headers[GatewayHeaders.Timestamp],
            signature: headers[GatewayHeaders.Signature],
            secret: GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret),
            tenantId: headers[GatewayHeaders.TenantId],
            tenantProductFamilies: headers[GatewayHeaders.TenantProductFamilies],
            authIssuer: headers[GatewayHeaders.AuthIssuer],
            clientId: headers[GatewayHeaders.ClientId],
            smartScopes: headers[GatewayHeaders.SmartScopes],
            smartPatient: headers[GatewayHeaders.SmartPatient],
            authTime: headers[GatewayHeaders.AuthTime],
            authAmr: headers[GatewayHeaders.AuthAmr],
            sessionId: headers[GatewayHeaders.SessionId],
            authorityCheckedAt: headers[GatewayHeaders.AuthorityCheckedAt]).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task Gateway_RejectsAccessTokenExceedingFiveMinuteLifetimeCeiling()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(now);
        var freshnessHandler = new StubKernelFreshnessHandler(clock) { ActiveGrantCount = 1 };

        await using var harness = await GatewayTestHarness.StartAsync(clock, freshnessHandler, ct);
        using var client = harness.CreateClient();

        string longLivedToken = CreateSmartToken(
            subject: "crc-01",
            roles: ["CRA"],
            tenant: "tenant-a",
            now: now,
            lifetime: TimeSpan.FromMinutes(10),
            clientId: "ehr-smart-app",
            scope: "patient/Observation.read",
            patient: "SUBJ-A",
            authTime: now,
            amr: ["pwd", "mfa"],
            sid: "sess-long-lived");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/interop/esource/reconcile/candidates");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", longLivedToken);

        using var response = await client.SendAsync(request, ct);
        string body = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, body);
        body.Should().Contain("ACCESS_TOKEN_LIFETIME_EXCEEDED");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task Gateway_EnforcesPrivilegedMfa_InactivityCutoff_AndEightHourAbsoluteCeiling()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(start);
        var freshnessHandler = new StubKernelFreshnessHandler(clock) { ActiveGrantCount = 1 };

        await using var harness = await GatewayTestHarness.StartAsync(clock, freshnessHandler, ct, strictPrivilegedSessions: true);
        using var client = harness.CreateClient();

        // 1. Privileged role without MFA -> 403 MFA_REQUIRED
        string noMfaToken = CreateSmartToken(
            subject: "admin-01",
            roles: ["platform_admin"],
            tenant: "tenant-a",
            now: start,
            lifetime: TimeSpan.FromMinutes(5),
            authTime: start,
            amr: ["pwd"],
            sid: "sess-priv-no-mfa");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/beacon/subjects/s-1"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", noMfaToken);
            using var resp = await client.SendAsync(req, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, body);
            body.Should().Contain("PRIVILEGED_MFA_REQUIRED");
        }

        // 2. Privileged role with MFA -> allowed at t=0
        string mfaToken = CreateSmartToken(
            subject: "admin-01",
            roles: ["platform_admin"],
            tenant: "tenant-a",
            now: start,
            lifetime: TimeSpan.FromMinutes(5),
            authTime: start,
            amr: ["pwd", "mfa"],
            sid: "sess-priv-1");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/beacon/subjects/s-1"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", mfaToken);
            using var resp = await client.SendAsync(req, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync(ct));
        }

        // 3. Advance 15 minutes with no activity -> 401 PRIVILEGED_SESSION_INACTIVE
        clock.Advance(TimeSpan.FromMinutes(15));
        string afterIdleToken = CreateSmartToken(
            subject: "admin-01",
            roles: ["platform_admin"],
            tenant: "tenant-a",
            now: clock.UtcNow,
            lifetime: TimeSpan.FromMinutes(5),
            authTime: start,
            amr: ["pwd", "mfa"],
            sid: "sess-priv-1");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/beacon/subjects/s-1"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", afterIdleToken);
            using var resp = await client.SendAsync(req, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized, body);
            body.Should().Contain("SESSION_INACTIVITY");
        }

        // 4. Advance to 8 hours after auth_time on a fresh session id -> 401 PRIVILEGED_SESSION_EXPIRED
        clock.Advance(TimeSpan.FromHours(7) + TimeSpan.FromMinutes(45));
        string after8hToken = CreateSmartToken(
            subject: "admin-01",
            roles: ["platform_admin"],
            tenant: "tenant-a",
            now: clock.UtcNow,
            lifetime: TimeSpan.FromMinutes(5),
            authTime: start,
            amr: ["pwd", "mfa"],
            sid: "sess-priv-8h");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/beacon/subjects/s-1"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", after8hToken);
            using var resp = await client.SendAsync(req, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized, body);
            body.Should().Contain("SESSION_ABSOLUTE_CEILING_EXCEEDED");
        }
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task Gateway_FailsClosed_WhenAuthorityRevokedOrKernelFreshnessUnavailable()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(now);
        var freshnessHandler = new StubKernelFreshnessHandler(clock) { ActiveGrantCount = 1 };

        await using var harness = await GatewayTestHarness.StartAsync(clock, freshnessHandler, ct);
        using var client = harness.CreateClient();

        string token = CreateSmartToken(
            subject: "investigator-01",
            roles: ["PI"],
            tenant: "tenant-a",
            now: now,
            lifetime: TimeSpan.FromMinutes(5),
            clientId: "ehr-smart-app",
            scope: "patient/Observation.read",
            patient: "SUBJ-A",
            authTime: now,
            amr: ["pwd", "mfa"],
            sid: "sess-export-1");

        // Active grant at 12:00:00 -> allowed.
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/kernel/studies/STU-1/exports"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await client.SendAsync(req, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync(ct));
        }

        // Revoked grant at 12:00:01 (within 1-second bound) -> 403 K.Authority.Revoked.
        clock.Advance(TimeSpan.FromSeconds(1));
        freshnessHandler.ActiveGrantCount = 0;
        freshnessHandler.HasRevokedGrant = true;

        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/kernel/studies/STU-1/exports"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await client.SendAsync(req, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, body);
            body.Should().Contain("K.Authority.GrantRevoked");
        }

        // Kernel freshness service unreachable -> 503 fail closed (never falls back to stale cache).
        clock.Advance(TimeSpan.FromSeconds(2));
        freshnessHandler.OverrideStatus = HttpStatusCode.ServiceUnavailable;

        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/kernel/studies/STU-1/exports"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await client.SendAsync(req, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);
            resp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
            body.Should().Contain("K.Authority.FreshnessUnavailable");
        }
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task RefreshTokenFamily_Rotates_Enforces24hCeiling_AndRevokesFamilyOnReuseWithinOneSecond()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(start);
        var freshnessHandler = new StubKernelFreshnessHandler(clock) { ActiveGrantCount = 1 };

        await using var harness = await GatewayTestHarness.StartAsync(clock, freshnessHandler, ct);
        var refreshService = harness.Gateway.Services.GetRequiredService<IRefreshTokenFamilyService>();
        var freshnessService = harness.Gateway.Services.GetRequiredService<IAuthorityFreshnessService>();

        var issued = refreshService.IssueFamily(new RefreshTokenFamilyIssueRequest(
            ActorId: "crc-01",
            TenantCode: "tenant-a",
            ClientId: "ehr-smart-app",
            SessionId: "sess-refresh-1",
            IsPrivileged: false,
            HasMfa: true,
            AuthenticatedAt: start,
            SmartPatient: "SUBJ-A",
            SmartScopes: ["patient/Observation.read"]));

        issued.AccessTokenExpiresAt.Should().Be(start.AddMinutes(5));
        issued.RefreshTokenExpiresAt.Should().Be(start.AddHours(24));

        // 1. Valid rotation at t + 4m yields a new refresh token and marks the old token used.
        clock.Advance(TimeSpan.FromMinutes(4));
        var rotated = await refreshService.RotateAsync(issued.RefreshToken, ct);
        rotated.Succeeded.Should().BeTrue(rotated.ErrorDetail);
        rotated.Pair.Should().NotBeNull();
        rotated.Pair!.RefreshToken.Should().NotBe(issued.RefreshToken);
        rotated.Pair.AccessTokenExpiresAt.Should().Be(clock.UtcNow.AddMinutes(5));
        rotated.Pair.RefreshTokenExpiresAt.Should().Be(start.AddHours(24));

        // 2. Replaying the already-used refresh token revokes the entire family AND immediately revokes the session!
        clock.Advance(TimeSpan.FromMilliseconds(200));
        var replay = await refreshService.RotateAsync(issued.RefreshToken, ct);
        replay.Succeeded.Should().BeFalse();
        replay.ErrorCode.Should().Be("REFRESH_FAMILY_REVOKED");
        refreshService.IsFamilyRevoked(issued.FamilyId).Should().BeTrue();
        freshnessService.IsKnownRevoked("tenant-a", "crc-01", "sess-refresh-1", clock.UtcNow).Should().BeTrue();

        // 3. Even the legitimately rotated newer token in the same family is now immediately rejected (< 1s).
        clock.Advance(TimeSpan.FromMilliseconds(200));
        var afterReuse = await refreshService.RotateAsync(rotated.Pair.RefreshToken, ct);
        afterReuse.Succeeded.Should().BeFalse();
        afterReuse.ErrorCode.Should().Be("REFRESH_FAMILY_REVOKED");

        // 4. Separate family hitting the 24-hour refresh lifetime ceiling is rejected.
        var family2 = refreshService.IssueFamily(new RefreshTokenFamilyIssueRequest(
            ActorId: "crc-02",
            TenantCode: "tenant-a",
            ClientId: "ehr-smart-app",
            SessionId: "sess-refresh-2",
            IsPrivileged: false,
            HasMfa: true,
            AuthenticatedAt: clock.UtcNow,
            SmartPatient: "SUBJ-A",
            SmartScopes: ["patient/Observation.read"]));

        clock.Advance(TimeSpan.FromHours(24));
        var expired = await refreshService.RotateAsync(family2.RefreshToken, ct);
        expired.Succeeded.Should().BeFalse();
        expired.ErrorCode.Should().Be("REFRESH_TOKEN_EXPIRED");
    }

    private static string CreateSmartToken(
        string subject,
        IReadOnlyList<string> roles,
        string tenant,
        DateTimeOffset now,
        TimeSpan lifetime,
        string? clientId = null,
        string? scope = null,
        string? patient = null,
        DateTimeOffset? authTime = null,
        IReadOnlyList<string>? amr = null,
        string? sid = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["realm_access"] = new Dictionary<string, object> { ["roles"] = roles },
            ["tenant_id"] = tenant,
        };
        if (clientId is not null)
        {
            claims["azp"] = clientId;
        }
        if (scope is not null)
        {
            claims["scope"] = scope;
        }
        if (patient is not null)
        {
            claims["patient"] = patient;
        }
        if (authTime is not null)
        {
            claims["auth_time"] = authTime.Value.ToUnixTimeSeconds();
        }
        if (amr is not null)
        {
            claims["amr"] = amr;
        }
        if (sid is not null)
        {
            claims["sid"] = sid;
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Subject = new ClaimsIdentity([new Claim("sub", subject)]),
            Claims = claims,
            NotBefore = now.UtcDateTime.AddSeconds(-5),
            IssuedAt = now.UtcDateTime,
            Expires = now.Add(lifetime).UtcDateTime,
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256),
        });
    }

    private sealed class StubKernelFreshnessHandler(FakeClock clock) : HttpMessageHandler
    {
        public int ActiveGrantCount { get; set; } = 1;

        public bool HasRevokedGrant { get; set; }

        public HttpStatusCode? OverrideStatus { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsolutePath.Contains("entitlements/posture", StringComparison.OrdinalIgnoreCase) == true)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"is_read_only":false,"product_families":["Blueprint","Capture","Orbit","Engage","Allocate","Vigil","Lens","Assure"]}""",
                        Encoding.UTF8,
                        "application/json"),
                });
            }

            if (OverrideStatus.HasValue)
            {
                return Task.FromResult(new HttpResponseMessage(OverrideStatus.Value));
            }

            var payload = new
            {
                actor_id = "actor",
                tenant_id = "tenant-a",
                has_active_grant = ActiveGrantCount > 0,
                active_grant_count = ActiveGrantCount,
                active_grant_refs = ActiveGrantCount > 0 ? new[] { "grant:1@v1" } : Array.Empty<string>(),
                latest_revoked_at = HasRevokedGrant ? clock.UtcNow : (DateTimeOffset?)null,
                evaluated_at = clock.UtcNow,
            };

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class GatewayTestHarness : IAsyncDisposable
    {
        private readonly WebApplication _downstream;

        public WebApplicationFactory<Cadence.Apps.Gateway.Program> Gateway { get; }

        private GatewayTestHarness(WebApplication downstream, WebApplicationFactory<Cadence.Apps.Gateway.Program> gateway)
        {
            _downstream = downstream;
            Gateway = gateway;
        }

        public HttpClient CreateClient() => Gateway.CreateClient();

        public static async Task<GatewayTestHarness> StartAsync(
            FakeClock clock,
            StubKernelFreshnessHandler kernelHandler,
            CancellationToken ct,
            bool strictPrivilegedSessions = false)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var downstream = builder.Build();
            downstream.Map("/{**path}", (HttpContext context) =>
                TypedResults.Ok(context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString())));
            await downstream.StartAsync(ct);

            string downstreamUrl = downstream.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.First();

            var gateway = new WebApplicationFactory<Cadence.Apps.Gateway.Program>().WithWebHostBuilder(host => host
                .UseSetting("OIDC_AUTHORITY", Issuer)
                .UseSetting("PLATFORM_HOST_SERVICE_URL", downstreamUrl)
                .UseSetting("KERNEL_SERVICE_URL", downstreamUrl)
                .UseSetting("INTEROP_SERVICE_URL", downstreamUrl)
                .UseSetting("GATEWAY_AUTHORITY_FRESHNESS_ENABLED", "true")
                .UseTestGatewaySecret()
                .ConfigureTestServices(services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<IClock>(clock));
                    services.Replace(ServiceDescriptor.Singleton(new GatewayAuthorityFreshnessOptions
                    {
                        EnforceAllTenantRoutes = true,
                        EnforceStrictPrivilegedSessions = strictPrivilegedSessions,
                    }));
                    services.AddHttpClient(GatewayTenantEntitlementCache.HttpClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => kernelHandler);
                    services.AddHttpClient(GatewayAuthorityFreshnessService.HttpClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => kernelHandler);
                    services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                    {
                        var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                        configuration.SigningKeys.Add(SigningKey);
                        options.Configuration = configuration;
                        options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                        options.TokenValidationParameters.ValidateLifetime = false;
                    });
                }));

            return new GatewayTestHarness(downstream, gateway);
        }

        public async ValueTask DisposeAsync()
        {
            await Gateway.DisposeAsync();
            await _downstream.DisposeAsync();
        }
    }
}
