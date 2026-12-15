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

        var issued = await refreshService.IssueFamilyAsync(new RefreshTokenFamilyIssueRequest(
            ActorId: "crc-01",
            TenantCode: "tenant-a",
            ClientId: "ehr-smart-app",
            SessionId: "sess-refresh-1",
            IsPrivileged: false,
            HasMfa: true,
            AuthenticatedAt: start,
            SmartPatient: "SUBJ-A",
            SmartScopes: ["patient/Observation.read"]), ct);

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
        (await refreshService.IsFamilyRevokedAsync(issued.FamilyId, ct)).Should().BeTrue();
        freshnessService.IsKnownRevoked("tenant-a", "crc-01", "sess-refresh-1", clock.UtcNow).Should().BeTrue();

        // 3. Even the legitimately rotated newer token in the same family is now immediately rejected (< 1s).
        clock.Advance(TimeSpan.FromMilliseconds(200));
        var afterReuse = await refreshService.RotateAsync(rotated.Pair.RefreshToken, ct);
        afterReuse.Succeeded.Should().BeFalse();
        afterReuse.ErrorCode.Should().Be("REFRESH_FAMILY_REVOKED");

        // 4. Separate family hitting the 24-hour refresh lifetime ceiling is rejected.
        var family2 = await refreshService.IssueFamilyAsync(new RefreshTokenFamilyIssueRequest(
            ActorId: "crc-02",
            TenantCode: "tenant-a",
            ClientId: "ehr-smart-app",
            SessionId: "sess-refresh-2",
            IsPrivileged: false,
            HasMfa: true,
            AuthenticatedAt: clock.UtcNow,
            SmartPatient: "SUBJ-A",
            SmartScopes: ["patient/Observation.read"]), ct);

        clock.Advance(TimeSpan.FromHours(24));
        var expired = await refreshService.RotateAsync(family2.RefreshToken, ct);
        expired.Succeeded.Should().BeFalse();
        expired.ErrorCode.Should().Be("REFRESH_TOKEN_EXPIRED");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task Revocation_IsSessionScopedForFamilyRevoke_AndAuthTimeBoundedForActorRevoke()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(start);
        var freshnessHandler = new StubKernelFreshnessHandler(clock) { ActiveGrantCount = 1 };

        await using var harness = await GatewayTestHarness.StartAsync(clock, freshnessHandler, ct);
        var refreshService = harness.Gateway.Services.GetRequiredService<IRefreshTokenFamilyService>();
        var freshnessService = harness.Gateway.Services.GetRequiredService<IAuthorityFreshnessService>();

        var fam1 = await refreshService.IssueFamilyAsync(new RefreshTokenFamilyIssueRequest(
            ActorId: "crc-multi",
            TenantCode: "tenant-a",
            ClientId: "ehr-app",
            SessionId: "sess-1",
            IsPrivileged: false,
            HasMfa: true,
            AuthenticatedAt: start), ct);

        var fam2 = await refreshService.IssueFamilyAsync(new RefreshTokenFamilyIssueRequest(
            ActorId: "crc-multi",
            TenantCode: "tenant-a",
            ClientId: "ehr-app",
            SessionId: "sess-2",
            IsPrivileged: false,
            HasMfa: true,
            AuthenticatedAt: start), ct);

        // Revoking fam1 revokes sess-1 ONLY; sess-2 and fresh logins for crc-multi remain active.
        (await refreshService.RevokeFamilyAsync(fam1.FamilyId, "USER_LOGOUT", ct)).Should().BeTrue();
        freshnessService.IsKnownRevoked("tenant-a", "crc-multi", "sess-1", clock.UtcNow, start).Should().BeTrue();
        freshnessService.IsKnownRevoked("tenant-a", "crc-multi", "sess-2", clock.UtcNow, start).Should().BeFalse();

        var fam2Rotated = await refreshService.RotateAsync(fam2.RefreshToken, ct);
        fam2Rotated.Succeeded.Should().BeTrue(fam2Rotated.ErrorDetail);

        // RevokeActor revokes sessions authenticated at/before RevokedAt, while allowing a fresh login after RevokedAt.
        clock.Advance(TimeSpan.FromSeconds(10));
        var revokedAt = clock.UtcNow;
        await refreshService.RevokeActorAsync("tenant-a", "crc-multi", "ADMIN_REVOKE", cancellationToken: ct);

        freshnessService.IsKnownRevoked("tenant-a", "crc-multi", "sess-2", clock.UtcNow, start).Should().BeTrue();
        freshnessService.IsKnownRevoked("tenant-a", "crc-multi", "sess-fresh-no-authtime", clock.UtcNow, null).Should().BeTrue();

        clock.Advance(TimeSpan.FromSeconds(2));
        var freshLoginAt = clock.UtcNow;
        freshLoginAt.Should().BeAfter(revokedAt);
        freshnessService.IsKnownRevoked("tenant-a", "crc-multi", "sess-fresh-after", clock.UtcNow, freshLoginAt).Should().BeFalse();
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task RevokeEndpoint_EnforcesCallerOwnership_AndRefreshEndpointIsLive()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(now);
        var freshnessHandler = new StubKernelFreshnessHandler(clock) { ActiveGrantCount = 1 };

        await using var harness = await GatewayTestHarness.StartAsync(clock, freshnessHandler, ct);
        using var client = harness.CreateClient();
        var refreshService = harness.Gateway.Services.GetRequiredService<IRefreshTokenFamilyService>();

        // 1. POST /api/v1/auth/refresh is live and rejects unknown tokens with 401 INVALID_REFRESH_TOKEN.
        using (var refreshResp = await client.PostAsJsonAsync(RefreshTokenEndpoints.RefreshPath, new { refresh_token = "any" }, ct))
        {
            string body = await refreshResp.Content.ReadAsStringAsync(ct);
            refreshResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized, body);
            body.Should().Contain("INVALID_REFRESH_TOKEN");
        }

        // 2. Issue a family owned by user-a in tenant-a and verify live rotation via POST /api/v1/auth/refresh.
        var userAFamily = await refreshService.IssueFamilyAsync(new RefreshTokenFamilyIssueRequest(
            ActorId: "user-a",
            TenantCode: "tenant-a",
            ClientId: "ehr-app",
            SessionId: "sess-user-a",
            IsPrivileged: false,
            HasMfa: true,
            AuthenticatedAt: now), ct);

        using (var liveRefreshResp = await client.PostAsJsonAsync(RefreshTokenEndpoints.RefreshPath, new { refresh_token = userAFamily.RefreshToken }, ct))
        {
            string body = await liveRefreshResp.Content.ReadAsStringAsync(ct);
            liveRefreshResp.StatusCode.Should().Be(HttpStatusCode.OK, body);
            body.Should().Contain(userAFamily.FamilyId);
        }

        // 3. user-b cannot revoke user-a's family_id (returns 404, family remains active).
        string userBToken = CreateSmartToken("user-b", ["CRA"], "tenant-a", now, TimeSpan.FromMinutes(5), authTime: now, amr: ["pwd", "mfa"], sid: "sess-user-b");
        using (var crossUserReq = new HttpRequestMessage(HttpMethod.Post, RefreshTokenEndpoints.RevokePath)
        {
            Content = JsonContent.Create(new { family_id = userAFamily.FamilyId, reason = "cross-user attempt" }),
        })
        {
            crossUserReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userBToken);
            using var crossUserResp = await client.SendAsync(crossUserReq, ct);
            crossUserResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        (await refreshService.IsFamilyRevokedAsync(userAFamily.FamilyId, ct)).Should().BeFalse();

        // 4. user-a revoking their own family_id succeeds with 204.
        string userAToken = CreateSmartToken("user-a", ["CRA"], "tenant-a", now, TimeSpan.FromMinutes(5), authTime: now, amr: ["pwd", "mfa"], sid: "sess-user-a");
        using (var ownReq = new HttpRequestMessage(HttpMethod.Post, RefreshTokenEndpoints.RevokePath)
        {
            Content = JsonContent.Create(new { family_id = userAFamily.FamilyId, reason = "logout" }),
        })
        {
            ownReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userAToken);
            using var ownResp = await client.SendAsync(ownReq, ct);
            ownResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        (await refreshService.IsFamilyRevokedAsync(userAFamily.FamilyId, ct)).Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task PrivilegedSession_WithoutSid_TracksActivityByAuthTimeAcrossRotatingJti_AndFailsClosedWithoutMfaOrAuthTime()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(start);
        var freshnessHandler = new StubKernelFreshnessHandler(clock) { ActiveGrantCount = 1 };

        // Even with strictPrivilegedSessions = false, privileged roles MUST fail closed on missing MFA or auth_time.
        await using var harness = await GatewayTestHarness.StartAsync(clock, freshnessHandler, ct, strictPrivilegedSessions: false);
        using var client = harness.CreateClient();

        // 1. Privileged role without amr/auth_time/sid -> 403 PRIVILEGED_MFA_REQUIRED (never fails open).
        string barePrivToken = CreateSmartToken("admin-bare", ["platform_admin"], "tenant-a", start, TimeSpan.FromMinutes(5));
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/beacon/subjects/s-1"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", barePrivToken);
            using var resp = await client.SendAsync(req, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("PRIVILEGED_MFA_REQUIRED");
        }

        // 2. Privileged role with MFA but missing auth_time -> 401 PRIVILEGED_AUTH_TIME_REQUIRED.
        string noAuthTimeToken = CreateSmartToken("admin-no-auth", ["platform_admin"], "tenant-a", start, TimeSpan.FromMinutes(5), amr: ["pwd", "mfa"]);
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/beacon/subjects/s-1"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", noAuthTimeToken);
            using var resp = await client.SendAsync(req, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("PRIVILEGED_AUTH_TIME_REQUIRED");
        }

        // 2b. Privileged role missing 'iat' claim -> 401 ACCESS_TOKEN_CLAIMS_REQUIRED (cannot bypass 5m lifetime check).
        var noDefaultTimesHandler = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false };
        string noIatToken = noDefaultTimesHandler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Subject = new ClaimsIdentity([new Claim("sub", "admin-no-iat")]),
            Claims = new Dictionary<string, object>
            {
                ["realm_access"] = new Dictionary<string, object> { ["roles"] = new[] { "platform_admin" } },
                ["tenant_id"] = "tenant-a",
                ["auth_time"] = start.ToUnixTimeSeconds(),
                ["amr"] = new[] { "pwd", "mfa" },
            },
            Expires = start.AddMinutes(5).UtcDateTime,
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256),
        });
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/beacon/subjects/s-1"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", noIatToken);
            using var resp = await client.SendAsync(req, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("ACCESS_TOKEN_CLAIMS_REQUIRED");
        }

        // 3. Privileged user WITHOUT sid (rotating jti every 5 minutes, same auth_time) stays active during continuous use past 15m.
        for (int minute = 0; minute <= 16; minute += 4)
        {
            clock.Set(start.AddMinutes(minute));
            string rotatingToken = CreateSmartToken(
                "admin-no-sid",
                ["platform_admin"],
                "tenant-a",
                clock.UtcNow,
                TimeSpan.FromMinutes(5),
                authTime: start,
                amr: ["pwd", "mfa"],
                sid: null,
                jti: $"jti-{minute}");
            using var writeReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/beacon/subjects/s-1");
            writeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rotatingToken);
            using var resp = await client.SendAsync(writeReq, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, $"continuous activity at t+{minute}m must not be rejected");
        }

        // 4. Going idle for 15 minutes with a new jti still triggers SESSION_INACTIVITY_TIMEOUT on a read.
        clock.Advance(TimeSpan.FromMinutes(15));
        string idleToken = CreateSmartToken(
            "admin-no-sid",
            ["platform_admin"],
            "tenant-a",
            clock.UtcNow,
            TimeSpan.FromMinutes(5),
            authTime: start,
            amr: ["pwd", "mfa"],
            sid: null,
            jti: "jti-after-idle");
        using (var readReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/beacon/subjects/s-1"))
        {
            readReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", idleToken);
            using var resp = await client.SendAsync(readReq, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized, body);
            body.Should().Contain("SESSION_INACTIVITY_TIMEOUT");
        }
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task AuthorityFreshness_Uses500msCacheTtl_ToleratesMinorClockSkew_AndForwardsStudyId()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(start);
        var freshnessHandler = new StubKernelFreshnessHandler(clock) { ActiveGrantCount = 1 };

        // 1. SmartLaunchContext.IsAuthorityFresh tolerates minor negative clock skew (<= 250ms) and rejects > 250ms future or > 1s stale.
        var ctx = new SmartLaunchContext(AuthorityCheckedAt: start);
        ctx.IsAuthorityFresh(start.AddMilliseconds(-100), TimeSpan.FromSeconds(1)).Should().BeTrue();
        ctx.IsAuthorityFresh(start.AddMilliseconds(-300), TimeSpan.FromSeconds(1)).Should().BeFalse();
        ctx.IsAuthorityFresh(start.AddMilliseconds(900), TimeSpan.FromSeconds(1)).Should().BeTrue();
        ctx.IsAuthorityFresh(start.AddMilliseconds(1001), TimeSpan.FromSeconds(1)).Should().BeFalse();

        // 2. Gateway freshness cache expires at 500ms and forwards study_id to Kernel probe.
        await using var harness = await GatewayTestHarness.StartAsync(clock, freshnessHandler, ct);
        using var client = harness.CreateClient();

        string token = CreateSmartToken(
            "investigator-01",
            ["PI"],
            "tenant-a",
            start,
            TimeSpan.FromMinutes(5),
            authTime: start,
            amr: ["pwd", "mfa"],
            sid: "sess-cache-study");

        using (var req1 = new HttpRequestMessage(HttpMethod.Get, "/api/v1/kernel/studies/STU-ALPHA/exports"))
        {
            req1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp1 = await client.SendAsync(req1, ct);
            resp1.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        freshnessHandler.FreshnessProbeCount.Should().Be(1);
        freshnessHandler.LastRequestedStudyId.Should().Be("STU-ALPHA");

        // At +400ms (< 500ms TTL): served from cache.
        clock.Advance(TimeSpan.FromMilliseconds(400));
        using (var req2 = new HttpRequestMessage(HttpMethod.Get, "/api/v1/kernel/studies/STU-ALPHA/exports"))
        {
            req2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp2 = await client.SendAsync(req2, ct);
            resp2.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        freshnessHandler.FreshnessProbeCount.Should().Be(1);

        // At +500ms (>= 500ms TTL): re-probes Kernel.
        clock.Advance(TimeSpan.FromMilliseconds(150));
        using (var req3 = new HttpRequestMessage(HttpMethod.Get, "/api/v1/kernel/studies/STU-ALPHA/exports"))
        {
            req3.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp3 = await client.SendAsync(req3, ct);
            resp3.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        freshnessHandler.FreshnessProbeCount.Should().Be(2);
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
        string? sid = null,
        string? jti = null)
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
        if (jti is not null)
        {
            claims["jti"] = jti;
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
        private readonly Dictionary<string, DateTimeOffset> _sessionActivity = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StubFamily> _families = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StubToken> _tokens = new(StringComparer.Ordinal);

        public int ActiveGrantCount { get; set; } = 1;

        public bool HasRevokedGrant { get; set; }

        public HttpStatusCode? OverrideStatus { get; set; }

        public int FreshnessProbeCount { get; private set; }

        public string? LastRequestedStudyId { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.Contains("entitlements/posture", StringComparison.OrdinalIgnoreCase))
            {
                return JsonOk("""{"is_read_only":false,"product_families":["Blueprint","Capture","Orbit","Engage","Allocate","Vigil","Lens","Assure"]}""");
            }

            if (path.EndsWith("/authority/sessions/activity", StringComparison.OrdinalIgnoreCase))
            {
                if (request.Method == HttpMethod.Get)
                {
                    var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(request.RequestUri!.Query);
                    string key = query["session_key"].ToString();
                    DateTimeOffset? last = _sessionActivity.TryGetValue(key, out var at) ? at : null;
                    return JsonOk(JsonSerializer.Serialize(new { session_key = key, last_activity_at = last }));
                }

                using var doc = await JsonDocument.ParseAsync(await request.Content!.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
                string postKey = doc.RootElement.GetProperty("session_key").GetString()!;
                DateTimeOffset actAt = doc.RootElement.GetProperty("activity_at").GetDateTimeOffset();
                _sessionActivity[postKey] = actAt;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (path.EndsWith("/authority/sessions/activity/clear", StringComparison.OrdinalIgnoreCase))
            {
                using var doc = await JsonDocument.ParseAsync(await request.Content!.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
                _sessionActivity.Remove(doc.RootElement.GetProperty("session_key").GetString()!);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (path.EndsWith("/authority/revocations", StringComparison.OrdinalIgnoreCase))
            {
                return JsonOk(JsonSerializer.Serialize(new { revocation_id = Guid.NewGuid(), audit_entry_id = Guid.NewGuid(), audit_hash = "stub", revoked_at = clock.UtcNow }));
            }

            if (path.EndsWith("/authority/refresh-families", StringComparison.OrdinalIgnoreCase) && request.Method == HttpMethod.Post)
            {
                using var doc = await JsonDocument.ParseAsync(await request.Content!.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
                var r = doc.RootElement;
                var fam = new StubFamily(
                    r.GetProperty("family_id").GetString()!,
                    r.GetProperty("actor_id").GetString()!,
                    r.GetProperty("session_id").GetString()!,
                    r.GetProperty("is_privileged").GetBoolean(),
                    r.GetProperty("has_mfa").GetBoolean(),
                    r.GetProperty("authenticated_at").GetDateTimeOffset(),
                    r.GetProperty("expires_at").GetDateTimeOffset());
                _families[fam.FamilyId] = fam;
                _tokens[r.GetProperty("initial_token_hash").GetString()!] = new StubToken(fam.FamilyId, 1, fam.ExpiresAt);
                return JsonOk(JsonSerializer.Serialize(new
                {
                    family_id = fam.FamilyId,
                    generation = 1,
                    access_token_expires_at = r.GetProperty("access_token_expires_at").GetDateTimeOffset(),
                    refresh_token_expires_at = fam.ExpiresAt,
                }));
            }

            if (path.EndsWith("/authority/refresh-families/rotate", StringComparison.OrdinalIgnoreCase))
            {
                using var doc = await JsonDocument.ParseAsync(await request.Content!.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
                string presented = doc.RootElement.GetProperty("presented_token_hash").GetString()!;
                string replacement = doc.RootElement.GetProperty("replacement_token_hash").GetString()!;
                DateTimeOffset now = doc.RootElement.TryGetProperty("now", out var n) ? n.GetDateTimeOffset() : clock.UtcNow;

                if (!_tokens.TryGetValue(presented, out var tok) || !_families.TryGetValue(tok.FamilyId, out var fam))
                {
                    return JsonOk(JsonSerializer.Serialize(new { succeeded = false, status_code = 401, error_code = "INVALID_REFRESH_TOKEN", error_detail = "Unknown token." }));
                }

                if (tok.IsConsumed || fam.IsRevoked)
                {
                    fam.IsRevoked = true;
                    return JsonOk(JsonSerializer.Serialize(new
                    {
                        succeeded = false,
                        status_code = 401,
                        error_code = "REFRESH_FAMILY_REVOKED",
                        error_detail = "Refresh reuse detected.",
                        family_id = fam.FamilyId,
                        actor_id = fam.ActorId,
                        session_id = fam.SessionId,
                    }));
                }

                if (now >= fam.ExpiresAt || now >= tok.ExpiresAt)
                {
                    return JsonOk(JsonSerializer.Serialize(new { succeeded = false, status_code = 401, error_code = "REFRESH_TOKEN_EXPIRED", error_detail = "Expired." }));
                }

                tok.IsConsumed = true;
                fam.Generation++;
                _tokens[replacement] = new StubToken(fam.FamilyId, fam.Generation, fam.ExpiresAt);
                return JsonOk(JsonSerializer.Serialize(new
                {
                    succeeded = true,
                    status_code = 200,
                    family_id = fam.FamilyId,
                    actor_id = fam.ActorId,
                    session_id = fam.SessionId,
                    generation = fam.Generation,
                    access_token_expires_at = now.AddMinutes(5),
                    refresh_token_expires_at = fam.ExpiresAt,
                }));
            }

            if (path.EndsWith("/authority/refresh-families/revoke", StringComparison.OrdinalIgnoreCase))
            {
                using var doc = await JsonDocument.ParseAsync(await request.Content!.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
                string famId = doc.RootElement.GetProperty("family_id").GetString()!;
                string? expectedActor = doc.RootElement.TryGetProperty("expected_actor_id", out var ea) && ea.ValueKind == JsonValueKind.String ? ea.GetString() : null;
                if (!_families.TryGetValue(famId, out var fam)
                    || (expectedActor is not null && !string.Equals(fam.ActorId, expectedActor, StringComparison.Ordinal)))
                {
                    return JsonOk(JsonSerializer.Serialize(new { revoked = false, revoked_family_count = 0, revoked_at = clock.UtcNow }));
                }

                fam.IsRevoked = true;
                return JsonOk(JsonSerializer.Serialize(new { revoked = true, revoked_family_count = 1, revoked_at = clock.UtcNow, actor_id = fam.ActorId, session_id = fam.SessionId }));
            }

            if (path.EndsWith("/authority/refresh-families/revoke-actor", StringComparison.OrdinalIgnoreCase))
            {
                using var doc = await JsonDocument.ParseAsync(await request.Content!.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
                string actorId = doc.RootElement.GetProperty("actor_id").GetString()!;
                int count = 0;
                foreach (var f in _families.Values.Where(x => string.Equals(x.ActorId, actorId, StringComparison.Ordinal)))
                {
                    f.IsRevoked = true;
                    count++;
                }

                return JsonOk(JsonSerializer.Serialize(new { revoked = true, revoked_family_count = count, revoked_at = clock.UtcNow }));
            }

            if (path.Contains("/authority/refresh-families/", StringComparison.OrdinalIgnoreCase) && path.EndsWith("/status", StringComparison.OrdinalIgnoreCase))
            {
                string prefix = "/api/v1/kernel/authority/refresh-families/";
                string famId = Uri.UnescapeDataString(path[prefix.Length..^"/status".Length]);
                bool isRevoked = _families.TryGetValue(famId, out var fam) && fam.IsRevoked;
                return JsonOk(JsonSerializer.Serialize(new { family_id = famId, is_revoked = isRevoked }));
            }

            FreshnessProbeCount++;
            if (request.RequestUri is not null)
            {
                var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(request.RequestUri.Query);
                LastRequestedStudyId = query.TryGetValue("study_id", out var sid) ? sid.ToString() : null;
            }

            if (OverrideStatus.HasValue)
            {
                return new HttpResponseMessage(OverrideStatus.Value);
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

            return JsonOk(JsonSerializer.Serialize(payload));
        }

        private static HttpResponseMessage JsonOk(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        private sealed class StubFamily(string familyId, string actorId, string sessionId, bool isPrivileged, bool hasMfa, DateTimeOffset authAt, DateTimeOffset expiresAt)
        {
            public string FamilyId { get; } = familyId;
            public string ActorId { get; } = actorId;
            public string SessionId { get; } = sessionId;
            public bool IsPrivileged { get; } = isPrivileged;
            public bool HasMfa { get; } = hasMfa;
            public DateTimeOffset AuthenticatedAt { get; } = authAt;
            public DateTimeOffset ExpiresAt { get; } = expiresAt;
            public int Generation { get; set; } = 1;
            public bool IsRevoked { get; set; }
        }

        private sealed class StubToken(string familyId, int generation, DateTimeOffset expiresAt)
        {
            public string FamilyId { get; } = familyId;
            public int Generation { get; } = generation;
            public DateTimeOffset ExpiresAt { get; } = expiresAt;
            public bool IsConsumed { get; set; }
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
