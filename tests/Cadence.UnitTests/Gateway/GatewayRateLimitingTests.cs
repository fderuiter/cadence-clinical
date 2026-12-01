using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Cadence.Apps.Gateway;
using Cadence.Telemetry;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Http;

using Xunit;

namespace Cadence.UnitTests.Gateway;

/// <summary>
/// Checks that the gateway limits each caller separately, answers 429 with <c>Retry-After</c> over the
/// limit, and never limits the health probes.
/// </summary>
public sealed class GatewayRateLimitingTests
{
    private const string StatusPath = "/api/v1/status";

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("PRD-SYS-189")]
    public async Task CallerOverTheLimit_Gets429WithRetryAfter_WhileOtherCallersAreServed()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var gateway = GatewayResilienceTests.CreateGateway(
            "http://127.0.0.1:1", (GatewayRateLimiting.PermitsPerMinuteKey, "2"));
        using var first = GatewayResilienceTests.AuthenticatedClient(gateway, "cra-01");
        using var second = GatewayResilienceTests.AuthenticatedClient(gateway, "cra-02");

        (await first.GetAsync(StatusPath, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await first.GetAsync(StatusPath, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        using var limited = await first.GetAsync(StatusPath, ct);

        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limited.Headers.TryGetValues("Retry-After", out var retryAfter).Should().BeTrue();
        int.Parse(retryAfter!.Single(), CultureInfo.InvariantCulture).Should().BePositive();
        (await second.GetAsync(StatusPath, ct)).StatusCode.Should().Be(HttpStatusCode.OK, "each caller has its own limit");
    }

    [Fact]
    public async Task UnauthenticatedClientsBehindTrustedProxy_GetIsolatedIpBuckets_WhileUntrustedSpoofingSharesOneBucket()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var gateway = GatewayResilienceTests.CreateGateway(
            "http://127.0.0.1:1",
            (CadenceHttpHardening.TrustedProxiesKey, "10.0.0.0/8"),
            (GatewayRateLimiting.PermitsPerMinuteKey, "2"));

        static Task<HttpContext> SendStatusAsync(
            Microsoft.AspNetCore.TestHost.TestServer server,
            string remoteIp,
            string forwardedFor,
            System.Threading.CancellationToken cancellationToken) =>
            server.SendAsync(http =>
            {
                http.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
                http.Request.Method = HttpMethods.Get;
                http.Request.Scheme = "http";
                http.Request.Host = new HostString("localhost:8000");
                http.Request.Path = StatusPath;
                http.Request.Headers["X-Forwarded-For"] = forwardedFor;
            }, cancellationToken);

        (await SendStatusAsync(gateway.Server, "10.0.1.10", "203.0.113.11", ct)).Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        (await SendStatusAsync(gateway.Server, "10.0.1.10", "203.0.113.11", ct)).Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        var limitedFirstClient = await SendStatusAsync(gateway.Server, "10.0.1.10", "203.0.113.11", ct);
        limitedFirstClient.Response.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);
        int.Parse(limitedFirstClient.Response.Headers["Retry-After"].ToString(), CultureInfo.InvariantCulture).Should().BePositive();

        var secondClientBehindSameProxy = await SendStatusAsync(gateway.Server, "10.0.1.10", "203.0.113.22", ct);
        secondClientBehindSameProxy.Response.StatusCode.Should().Be(
            StatusCodes.Status200OK,
            "distinct X-Forwarded-For client IPs behind a trusted proxy must get isolated rate-limit buckets");

        (await SendStatusAsync(gateway.Server, "198.51.100.88", "192.0.2.1", ct)).Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        (await SendStatusAsync(gateway.Server, "198.51.100.88", "192.0.2.2", ct)).Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        var untrustedSpoofAttempt = await SendStatusAsync(gateway.Server, "198.51.100.88", "192.0.2.3", ct);
        untrustedSpoofAttempt.Response.StatusCode.Should().Be(
            StatusCodes.Status429TooManyRequests,
            "untrusted senders must not escape their IP rate-limit bucket by rotating X-Forwarded-For");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("PRD-SYS-189")]
    public async Task HealthProbes_AreNeverRateLimited()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var gateway = GatewayResilienceTests.CreateGateway(
            "http://127.0.0.1:1", (GatewayRateLimiting.PermitsPerMinuteKey, "1"));
        using var client = gateway.CreateClient();

        for (int i = 0; i < 5; i++)
        {
            (await client.GetAsync("/healthz/live", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }
}
