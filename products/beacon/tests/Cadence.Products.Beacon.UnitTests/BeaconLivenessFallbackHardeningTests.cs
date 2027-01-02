using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;

using FluentAssertions;

using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

public sealed class BeaconLivenessFallbackHardeningTests
{
    private static readonly byte[] SamplePngBytes =
        Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2dIAAAAASUVORK5CYII=");

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private static HttpBeaconBiometricLivenessEvaluator CreateEvaluator(HttpMessageHandler handler)
    {
        var opts = new BeaconBiometricLivenessOptions
        {
            Endpoint = new Uri("https://liveness.beacon.svc.cluster.local/evaluate"),
            TimeoutSeconds = 5,
            MinimumAntiSpoofScore = 0.80m,
        };
        var client = new HttpClient(handler)
        {
            MaxResponseContentBufferSize = HttpBeaconBiometricLivenessEvaluator.MaxResponseBytes,
        };
        return new HttpBeaconBiometricLivenessEvaluator(
            new SingleClientFactory(client),
            opts,
            NullLogger<HttpBeaconBiometricLivenessEvaluator>.Instance,
            requireHttps: true);
    }

    private static BeaconBiometricLivenessCheck CreateSampleCheck() =>
        new(
            ClinicalParticipantId.New(),
            ClinicalTenantId.New(),
            ClinicalStudyId.New(),
            ClinicalSiteId.New(),
            "blink-and-center",
            [new BeaconBiometricFrameInput("image/png", SamplePngBytes)]);

    [Fact]
    public void BeaconInDeploymentEndpoint_RejectsPlaintextHttp_WhenRequireHttpsIsTrue()
    {
        string? httpProblem = BeaconInDeploymentEndpoint.Problem(
            new Uri("http://liveness.beacon.svc.cluster.local/evaluate"),
            requireHttps: true);
        httpProblem.Should().NotBeNullOrWhiteSpace();
        httpProblem.Should().Contain("https");

        string? httpsProblem = BeaconInDeploymentEndpoint.Problem(
            new Uri("https://liveness.beacon.svc.cluster.local/evaluate"),
            requireHttps: true);
        httpsProblem.Should().BeNull();

        Action validate = () => HttpBeaconBiometricLivenessEvaluator.ValidateOptions(
            new BeaconBiometricLivenessOptions
            {
                Endpoint = new Uri("http://127.0.0.1:8000/evaluate"),
            },
            requireHttps: true);
        validate.Should().Throw<InvalidOperationException>().WithMessage("*https*");
    }

    [Fact]
    public async Task EvaluateAsync_FailsClosedAsUnavailable_WhenResponseBodyExceeds64KiB()
    {
        string oversizedBody = "{\"is_live\":true,\"anti_spoof_score\":0.99,\"status\":\"VERIFIED\",\"pad\":\""
            + new string('A', HttpBeaconBiometricLivenessEvaluator.MaxResponseBytes + 512)
            + "\"}";

        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(oversizedBody, Encoding.UTF8, "application/json"),
            }));

        BeaconBiometricLivenessVerdict verdict = await CreateEvaluator(handler)
            .EvaluateAsync(CreateSampleCheck(), CancellationToken.None);

        verdict.Status.Should().Be(BeaconBiometricLivenessVerdictStatus.Unavailable);
    }

    [Fact]
    public async Task EvaluateAsync_ReturnsRejected_WhenStatusIsRejectedEvenIfIsLiveTrueAndHighScore()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"status":"REJECTED","is_live":true,"anti_spoof_score":0.99}""",
                    Encoding.UTF8,
                    "application/json"),
            }));

        BeaconBiometricLivenessVerdict verdict = await CreateEvaluator(handler)
            .EvaluateAsync(CreateSampleCheck(), CancellationToken.None);

        verdict.Status.Should().Be(BeaconBiometricLivenessVerdictStatus.Rejected);
    }

    [Theory]
    [InlineData("""{"status":"PENDING","is_live":true,"anti_spoof_score":0.99}""")]
    [InlineData("""{"status":"UNKNOWN_VERDICT","is_live":true,"anti_spoof_score":0.99}""")]
    public async Task EvaluateAsync_FailsClosedAsUnavailable_WhenStatusIsUnrecognized(string payload)
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            }));

        BeaconBiometricLivenessVerdict verdict = await CreateEvaluator(handler)
            .EvaluateAsync(CreateSampleCheck(), CancellationToken.None);

        verdict.Status.Should().Be(BeaconBiometricLivenessVerdictStatus.Unavailable);
    }
}
