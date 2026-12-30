using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Identity;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon.Persistence;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// End-to-end integration tests for Beacon Edge Protocol v2 (query-string HMAC binding, nonce replay defense,
/// bounded body hashing, portal max body size, host-side single-use <c>X-Verified-Sig-Token-Id</c> enforcement
/// with audit persistence, 503 resilience, redirect-free HttpClients, and startup key validation).
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconEdgeProtocolV2Tests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions SnakeCaseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    private SingleProductTestHost _backendHost = null!;
    private WebApplicationFactory<BeaconPortalEntryPoint> _basePortalFactory = null!;
    private WebApplicationFactory<BeaconPortalEntryPoint> _portalFactory = null!;

    public async ValueTask InitializeAsync()
    {
        string dbPrefix = $"beacon-v2-{Guid.NewGuid():N}";
        _backendHost = await BeaconIntegrationHostSupport.StartInMemoryBeaconHostAsync(
            dbPrefix,
            configureBuilder: builder => builder.UseSetting("Beacon:InternalEdge:MaxBodyBytes", "2048"));

        _basePortalFactory = new WebApplicationFactory<BeaconPortalEntryPoint>();
        _portalFactory = BeaconIntegrationHostSupport.CreatePortalFactory(
            _basePortalFactory,
            _backendHost,
            configureOidc: true,
            enableMediatedSigTokenStore: true);
    }

    public async ValueTask DisposeAsync()
    {
        await _portalFactory.DisposeAsync();
        await _basePortalFactory.DisposeAsync();
        await _backendHost.DisposeAsync();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task EdgeProtocolV2_RejectsQueryParameterTampering_AndNonceReplay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        await BeaconIntegrationHostSupport.PinTemplateAsync(_backendHost, tenantKey, studyKey, ct, "ICF-V2", "v1.0", "en-US");

        using HttpClient backendClient = _backendHost.CreateClient();
        string signedPath = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/consent/template?locale=en-US";
        string tamperedPath = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/consent/template?locale=es-ES";
        long ts = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        string nonce1 = BeaconInternalEdgeProtocol.GenerateNonce();

        // 1. Tampering with query parameter after signing must be rejected with 401.
        using HttpRequestMessage tamperedReq = BuildSignedInternalRequest(
            HttpMethod.Get,
            requestPathAndQuery: tamperedPath,
            signedPathAndQuery: signedPath,
            tenantKey,
            participantKey,
            studyKey.ToString(),
            ts,
            nonce1);
        HttpResponseMessage tamperedResp = await backendClient.SendAsync(tamperedReq, ct);
        tamperedResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Valid request with fresh nonce succeeds (200 OK).
        string nonce2 = BeaconInternalEdgeProtocol.GenerateNonce();
        using HttpRequestMessage validReq = BuildSignedInternalRequest(
            HttpMethod.Get,
            requestPathAndQuery: signedPath,
            signedPathAndQuery: signedPath,
            tenantKey,
            participantKey,
            studyKey.ToString(),
            ts,
            nonce2);
        HttpResponseMessage validResp = await backendClient.SendAsync(validReq, ct);
        validResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Replaying the exact same signed request (same nonce) within 60s fails closed with 401.
        using HttpRequestMessage replayReq = BuildSignedInternalRequest(
            HttpMethod.Get,
            requestPathAndQuery: signedPath,
            signedPathAndQuery: signedPath,
            tenantKey,
            participantKey,
            studyKey.ToString(),
            ts,
            nonce2);
        HttpResponseMessage replayResp = await backendClient.SendAsync(replayReq, ct);
        replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task EdgeProtocolV2_RejectsOversizedBody_AndPortalReturns413WhenBodyLimitExceeded()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        // 1. Backend internal edge rejects Content-Length > configured MaxBodyBytes (2048) before reading body.
        using HttpClient backendClient = _backendHost.CreateClient();
        byte[] oversizedBody = Encoding.UTF8.GetBytes("{\"data\":\"" + new string('A', 3000) + "\"}");
        string internalPath = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/consent/comprehension-attempts";
        long ts = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        string nonce = BeaconInternalEdgeProtocol.GenerateNonce();

        using HttpRequestMessage oversizedInternalReq = BuildSignedInternalRequest(
            HttpMethod.Post,
            internalPath,
            internalPath,
            tenantKey,
            participantKey,
            studyKey.ToString(),
            ts,
            nonce,
            bodyBytes: oversizedBody);
        HttpResponseMessage internalResp = await backendClient.SendAsync(oversizedInternalReq, ct);
        string internalBody = await internalResp.Content.ReadAsStringAsync(ct);
        internalResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized, internalBody);

        // 2. Portal enforces configured MaxRequestBodySizeBytes with 413 Payload Too Large.
        using WebApplicationFactory<BeaconPortalEntryPoint> limitedPortal = _portalFactory.WithWebHostBuilder(builder =>
            builder.UseSetting("BeaconPortal:MaxRequestBodySizeBytes", "256"));
        using HttpClient portalClient = BeaconIntegrationHostSupport.CreateParticipantClient(
            limitedPortal, tenantKey, studyKey, participantKey, "Participant Body Limit");

        using var largePortalReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/participant/studies/{studyKey}/consent/comprehension-attempts")
        {
            Content = new ByteArrayContent(oversizedBody),
        };
        largePortalReq.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        HttpResponseMessage portalResp = await portalClient.SendAsync(largePortalReq, ct);
        portalResp.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task HostInternalConsentAndWithdraw_RejectSigTokenReplay_AndPersistSigTokenIdInAuditPayloads()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        await BeaconIntegrationHostSupport.PinTemplateAsync(_backendHost, tenantKey, studyKey, ct, "ICF-HOST", "v1.0", "en-US");

        using HttpClient backendClient = _backendHost.CreateClient();
        string compPath = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/consent/comprehension-attempts";
        byte[] compBody = JsonSerializer.SerializeToUtf8Bytes(new EdgeComprehensionAttemptRequest(
            new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeParticipantId(participantKey.Value),
            "ICF-HOST", "v1.0", "en-US", BeaconIntegrationHostSupport.SampleDigest, BeaconIntegrationHostSupport.DefaultAnswerKey), SnakeCaseJsonOptions);
        using HttpRequestMessage compReq = BuildSignedInternalRequest(
            HttpMethod.Post, compPath, compPath, tenantKey, participantKey, studyKey.ToString(),
            SystemClock.Instance.UtcNow.ToUnixTimeSeconds(), BeaconInternalEdgeProtocol.GenerateNonce(), bodyBytes: compBody);
        HttpResponseMessage compResp = await backendClient.SendAsync(compReq, ct);
        compResp.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeComprehensionAttemptOutcome? compOutcome = await compResp.Content.ReadFromJsonAsync<EdgeComprehensionAttemptOutcome>(SnakeCaseJsonOptions, ct);
        string livenessToken = BeaconIntegrationHostSupport.IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey);

        // 1. Submit consent with verifiedSigTokenId -> 200 OK and audit payload contains sig_token_id.
        string consentSigTokenId = Guid.NewGuid().ToString("D");
        string consentPath = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/consent";
        byte[] consentBody = JsonSerializer.SerializeToUtf8Bytes(new EdgeConsentSubmissionRequest(
            new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
            new EdgeParticipantId(participantKey.Value), "ICF-HOST", "v1.0", "en-US",
            compOutcome!.AttestationToken!, livenessToken, "I voluntarily consent", BeaconIntegrationHostSupport.SampleDigest), SnakeCaseJsonOptions);

        using HttpRequestMessage consentReq = BuildSignedInternalRequest(
            HttpMethod.Post, consentPath, consentPath, tenantKey, participantKey, studyKey.ToString(),
            SystemClock.Instance.UtcNow.ToUnixTimeSeconds(), BeaconInternalEdgeProtocol.GenerateNonce(),
            verifiedSigTokenId: consentSigTokenId, bodyBytes: consentBody);
        HttpResponseMessage consentResp = await backendClient.SendAsync(consentReq, ct);
        consentResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Replaying the same X-Verified-Sig-Token-Id with a brand-new edge nonce fails closed with 401.
        using HttpRequestMessage consentReplayReq = BuildSignedInternalRequest(
            HttpMethod.Post, consentPath, consentPath, tenantKey, participantKey, studyKey.ToString(),
            SystemClock.Instance.UtcNow.ToUnixTimeSeconds(), BeaconInternalEdgeProtocol.GenerateNonce(),
            verifiedSigTokenId: consentSigTokenId, bodyBytes: consentBody);
        HttpResponseMessage consentReplayResp = await backendClient.SendAsync(consentReplayReq, ct);
        consentReplayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 3. Withdraw consent with fresh verifiedSigTokenId -> 200 OK and audit payload contains sig_token_id.
        string withdrawSigTokenId = Guid.NewGuid().ToString("D");
        string withdrawPath = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/consent/withdraw";
        byte[] withdrawBody = JsonSerializer.SerializeToUtf8Bytes(new EdgeReasonRequest("Participant requested withdrawal"), SnakeCaseJsonOptions);

        using HttpRequestMessage withdrawReq = BuildSignedInternalRequest(
            HttpMethod.Post, withdrawPath, withdrawPath, tenantKey, participantKey, studyKey.ToString(),
            SystemClock.Instance.UtcNow.ToUnixTimeSeconds(), BeaconInternalEdgeProtocol.GenerateNonce(),
            verifiedSigTokenId: withdrawSigTokenId, bodyBytes: withdrawBody);
        HttpResponseMessage withdrawResp = await backendClient.SendAsync(withdrawReq, ct);
        withdrawResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Replaying the withdraw X-Verified-Sig-Token-Id with a fresh edge nonce fails closed with 401.
        using HttpRequestMessage withdrawReplayReq = BuildSignedInternalRequest(
            HttpMethod.Post, withdrawPath, withdrawPath, tenantKey, participantKey, studyKey.ToString(),
            SystemClock.Instance.UtcNow.ToUnixTimeSeconds(), BeaconInternalEdgeProtocol.GenerateNonce(),
            verifiedSigTokenId: withdrawSigTokenId, bodyBytes: withdrawBody);
        HttpResponseMessage withdrawReplayResp = await backendClient.SendAsync(withdrawReplayReq, ct);
        withdrawReplayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 5. Verify both CAPTURE_CONSENT and WITHDRAW_CONSENT audit entries persisted sig_token_id.
        using IServiceScope scope = _backendHost.Services.CreateScope();
        BeaconDbContext beaconDb = scope.ServiceProvider.GetRequiredService<BeaconDbContext>();
        var audits = await beaconDb.AuditLogEntries
            .IgnoreQueryFilters()
            .ToListAsync(ct);

        audits.Should().Contain(a =>
            a.Action == "CAPTURE_CONSENT" && a.ChangesJson != null && a.ChangesJson.Contains(consentSigTokenId, StringComparison.Ordinal));
        audits.Should().Contain(a =>
            a.Action == "WITHDRAW_CONSENT" && a.ChangesJson != null && a.ChangesJson.Contains(withdrawSigTokenId, StringComparison.Ordinal));
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task PortalBff_WhenSigTokenStoreIsUnavailable_Returns503ProblemDetails_Not500()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        using WebApplicationFactory<BeaconPortalEntryPoint> outagePortal = _portalFactory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.Replace(ServiceDescriptor.Singleton<IParticipantSigTokenUseStore>(new ThrowingSigTokenUseStore()))));

        using HttpClient client = BeaconIntegrationHostSupport.CreateParticipantClient(
            outagePortal, tenantKey, studyKey, participantKey, "Outage Participant");

        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string sigToken = ParticipantSigTokenVerifier.IssueToken(
            new EdgeTenantId(tenantKey.Value),
            participantKey.ToString(),
            "Outage Participant",
            ["participant"],
            consentPath,
            "beacon.consent.capture",
            batchId: null,
            SystemClock.Instance.UtcNow,
            Encoding.UTF8.GetBytes(TestSecurityContext.BeaconPortalSignatureSecret));

        using var req = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US",
                "comp-token", "live-token", "I voluntarily consent", BeaconIntegrationHostSupport.SampleDigest)),
        };
        req.Headers.Add(ParticipantSigTokenVerifier.HeaderName, sigToken);

        HttpResponseMessage resp = await client.SendAsync(req, ct);
        resp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        string body = await resp.Content.ReadAsStringAsync(ct);
        body.Should().Contain("SIG_TOKEN_STORE_UNAVAILABLE");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void PortalStartup_ValidatesInternalEdgeKey_AndConfiguresRedirectFreeHttpClientsWithTimeouts()
    {
        // 1. Portal Production startup fails fast when BEACON_EDGE_INTERNAL_KEY is missing or collides with GATEWAY_SECRET.
        using WebApplicationFactory<BeaconPortalEntryPoint> collidingPortal = _basePortalFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret);
            builder.UseSetting("GATEWAY_SECRET", TestSecurityContext.GatewaySecret);
            builder.UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.GatewaySecret);
            builder.UseSetting("OIDC_AUTHORITY", "https://idp.cadence.test/realms/cadence");
            builder.UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", "prod-secret");
            builder.UseSetting("BeaconPortal:SigTokenStoreEndpoint", "https://internal.cadence.test/internal/v1/beacon/participant/sig-tokens/consume");
        });

        Action startColliding = () => _ = collidingPortal.CreateClient();
        startColliding.Should().Throw<OptionsValidationException>();

        // 2. Verify all three portal HttpClient registrations disable auto-redirect and configure explicit timeouts.
        IOptionsMonitor<HttpClientFactoryOptions> factoryOptions =
            _portalFactory.Services.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>();

        string[] clientNames =
        [
            typeof(KeycloakParticipantCredentialVerifier).Name,
            typeof(BeaconInternalParticipantClient).Name,
            MediatedSigTokenUseStore.HttpClientName,
        ];

        foreach (string name in clientNames)
        {
            HttpClientFactoryOptions opts = factoryOptions.Get(name);
            opts.HttpClientActions.Should().NotBeEmpty($"client '{name}' must configure an explicit timeout");
            opts.HttpMessageHandlerBuilderActions.Should().NotBeEmpty($"client '{name}' must configure AllowAutoRedirect = false");
        }
    }

    private static HttpRequestMessage BuildSignedInternalRequest(
        HttpMethod method,
        string requestPathAndQuery,
        string signedPathAndQuery,
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        string studiesHeader,
        long timestamp,
        string nonce,
        string? verifiedSigTokenId = null,
        byte[]? bodyBytes = null)
    {
        var req = new HttpRequestMessage(method, requestPathAndQuery);
        string bodySha = BeaconInternalEdgeProtocol.EmptyBodySha256Hex;
        if (bodyBytes is not null)
        {
            bodySha = BeaconInternalEdgeProtocol.ComputeBodySha256Hex(bodyBytes);
            req.Content = new ByteArrayContent(bodyBytes);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        }

        string encodedDisplayName = BeaconInternalEdgeProtocol.EncodeDisplayName("Protocol V2 Participant");
        string sig = BeaconInternalEdgeProtocol.ComputeSignature(
            Encoding.UTF8.GetBytes(TestSecurityContext.BeaconEdgeInternalKey),
            method.Method,
            signedPathAndQuery,
            timestamp,
            nonce,
            tenantKey.ToString(),
            participantKey.ToString(),
            studiesHeader,
            encodedDisplayName,
            verifiedSigTokenId,
            bodySha);

        req.Headers.Add(BeaconInternalEdgeProtocol.TenantIdHeader, tenantKey.ToString());
        req.Headers.Add(BeaconInternalEdgeProtocol.SubjectHeader, participantKey.ToString());
        req.Headers.Add(BeaconInternalEdgeProtocol.StudiesHeader, studiesHeader);
        req.Headers.Add(BeaconInternalEdgeProtocol.DisplayNameHeader, encodedDisplayName);
        req.Headers.Add(BeaconInternalEdgeProtocol.TimestampHeader, timestamp.ToString(CultureInfo.InvariantCulture));
        req.Headers.Add(BeaconInternalEdgeProtocol.NonceHeader, nonce);
        if (!string.IsNullOrWhiteSpace(verifiedSigTokenId))
        {
            req.Headers.Add(BeaconInternalEdgeProtocol.VerifiedSigTokenIdHeader, verifiedSigTokenId);
        }

        req.Headers.Add(BeaconInternalEdgeProtocol.SignatureHeader, sig);
        return req;
    }

    private sealed class ThrowingSigTokenUseStore : IDurableParticipantSigTokenUseStore
    {
        public Task<bool> TryRecordFirstUseAsync(string tokenId, DateTimeOffset retainUntil, CancellationToken cancellationToken = default) =>
            throw new SigTokenStoreUnavailableException("Simulated sig-token store outage.");

        public Task<bool> TryRecordFirstUseBatchAsync(IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> uses, CancellationToken cancellationToken = default) =>
            throw new SigTokenStoreUnavailableException("Simulated sig-token store outage.");
    }
}
