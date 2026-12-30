using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Signatures;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// End-to-end integration tests for multilingual Unicode display names across
/// <see cref="BeaconInternalParticipantClient"/> and <see cref="MediatedSigTokenUseStore"/>,
/// and trusted-proxy <c>UseForwardedHeaders</c> rate-limit partitioning on <c>Cadence.Beacon.Portal</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconEdgeHardeningTests(WebApplicationFactory<BeaconPortalEntryPoint> basePortalFactory)
    : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IAsyncLifetime
{
    private readonly List<GxPSignatureRequest> _capturedSignatureRequests = [];
    private SingleProductTestHost _backendHost = null!;
    private WebApplicationFactory<BeaconPortalEntryPoint> _portalFactory = null!;

    public async ValueTask InitializeAsync()
    {
        _backendHost = await BeaconIntegrationHostSupport.StartInMemoryBeaconHostAsync(
            $"beacon-edge-hardening-{Guid.NewGuid():N}",
            configureServices: services =>
            {
                ServiceDescriptor? existingSig = services.LastOrDefault(d => d.ServiceType == typeof(IGxPESignatureService));
                if (existingSig is not null)
                {
                    services.Remove(existingSig);
                    services.Add(new ServiceDescriptor(
                        typeof(IGxPESignatureService),
                        sp =>
                        {
                            IGxPESignatureService inner;
                            if (existingSig.ImplementationFactory is not null)
                            {
                                inner = (IGxPESignatureService)existingSig.ImplementationFactory(sp);
                            }
                            else if (existingSig.ImplementationInstance is IGxPESignatureService instance)
                            {
                                inner = instance;
                            }
                            else
                            {
                                inner = (IGxPESignatureService)ActivatorUtilities.CreateInstance(sp, existingSig.ImplementationType!);
                            }

                            return new RecordingSignatureService(inner, _capturedSignatureRequests);
                        },
                        existingSig.Lifetime));
                }
            });

        _portalFactory = BeaconIntegrationHostSupport.CreatePortalFactory(
            basePortalFactory,
            _backendHost,
            configureOidc: false,
            enableMediatedSigTokenStore: true);
    }

    public async ValueTask DisposeAsync()
    {
        if (_portalFactory is not null)
        {
            await _portalFactory.DisposeAsync();
        }
        if (_backendHost is not null)
        {
            await _backendHost.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("José García")]
    [InlineData("محمد العلي")]
    [InlineData("田中太郎")]
    [KernelRule("K-TRUTH-1")]
    public async Task MultilingualDisplayNames_RoundTripAcrossBffAndMediatedSigTokenStore_AndRejectMalformedHeader(string displayName)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        const string password = "Multilingual!Password99"; // pragma: allowlist secret

        await BeaconIntegrationHostSupport.PinTemplateAsync(_backendHost, tenantKey, studyKey, ct, templateCode: "ICF-MAIN");
        BeaconIntegrationHostSupport.RegisterCredential(_portalFactory, tenantKey, participantKey, password, displayName);

        using HttpClient client = BeaconIntegrationHostSupport.CreateParticipantClient(
            _portalFactory, tenantKey, studyKey, participantKey, displayName);

        // 1. Comprehension attempt via BeaconInternalParticipantClient (shared edge builder).
        string compToken = await BeaconIntegrationHostSupport.ObtainComprehensionTokenAsync(
            client, tenantKey, studyKey, participantKey, ct, templateCode: "ICF-MAIN");

        // 2. Step-up sig token + consent capture (exercises BOTH MediatedSigTokenUseStore and BeaconInternalParticipantClient).
        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string sigToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(
            client, password, consentPath, "beacon.consent.capture", ct);
        string livenessToken = BeaconIntegrationHostSupport.IssueLivenessToken(
            tenantKey, studyKey, siteKey, participantKey);

        using var consentReq = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US",
                compToken, livenessToken, "I voluntarily consent", BeaconIntegrationHostSupport.SampleDigest)),
        };
        consentReq.Headers.Add(GatewayHeaders.SigToken, sigToken);
        HttpResponseMessage consentResp = await client.SendAsync(consentReq, ct);
        consentResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Verify exact Unicode display name was preserved in the Part 11 signature request.
        GxPSignatureRequest sigRequest = _capturedSignatureRequests
            .Should()
            .ContainSingle(r => r.TenantId == tenantKey && r.SignerId == participantKey.ToString())
            .Subject;
        sigRequest.SignerDisplayName.Should().Be(displayName);

        // Replay of the exact same sigToken must fail with 401 (confirming MediatedSigTokenUseStore succeeded).
        using var replayReq = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US",
                compToken, livenessToken, "I voluntarily consent", BeaconIntegrationHostSupport.SampleDigest)),
        };
        replayReq.Headers.Add(GatewayHeaders.SigToken, sigToken);
        HttpResponseMessage replayResp = await client.SendAsync(replayReq, ct);
        replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 3. Direct internal request with raw unencoded/malformed display name header (even with valid HMAC) fails closed with 401.
        using HttpClient backendClient = _backendHost.CreateClient();
        string eligPath = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/eligibility";
        long nowUnix = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        string nonce = BeaconInternalEdgeProtocol.GenerateNonce();
        const string malformedDisplayHeader = "Raw Unencoded Name";
        string sig = BeaconInternalEdgeProtocol.ComputeSignature(
            Encoding.UTF8.GetBytes(TestSecurityContext.BeaconEdgeInternalKey),
            "GET",
            eligPath,
            nowUnix,
            nonce,
            tenantKey.ToString(),
            participantKey.ToString(),
            studyKey.ToString(),
            malformedDisplayHeader);
        using var malformedReq = new HttpRequestMessage(HttpMethod.Get, eligPath);
        malformedReq.Headers.Add(BeaconInternalEdgeProtocol.TenantIdHeader, tenantKey.ToString());
        malformedReq.Headers.Add(BeaconInternalEdgeProtocol.SubjectHeader, participantKey.ToString());
        malformedReq.Headers.Add(BeaconInternalEdgeProtocol.StudiesHeader, studyKey.ToString());
        malformedReq.Headers.Add(BeaconInternalEdgeProtocol.DisplayNameHeader, malformedDisplayHeader);
        malformedReq.Headers.Add(BeaconInternalEdgeProtocol.TimestampHeader, nowUnix.ToString(CultureInfo.InvariantCulture));
        malformedReq.Headers.Add(BeaconInternalEdgeProtocol.NonceHeader, nonce);
        malformedReq.Headers.Add(BeaconInternalEdgeProtocol.SignatureHeader, sig);

        HttpResponseMessage malformedResp = await backendClient.SendAsync(malformedReq, ct);
        malformedResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task PortalForwardedHeaders_PartitionsAnonymousRateLimitsFromTrustedProxy_AndIgnoresSpoofedHeadersFromUntrustedPeers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        // 1. Trusted proxy peer (10.0.0.10 configured in KnownProxies): distinct X-Forwarded-For clients get distinct buckets.
        using WebApplicationFactory<BeaconPortalEntryPoint> trustedProxyFactory = CreateRateLimitedPortalFactory(
            simulatedPeerIp: IPAddress.Parse("10.0.0.10"),
            knownProxyIp: "10.0.0.10");
        using HttpClient trustedClient = trustedProxyFactory.CreateClient();

        using (var reqA1 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/participant/studies/{studyKey}/eligibility"))
        {
            reqA1.Headers.Add("X-Forwarded-For", "203.0.113.10");
            (await trustedClient.SendAsync(reqA1, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (var reqB1 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/participant/studies/{studyKey}/eligibility"))
        {
            reqB1.Headers.Add("X-Forwarded-For", "203.0.113.11");
            (await trustedClient.SendAsync(reqB1, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized,
                "distinct client IP behind trusted proxy must receive its own rate-limit bucket");
        }

        using (var reqA2 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/participant/studies/{studyKey}/eligibility"))
        {
            reqA2.Headers.Add("X-Forwarded-For", "203.0.113.10");
            (await trustedClient.SendAsync(reqA2, ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests,
                "repeat request from client A must exhaust client A's 1-permit bucket");
        }

        // 2. Untrusted peer (198.51.100.25 NOT in KnownProxies): spoofed X-Forwarded-For is ignored; rate limit applies to peer IP.
        using WebApplicationFactory<BeaconPortalEntryPoint> untrustedPeerFactory = CreateRateLimitedPortalFactory(
            simulatedPeerIp: IPAddress.Parse("198.51.100.25"),
            knownProxyIp: "10.0.0.10");
        using HttpClient untrustedClient = untrustedPeerFactory.CreateClient();

        using (var spoofed1 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/participant/studies/{studyKey}/eligibility"))
        {
            spoofed1.Headers.Add("X-Forwarded-For", "203.0.113.50");
            (await untrustedClient.SendAsync(spoofed1, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using var spoofed2 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/participant/studies/{studyKey}/eligibility");
        spoofed2.Headers.Add("X-Forwarded-For", "203.0.113.99");
        (await untrustedClient.SendAsync(spoofed2, ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests,
            "spoofed X-Forwarded-For from an untrusted peer must be ignored so the peer IP is throttled");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task PortalForwardedHeaders_ComposeEnvironment_PartitionsAnonymousRateLimitsAcrossForwardedClients()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        // Exact CADENCE_TRUSTED_PROXIES convention from docker/docker-compose.yml (no BeaconPortal:ForwardedHeaders overrides).
        const string composeTrustedProxies = "10.0.0.0/8,172.16.0.0/12,192.168.0.0/16";

        // 1. Compose front proxy peer (172.18.0.5 inside 172.16.0.0/12): distinct forwarded clients get distinct buckets.
        using WebApplicationFactory<BeaconPortalEntryPoint> composeProxyFactory = CreateRateLimitedPortalFactoryWithTrustedProxiesEnv(
            simulatedPeerIp: IPAddress.Parse("172.18.0.5"),
            cadenceTrustedProxies: composeTrustedProxies);
        using HttpClient proxyClient = composeProxyFactory.CreateClient();

        using (var reqA1 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/participant/studies/{studyKey}/eligibility"))
        {
            reqA1.Headers.Add("X-Forwarded-For", "203.0.113.10");
            (await proxyClient.SendAsync(reqA1, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (var reqB1 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/participant/studies/{studyKey}/eligibility"))
        {
            reqB1.Headers.Add("X-Forwarded-For", "203.0.113.11");
            (await proxyClient.SendAsync(reqB1, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized,
                "two forwarded clients behind the compose proxy must receive separate anonymous rate-limit buckets");
        }

        using (var reqA2 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/participant/studies/{studyKey}/eligibility"))
        {
            reqA2.Headers.Add("X-Forwarded-For", "203.0.113.10");
            (await proxyClient.SendAsync(reqA2, ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests,
                "repeat request from client A must exhaust only client A's 1-permit bucket");
        }

        // 2. Untrusted external peer (198.51.100.25 outside compose CIDRs): spoofed X-Forwarded-For is ignored.
        using WebApplicationFactory<BeaconPortalEntryPoint> untrustedFactory = CreateRateLimitedPortalFactoryWithTrustedProxiesEnv(
            simulatedPeerIp: IPAddress.Parse("198.51.100.25"),
            cadenceTrustedProxies: composeTrustedProxies);
        using HttpClient untrustedClient = untrustedFactory.CreateClient();

        using (var spoofed1 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/participant/studies/{studyKey}/eligibility"))
        {
            spoofed1.Headers.Add("X-Forwarded-For", "203.0.113.50");
            (await untrustedClient.SendAsync(spoofed1, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using var spoofed2 = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/participant/studies/{studyKey}/eligibility");
        spoofed2.Headers.Add("X-Forwarded-For", "203.0.113.99");
        (await untrustedClient.SendAsync(spoofed2, ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests,
            "spoofed X-Forwarded-For from an untrusted peer must be ignored under compose CADENCE_TRUSTED_PROXIES");
    }

    [Theory]
    [InlineData("not-a-proxy")]
    [InlineData("10.0.0.0/33")]
    [KernelRule("K-SCOPE-1")]
    public void PortalForwardedHeaders_MalformedCadenceTrustedProxies_FailsHostStartup(string malformedTrustedProxies)
    {
        using WebApplicationFactory<BeaconPortalEntryPoint> factory = new WebApplicationFactory<BeaconPortalEntryPoint>()
            .WithWebHostBuilder(builder => builder
                .UseTestBeaconPortalKeys()
                .UseSetting(BeaconPortalForwardedHeadersOptions.TrustedProxiesKey, malformedTrustedProxies));

        Action startHost = () => _ = factory.CreateClient();
        startHost.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{BeaconPortalForwardedHeadersOptions.TrustedProxiesKey}*");
    }

    private WebApplicationFactory<BeaconPortalEntryPoint> CreateRateLimitedPortalFactoryWithTrustedProxiesEnv(
        IPAddress simulatedPeerIp,
        string cadenceTrustedProxies) =>
        new WebApplicationFactory<BeaconPortalEntryPoint>()
            .WithWebHostBuilder(builder => builder
                .UseTestBeaconPortalKeys()
                .UseSetting("BeaconPortal:RateLimiting:AnonymousPermitLimit", "1")
                .UseSetting("BeaconPortal:RateLimiting:WindowSeconds", "60")
                .UseSetting(BeaconPortalForwardedHeadersOptions.TrustedProxiesKey, cadenceTrustedProxies)
                .ConfigureTestServices(services =>
                {
                    services.Insert(0, ServiceDescriptor.Singleton<IStartupFilter>(new SimulatedRemoteIpStartupFilter(simulatedPeerIp)));
                    services.AddHttpClient<BeaconInternalParticipantClient>()
                        .ConfigurePrimaryHttpMessageHandler(() => _backendHost.Server.CreateHandler());
                }));

    private WebApplicationFactory<BeaconPortalEntryPoint> CreateRateLimitedPortalFactory(
        IPAddress simulatedPeerIp,
        string knownProxyIp) =>
        new WebApplicationFactory<BeaconPortalEntryPoint>()
            .WithWebHostBuilder(builder => builder
                .UseTestBeaconPortalKeys()
                .UseSetting("BeaconPortal:RateLimiting:AnonymousPermitLimit", "1")
                .UseSetting("BeaconPortal:RateLimiting:WindowSeconds", "60")
                .UseSetting("BeaconPortal:ForwardedHeaders:ForwardLimit", "1")
                .UseSetting("BeaconPortal:ForwardedHeaders:KnownProxies:0", knownProxyIp)
                .ConfigureTestServices(services =>
                {
                    services.Insert(0, ServiceDescriptor.Singleton<IStartupFilter>(new SimulatedRemoteIpStartupFilter(simulatedPeerIp)));
                    services.AddHttpClient<BeaconInternalParticipantClient>()
                        .ConfigurePrimaryHttpMessageHandler(() => _backendHost.Server.CreateHandler());
                }));

    private sealed class SimulatedRemoteIpStartupFilter(IPAddress remoteIp) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = remoteIp;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private sealed class RecordingSignatureService(
        IGxPESignatureService inner,
        List<GxPSignatureRequest> captured) : IGxPESignatureService
    {
        public GxPSignatureReceipt Sign(GxPSignatureRequest request)
        {
            captured.Add(request);
            return inner.Sign(request);
        }

        public bool Verify(GxPSignatureReceipt receipt, string expectedRecordDigest, int expectedRevision) =>
            inner.Verify(receipt, expectedRecordDigest, expectedRevision);
    }
}
