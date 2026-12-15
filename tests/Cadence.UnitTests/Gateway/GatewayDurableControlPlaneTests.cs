using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Gateway;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Gateway;

public sealed class GatewayDurableControlPlaneTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 14, 18, 0, 0, TimeSpan.Zero);
    private const string SigningSecret = "unit-test-gateway-control-plane-signing-secret-32b"; // pragma: allowlist secret

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task KernelSessionActivityTracker_CallsKernelWithHmacHeadersAndFailsClosedOnOutage()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FixedClock(BaseTime);
        HttpRequestMessage? lastRequest = null;
        var handler = new DelegateHandler(req =>
        {
            lastRequest = req;
            if (req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new { last_activity_at = BaseTime.AddMinutes(-2) });
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath.EndsWith("/activity", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });

        var clientFactory = new StubHttpClientFactory(handler);
        var signingOptions = Options.Create(new GatewaySigningOptions { Secret = SigningSecret });
        var tracker = new KernelSessionActivityTracker(clientFactory, signingOptions, clock);

        SessionActivityLookupResult observed = await tracker.GetLastActivityAsync("tenant-1", "sid:sess-1", ct);
        observed.IsAvailable.Should().BeTrue();
        observed.LastActivityAt.Should().Be(BaseTime.AddMinutes(-2));
        lastRequest!.Headers.GetValues("X-Tenant-Id").Should().ContainSingle("tenant-1");
        lastRequest.Headers.GetValues("X-User-Id").Should().ContainSingle("svc:gateway-authority");
        lastRequest.Headers.Contains("X-Gateway-Signature").Should().BeTrue();

        bool recorded = await tracker.RecordActivityAsync("tenant-1", "sid:sess-1", "pi-user", BaseTime, ct);
        recorded.Should().BeTrue();
        lastRequest!.Method.Should().Be(HttpMethod.Post);

        var unavailableHandler = new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var unavailableTracker = new KernelSessionActivityTracker(new StubHttpClientFactory(unavailableHandler), signingOptions, clock);
        SessionActivityLookupResult outage = await unavailableTracker.GetLastActivityAsync("tenant-1", "sid:sess-1", ct);
        outage.IsAvailable.Should().BeFalse("Kernel outage must fail closed");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task KernelRefreshTokenFamilyService_NeverSendsRawTokenToKernelAndEncodesTenant()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FixedClock(BaseTime);
        string? capturedIssueBody = null;
        string? capturedRotateBody = null;
        var handler = new DelegateHandler(async req =>
        {
            string body = req.Content is null ? string.Empty : await req.Content.ReadAsStringAsync(ct);
            if (req.RequestUri!.AbsolutePath.EndsWith("/refresh-families", StringComparison.Ordinal))
            {
                capturedIssueBody = body;
                return JsonResponse(HttpStatusCode.OK, new
                {
                    family_id = "rfam.stub",
                    generation = 1,
                    access_token_expires_at = BaseTime.AddMinutes(5),
                    refresh_token_expires_at = BaseTime.AddHours(8),
                });
            }

            if (req.RequestUri.AbsolutePath.EndsWith("/refresh-families/rotate", StringComparison.Ordinal))
            {
                capturedRotateBody = body;
                return JsonResponse(HttpStatusCode.OK, new
                {
                    succeeded = true,
                    status_code = 200,
                    family_id = "rfam.stub",
                    actor_id = "pi-user",
                    client_id = "cadence-web",
                    session_id = "sess-1",
                    generation = 2,
                    access_token_expires_at = BaseTime.AddMinutes(5),
                    refresh_token_expires_at = BaseTime.AddHours(8),
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var clientFactory = new StubHttpClientFactory(handler);
        var signingOptions = Options.Create(new GatewaySigningOptions { Secret = SigningSecret });
        var service = new KernelRefreshTokenFamilyService(clientFactory, signingOptions, new StubFreshnessService(), clock);

        RefreshTokenPair issued = await service.IssueFamilyAsync(
            new RefreshTokenFamilyIssueRequest(
                ActorId: "pi-user",
                TenantCode: "tenant-alpha",
                ClientId: "cadence-web",
                SessionId: "sess-1",
                IsPrivileged: true,
                HasMfa: true,
                AuthenticatedAt: BaseTime),
            ct);

        issued.RefreshToken.Should().StartWith("cadr1.");
        issued.FamilyId.Should().StartWith("rfam.");
        capturedIssueBody.Should().NotBeNull();
        capturedIssueBody.Should().NotContain(issued.RefreshToken, "raw refresh tokens must never be sent to Kernel");
        capturedIssueBody.Should().Contain("initial_token_hash");

        RefreshTokenRotationResult rotated = await service.RotateAsync(issued.RefreshToken, ct);
        rotated.Succeeded.Should().BeTrue();
        rotated.Pair!.Generation.Should().Be(2);
        capturedRotateBody.Should().NotBeNull();
        capturedRotateBody.Should().NotContain(issued.RefreshToken, "raw presented refresh token must never be sent to Kernel");
        capturedRotateBody.Should().NotContain(rotated.Pair.RefreshToken, "raw replacement refresh token must never be sent to Kernel");
        capturedRotateBody.Should().Contain("presented_token_hash");
        capturedRotateBody.Should().Contain("replacement_token_hash");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task KernelRefreshTokenFamilyService_RetryAfterTimeoutAfterKernelCommit_SendsSameReplacementHashAndSucceeds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FixedClock(BaseTime);
        string? committedPresentedHash = null;
        string? committedReplacementHash = null;
        int rotateAttempts = 0;

        var handler = new DelegateHandler(async req =>
        {
            string body = req.Content is null ? string.Empty : await req.Content.ReadAsStringAsync(ct);
            if (req.RequestUri!.AbsolutePath.EndsWith("/refresh-families", StringComparison.Ordinal))
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    family_id = "rfam.retry",
                    generation = 1,
                    access_token_expires_at = BaseTime.AddMinutes(5),
                    refresh_token_expires_at = BaseTime.AddHours(8),
                });
            }

            if (req.RequestUri.AbsolutePath.EndsWith("/refresh-families/rotate", StringComparison.Ordinal))
            {
                rotateAttempts++;
                using JsonDocument doc = JsonDocument.Parse(body);
                string presented = doc.RootElement.GetProperty("presented_token_hash").GetString()!;
                string replacement = doc.RootElement.GetProperty("replacement_token_hash").GetString()!;

                if (rotateAttempts == 1)
                {
                    // Kernel commits the rotation, then gateway times out waiting for the HTTP response.
                    committedPresentedHash = presented;
                    committedReplacementHash = replacement;
                    throw new TaskCanceledException("Simulated 1-second gateway timeout after Kernel commit.");
                }

                // On retry, Kernel sees the same presented & replacement hash within the grace window.
                presented.Should().Be(committedPresentedHash);
                replacement.Should().Be(committedReplacementHash, "stateless gateway retry must derive the identical replacement token hash");
                return JsonResponse(HttpStatusCode.OK, new
                {
                    succeeded = true,
                    status_code = 200,
                    family_id = "rfam.retry",
                    actor_id = "pi-user",
                    client_id = "cadence-web",
                    session_id = "sess-retry-1",
                    generation = 2,
                    access_token_expires_at = BaseTime.AddMinutes(5),
                    refresh_token_expires_at = BaseTime.AddHours(8),
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var clientFactory = new StubHttpClientFactory(handler);
        var signingOptions = Options.Create(new GatewaySigningOptions { Secret = SigningSecret });
        var service = new KernelRefreshTokenFamilyService(clientFactory, signingOptions, new StubFreshnessService(), clock);

        RefreshTokenPair issued = await service.IssueFamilyAsync(
            new RefreshTokenFamilyIssueRequest(
                ActorId: "pi-user",
                TenantCode: "tenant-alpha",
                ClientId: "cadence-web",
                SessionId: "sess-retry-1",
                IsPrivileged: true,
                HasMfa: true,
                AuthenticatedAt: BaseTime),
            ct);

        // Attempt 1: Kernel commits, gateway times out -> 503 to caller.
        RefreshTokenRotationResult first = await service.RotateAsync(issued.RefreshToken, ct);
        first.Succeeded.Should().BeFalse();
        first.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);

        // Attempt 2: Client retries with the old token -> succeeds idempotently with generation 2 and matching replacement token.
        RefreshTokenRotationResult retry = await service.RotateAsync(issued.RefreshToken, ct);
        retry.Succeeded.Should().BeTrue();
        retry.StatusCode.Should().Be(StatusCodes.Status200OK);
        retry.Pair!.Generation.Should().Be(2);
        HmacSigner.ComputeSha256Hash(retry.Pair.RefreshToken).Should().Be(committedReplacementHash);
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task KeycloakOidcSessionBroker_ExchangesRefreshTokenAndPropagatesLogout()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string? tokenRequestBody = null;
        string? logoutRequestBody = null;
        var handler = new DelegateHandler(async req =>
        {
            string body = req.Content is null ? string.Empty : await req.Content.ReadAsStringAsync(ct);
            if (req.RequestUri!.AbsolutePath.EndsWith("/token", StringComparison.Ordinal))
            {
                tokenRequestBody = body;
                return JsonResponse(HttpStatusCode.OK, new
                {
                    access_token = "fresh-access-jwt",
                    refresh_token = "fresh-idp-refresh",
                    token_type = "Bearer",
                    expires_in = 300,
                });
            }

            if (req.RequestUri.AbsolutePath.EndsWith("/logout", StringComparison.Ordinal))
            {
                logoutRequestBody = body;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        var broker = new KeycloakOidcSessionBroker(
            http,
            Options.Create(new OidcSessionBrokerOptions
            {
                TokenEndpoint = new Uri("https://idp.test/realms/cadence/protocol/openid-connect/token"),
                ClientId = "cadence-web",
                ClientSecret = "secret-value", // pragma: allowlist secret
            }));

        OidcRefreshBrokerResult refresh = await broker.RefreshAsync("idp-rt-1", ct);
        refresh.Succeeded.Should().BeTrue();
        refresh.AccessToken.Should().Be("fresh-access-jwt");
        refresh.RefreshToken.Should().Be("fresh-idp-refresh");
        tokenRequestBody.Should().Contain("grant_type=refresh_token");
        tokenRequestBody.Should().Contain("client_id=cadence-web");

        OidcLogoutBrokerResult logout = await broker.LogoutAsync("fresh-idp-refresh", ct);
        logout.Succeeded.Should().BeTrue();
        logoutRequestBody.Should().Contain("refresh_token=fresh-idp-refresh");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task RotateRefreshTokenEndpoint_Returns200WithRotatedAndBrokeredTokens()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var refreshStub = new StubRefreshService(
            new RefreshTokenRotationResult(
                Succeeded: true,
                StatusCode: 200,
                Pair: new RefreshTokenPair("cadr1.next", "rfam.1", 2, BaseTime.AddMinutes(5), BaseTime.AddHours(8))));
        var oidcStub = new StubOidcBroker(
            new OidcRefreshBrokerResult(true, 200, "new-access", "new-idp-rt", "Bearer", 300));

        IResult result = await RefreshTokenEndpoints.RotateRefreshTokenAsync(
            new RefreshTokenRequest("cadr1.prev", "old-idp-rt"),
            refreshStub,
            oidcStub,
            ct);

        var ok = result.Should().BeOfType<Ok<RefreshTokenResponse>>().Subject;
        ok.Value!.RefreshToken.Should().Be("cadr1.next");
        ok.Value.Generation.Should().Be(2);
        ok.Value.AccessToken.Should().Be("new-access");
        ok.Value.IdpRefreshToken.Should().Be("new-idp-rt");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task LogoutSessionEndpoint_DurablyRevokesAcrossHostsAndCallsIdpLogout()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FixedClock(BaseTime);
        var refreshStub = new StubRefreshService(null);
        var freshnessStub = new StubFreshnessService();
        var oidcStub = new StubOidcBroker(null);

        var httpContext = new DefaultHttpContext();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(CadenceClaimTypes.Subject, "pi-user"),
            new Claim(CadenceClaimTypes.TenantId, "tenant-1"),
            new Claim("sid", "sess-logout-1"),
        ], "Test"));

        IResult result = await RefreshTokenEndpoints.LogoutSessionAsync(
            new LogoutSessionRequest(IdpRefreshToken: "idp-rt-9", AllSessions: false, Reason: "USER_LOGOUT"),
            httpContext,
            refreshStub,
            freshnessStub,
            oidcStub,
            clock,
            ct);

        result.Should().BeOfType<NoContent>();
        refreshStub.RevokeActorCalled.Should().BeTrue();
        freshnessStub.PersistRevocationCalled.Should().BeTrue();
        oidcStub.LogoutCalled.Should().BeTrue();
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode code, object payload) =>
        new(code)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri("http://kernel.test") };
    }

    private sealed class DelegateHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handler;

        public DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> syncHandler)
            => _handler = req => Task.FromResult(syncHandler(req));

        public DelegateHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> asyncHandler)
            => _handler = asyncHandler;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _handler(request);
    }

    private sealed class StubRefreshService(RefreshTokenRotationResult? rotateResult) : IRefreshTokenFamilyService
    {
        public bool RevokeActorCalled { get; private set; }

        public RefreshTokenPair IssueFamily(RefreshTokenFamilyIssueRequest request) =>
            throw new NotSupportedException();

        public ValueTask<RefreshTokenPair> IssueFamilyAsync(RefreshTokenFamilyIssueRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<RefreshTokenRotationResult> RotateAsync(string refreshToken, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(rotateResult ?? new RefreshTokenRotationResult(false, 401, ErrorCode: "INVALID_REFRESH_TOKEN"));

        public bool RevokeFamily(string familyId, string reason) => true;

        public ValueTask<bool> RevokeFamilyAsync(string familyId, string reason, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        public bool RevokeFamilyForCaller(string familyId, string tenantId, string actorId, string reason) => true;

        public ValueTask<bool> RevokeFamilyForCallerAsync(string familyId, string tenantId, string actorId, string reason, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);

        public int RevokeActor(string tenantId, string actorId, string reason)
        {
            RevokeActorCalled = true;
            return 1;
        }

        public ValueTask<int> RevokeActorAsync(string tenantId, string actorId, string reason, string? sessionId = null, CancellationToken cancellationToken = default)
        {
            RevokeActorCalled = true;
            return ValueTask.FromResult(1);
        }

        public bool IsFamilyRevoked(string familyId) => false;

        public ValueTask<bool> IsFamilyRevokedAsync(string familyId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    private sealed class StubOidcBroker(OidcRefreshBrokerResult? refreshResult) : IOidcSessionBroker
    {
        public bool LogoutCalled { get; private set; }

        public Task<OidcRefreshBrokerResult> RefreshAsync(string idpRefreshToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(refreshResult ?? new OidcRefreshBrokerResult(false, 401));

        public Task<OidcLogoutBrokerResult> LogoutAsync(string? idpRefreshToken, CancellationToken cancellationToken = default)
        {
            LogoutCalled = true;
            return Task.FromResult(new OidcLogoutBrokerResult(true, 204));
        }
    }

    private sealed class StubFreshnessService : IAuthorityFreshnessService
    {
        public bool PersistRevocationCalled { get; private set; }

        public bool IsKnownRevoked(string? tenantId, string actorId, string? sessionId, DateTimeOffset now, DateTimeOffset? authenticatedAt = null) => false;

        public ValueTask<AuthorityFreshnessDecision> VerifyAsync(
            string tenantId,
            string actorId,
            string? sessionId = null,
            CancellationToken cancellationToken = default,
            string? studyId = null,
            DateTimeOffset? authenticatedAt = null) =>
            ValueTask.FromResult(new AuthorityFreshnessDecision(true, true, false, BaseTime, 200));

        public void RecordRevocation(string tenantId, string actorId, string? sessionId, DateTimeOffset revokedAt, string reason)
        {
        }

        public ValueTask<bool> PersistRevocationAsync(
            string tenantId,
            string actorId,
            string? sessionId,
            DateTimeOffset revokedAt,
            string reason,
            string? revokedBy = null,
            CancellationToken cancellationToken = default)
        {
            PersistRevocationCalled = true;
            return ValueTask.FromResult(true);
        }

        public void Evict(string tenantId, string actorId)
        {
        }
    }
}
