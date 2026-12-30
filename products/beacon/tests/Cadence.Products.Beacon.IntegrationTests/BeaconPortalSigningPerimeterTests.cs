using System;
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
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// Step-up signature token verification, internal edge HMAC isolation, Keycloak token endpoint verification,
/// and cross-replica replay protection tests for <see cref="BeaconPortalEntryPoint"/>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconPortalSigningPerimeterTests : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IAsyncLifetime
{
    private readonly WebApplicationFactory<BeaconPortalEntryPoint> _baseFactory;
    private SingleProductTestHost _backendHost = null!;
    private WebApplicationFactory<BeaconPortalEntryPoint> _factory = null!;

    /// <summary>
    /// Initializes a new instance of the <see cref="BeaconPortalSigningPerimeterTests"/> class.
    /// </summary>
    public BeaconPortalSigningPerimeterTests(WebApplicationFactory<BeaconPortalEntryPoint> factory)
    {
        _baseFactory = factory;
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _backendHost = await BeaconIntegrationHostSupport.StartInMemoryBeaconHostAsync(
            $"beacon-portal-signing-{Guid.NewGuid():N}");
        _factory = BeaconIntegrationHostSupport.CreatePortalFactory(_baseFactory, _backendHost);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
        if (_backendHost is not null)
        {
            await _backendHost.DisposeAsync();
        }
    }

    /// <summary>
    /// Verifies internal Beacon edge routes reject unauthenticated, staff-gateway, and forged-secret requests.
    /// </summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task InternalBeaconBackend_RejectsUnauthenticatedAndStaffGatewaySecretRequests()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        string internalPath = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/eligibility";

        using HttpClient anonClient = _backendHost.CreateClient();
        HttpResponseMessage unauth = await anonClient.GetAsync(internalPath, ct);
        unauth.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpClient staffClient = _backendHost.CreateSignedClient(new GatewayIdentity(
            UserId: "staff-internal-check",
            Roles: ["crc"],
            SiteIds: ["SITE-01"],
            TenantId: ClinicalTenantId.New().ToString(),
            StudyIds: ["*"]));
        HttpResponseMessage staffRejected = await staffClient.GetAsync(internalPath, ct);
        staffRejected.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var forgedRequest = new HttpRequestMessage(HttpMethod.Get, internalPath);
        long ts = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        string forgedNonce = BeaconInternalEdgeProtocol.GenerateNonce();
        string tenantId = ClinicalTenantId.New().ToString();
        string participantId = ClinicalParticipantId.New().ToString();
        string forgedSig = BeaconInternalEdgeProtocol.ComputeSignature(
            Encoding.UTF8.GetBytes(TestSecurityContext.GatewaySecret),
            "GET",
            internalPath,
            ts,
            forgedNonce,
            tenantId,
            participantId,
            "*",
            "Forged");
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.TenantIdHeader, tenantId);
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.SubjectHeader, participantId);
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.DisplayNameHeader, "Forged");
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.StudiesHeader, "*");
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.TimestampHeader, ts.ToString());
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.NonceHeader, forgedNonce);
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.SignatureHeader, forgedSig);

        HttpResponseMessage forgedRejected = await anonClient.SendAsync(forgedRequest, ct);
        forgedRejected.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// Verifies consent capture and withdrawal require a valid single-use step-up <c>X-Sig-Token</c>
    /// with zero state or audit writes on any rejection.
    /// </summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task ConsentAndWithdraw_RequireValidSingleUseStepUpSigToken_WithZeroStateOrAuditWritesOnRejection()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        const string password = "participant-stepup-pass-2!"; // # pragma: allowlist secret

        await BeaconIntegrationHostSupport.PinTemplateAsync(_backendHost, tenantKey, studyKey, ct);
        BeaconIntegrationHostSupport.RegisterCredential(_factory, tenantKey, participantKey, password, "StepUp Participant");

        using HttpClient client = BeaconIntegrationHostSupport.CreateParticipantClient(
            _factory, tenantKey, studyKey, participantKey, "StepUp Participant");
        string compToken = await BeaconIntegrationHostSupport.ObtainComprehensionTokenAsync(
            client, tenantKey, studyKey, participantKey, ct);
        string livenessToken = BeaconIntegrationHostSupport.IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey);

        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string withdrawPath = $"/api/v1/participant/studies/{studyKey}/consent/withdraw";
        var payload = new EdgeConsentSubmissionRequest(
            new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value),
            "ICF-PORTAL", "v1.0", "en-US", compToken, livenessToken,
            "I consent", BeaconIntegrationHostSupport.SampleDigest);

        IGxPMerkleAuditService audit = _backendHost.Services.GetRequiredService<IGxPMerkleAuditService>();
        int baselineAuditCount = (await audit.GetChainAsync(tenantKey, cancellationToken: ct)).Count;

        HttpResponseMessage missingConsent = await client.PostAsJsonAsync(consentPath, payload, ct);
        missingConsent.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await missingConsent.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");
        (await audit.GetChainAsync(tenantKey, cancellationToken: ct)).Count.Should().Be(baselineAuditCount);

        HttpResponseMessage missingWithdraw = await client.PostAsJsonAsync(withdrawPath, new { Reason = "Withdraw" }, ct);
        missingWithdraw.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await missingWithdraw.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");
        (await audit.GetChainAsync(tenantKey, cancellationToken: ct)).Count.Should().Be(baselineAuditCount);

        string staffSecretToken = TestSecurityContext.CreateSigToken(
            participantKey.ToString(),
            consentPath,
            "beacon.consent.capture",
            roles: ["participant"],
            secret: TestSecurityContext.GatewaySecret);
        using (var req = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(payload) })
        {
            req.Headers.Add(GatewayHeaders.SigToken, staffSecretToken);
            (await client.SendAsync(req, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        string wrongActionToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(
            client, password, withdrawPath, "beacon.consent.withdraw", ct);
        using (var req = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(payload) })
        {
            req.Headers.Add(GatewayHeaders.SigToken, wrongActionToken);
            (await client.SendAsync(req, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        string wrongSubjectToken = TestSecurityContext.CreateSigToken(
            ClinicalParticipantId.New().ToString(),
            consentPath,
            "beacon.consent.capture",
            roles: ["participant"],
            secret: TestSecurityContext.BeaconPortalSignatureSecret);
        using (var req = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(payload) })
        {
            req.Headers.Add(GatewayHeaders.SigToken, wrongSubjectToken);
            (await client.SendAsync(req, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        string expiredToken = TestSecurityContext.CreateSigToken(
            participantKey.ToString(),
            consentPath,
            "beacon.consent.capture",
            roles: ["participant"],
            issuedAt: SystemClock.Instance.UtcNow.AddMinutes(-5),
            secret: TestSecurityContext.BeaconPortalSignatureSecret);
        using (var req = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(payload) })
        {
            req.Headers.Add(GatewayHeaders.SigToken, expiredToken);
            (await client.SendAsync(req, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        (await audit.GetChainAsync(tenantKey, cancellationToken: ct)).Count.Should().Be(baselineAuditCount);

        string validToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(
            client, password, consentPath, "beacon.consent.capture", ct);
        using var firstReq = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(payload) };
        firstReq.Headers.Add(GatewayHeaders.SigToken, validToken);
        (await client.SendAsync(firstReq, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var replayReq = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(payload) };
        replayReq.Headers.Add(GatewayHeaders.SigToken, validToken);
        (await client.SendAsync(replayReq, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// Verifies participant signature verification rejects bad passwords and non-participant actions and enforces rate limits.
    /// </summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantSignatureVerification_RejectsBadCredentialsAndNonParticipantActions_AndEnforcesRateLimit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        const string password = "participant-rate-pass-3!"; // # pragma: allowlist secret

        BeaconIntegrationHostSupport.RegisterCredential(_factory, tenantKey, participantKey, password, "Rate Limited Participant");
        using HttpClient client = BeaconIntegrationHostSupport.CreateParticipantClient(
            _factory, tenantKey, studyKey, participantKey, "Rate Limited Participant");

        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";

        HttpResponseMessage badPassword = await client.PostAsJsonAsync(
            "/api/v1/participant/auth/signature-verification",
            new ParticipantSignatureVerificationRequest(null, "wrong-password", null, consentPath, "beacon.consent.capture", null),
            ct);
        badPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        HttpResponseMessage staffAction = await client.PostAsJsonAsync(
            "/api/v1/participant/auth/signature-verification",
            new ParticipantSignatureVerificationRequest(null, password, null, $"/api/v1/beacon/studies/{studyKey}/templates", "beacon.template.pin", null),
            ct);
        staffAction.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        for (int i = 0; i < 3; i++)
        {
            HttpResponseMessage ok = await client.PostAsJsonAsync(
                "/api/v1/participant/auth/signature-verification",
                new ParticipantSignatureVerificationRequest(null, password, null, consentPath, "beacon.consent.capture", null),
                ct);
            ok.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        HttpResponseMessage throttled = await client.PostAsJsonAsync(
            "/api/v1/participant/auth/signature-verification",
            new ParticipantSignatureVerificationRequest(null, password, null, consentPath, "beacon.consent.capture", null),
            ct);
        throttled.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    /// <summary>
    /// Verifies Keycloak token endpoint verification succeeds on matching <c>sub</c>, revokes ephemeral session,
    /// and rejects mismatched <c>sub</c>.
    /// </summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantSignatureVerification_WithMockedKeycloakTokenEndpoint_SucceedsAndRejectsMismatchedSub()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        ClinicalParticipantId wrongSubjectKey = ClinicalParticipantId.New();
        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        bool logoutInvoked = false;

        using var keycloakHandler = new MockKeycloakHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/logout", StringComparison.Ordinal))
            {
                logoutInvoked = true;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }

            string body = req.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            string returnedSub = body.Contains("wrong-sub-pass", StringComparison.Ordinal)
                ? wrongSubjectKey.ToString()
                : participantKey.ToString();
            string jwt = BeaconIntegrationHostSupport.MintOidcJwt(
                sub: returnedSub,
                tenantId: tenantKey.ToString(),
                audience: BeaconPortalAuthOptions.DefaultOidcAudience,
                azp: ParticipantSignatureCredentialOptions.DefaultClientId,
                roles: ["participant"]);

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { access_token = jwt, refresh_token = "mock-refresh-token" }),
                    Encoding.UTF8,
                    "application/json"),
            });
        });

        using WebApplicationFactory<BeaconPortalEntryPoint> keycloakPortalFactory = new WebApplicationFactory<BeaconPortalEntryPoint>()
            .WithWebHostBuilder(builder => builder
                .UseTestBeaconPortalKeys()
                .UseSetting("OIDC_TOKEN_ENDPOINT", $"{BeaconIntegrationHostSupport.TestOidcIssuer}/protocol/openid-connect/token")
                .ConfigureTestServices(services =>
                {
                    services.Configure<BeaconPortalAuthOptions>(options =>
                    {
                        options.OidcValidIssuer = BeaconIntegrationHostSupport.TestOidcIssuer;
                        options.OidcSigningKey = BeaconIntegrationHostSupport.TestOidcSigningKey;
                        options.OidcAudience = BeaconPortalAuthOptions.DefaultOidcAudience;
                    });
                    services.AddHttpClient<KeycloakParticipantCredentialVerifier>()
                        .ConfigurePrimaryHttpMessageHandler(() => keycloakHandler);
                }));

        string bearerJwt = BeaconIntegrationHostSupport.MintOidcJwt(
            sub: participantKey.ToString(),
            tenantId: tenantKey.ToString(),
            audience: BeaconPortalAuthOptions.DefaultOidcAudience,
            azp: "cadence-participant",
            roles: ["participant"]);

        using HttpClient client = keycloakPortalFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerJwt);

        HttpResponseMessage okResponse = await client.PostAsJsonAsync(
            ParticipantSignatureVerificationEndpoints.Path,
            new ParticipantSignatureVerificationRequest(null, "good-pass", "654321", consentPath, "beacon.consent.capture", null),
            ct);
        okResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        ParticipantSignatureTokenResponse? issued = await okResponse.Content.ReadFromJsonAsync<ParticipantSignatureTokenResponse>(ct);
        issued.Should().NotBeNull();
        issued!.SigToken.Should().NotBeNullOrWhiteSpace();
        logoutInvoked.Should().BeTrue();

        HttpResponseMessage mismatchResponse = await client.PostAsJsonAsync(
            ParticipantSignatureVerificationEndpoints.Path,
            new ParticipantSignatureVerificationRequest(null, "wrong-sub-pass", null, consentPath, "beacon.consent.capture", null),
            ct);
        mismatchResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await mismatchResponse.Content.ReadAsStringAsync(ct)).Should().Contain("INVALID_CREDENTIALS");
    }

    /// <summary>
    /// Verifies two independent portal replicas sharing a mediated backend sig-token store reject cross-replica replay with 401.
    /// </summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task CrossReplicaSigTokenReplay_TwoPortalReplicasSharingPlatformHost_RejectsReplayWith401()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        const string password = "cross-replica-pass-1!"; // pragma: allowlist secret

        await BeaconIntegrationHostSupport.PinTemplateAsync(_backendHost, tenantKey, studyKey, ct);

        using WebApplicationFactory<BeaconPortalEntryPoint> replicaA = BeaconIntegrationHostSupport.CreatePortalFactory(
            new WebApplicationFactory<BeaconPortalEntryPoint>(), _backendHost, configureOidc: false, enableMediatedSigTokenStore: true);
        using WebApplicationFactory<BeaconPortalEntryPoint> replicaB = BeaconIntegrationHostSupport.CreatePortalFactory(
            new WebApplicationFactory<BeaconPortalEntryPoint>(), _backendHost, configureOidc: false, enableMediatedSigTokenStore: true);

        BeaconIntegrationHostSupport.RegisterCredential(replicaA, tenantKey, participantKey, password, "Cross Replica Participant");

        HmacParticipantTokenValidator validatorA = BeaconIntegrationHostSupport.GetHmacValidator(replicaA);
        string bearerToken = validatorA.IssueParticipantToken(
            new EdgeTenantId(tenantKey.Value),
            new EdgeParticipantId(participantKey.Value),
            "Cross Replica Participant",
            studyKey.ToString());

        using HttpClient clientA = replicaA.CreateClient();
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        using HttpClient clientB = replicaB.CreateClient();
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        string compToken = await BeaconIntegrationHostSupport.ObtainComprehensionTokenAsync(
            clientA, tenantKey, studyKey, participantKey, ct);
        string livenessToken = BeaconIntegrationHostSupport.IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey);
        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string sigToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(
            clientA, password, consentPath, "beacon.consent.capture", ct);

        var consentPayload = new EdgeConsentSubmissionRequest(
            new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
            new EdgeParticipantId(participantKey.Value), "ICF-PORTAL", "v1.0", "en-US",
            compToken, livenessToken, "I consent across replicas", BeaconIntegrationHostSupport.SampleDigest);

        using var reqA = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(consentPayload) };
        reqA.Headers.Add(GatewayHeaders.SigToken, sigToken);
        HttpResponseMessage resA = await clientA.SendAsync(reqA, ct);
        resA.StatusCode.Should().Be(HttpStatusCode.OK);

        using var reqB = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(consentPayload) };
        reqB.Headers.Add(GatewayHeaders.SigToken, sigToken);
        HttpResponseMessage resB = await clientB.SendAsync(reqB, ct);
        resB.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await resB.Content.ReadAsStringAsync(ct)).Should().Contain(ParticipantSigTokenVerifier.ReauthenticationRequired);
    }

    /// <summary>
    /// Verifies the internal sig-token consume endpoint rejects unsigned, staff-signed, body-tampered,
    /// and out-of-window retention requests.
    /// </summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task InternalSigTokenConsumeEndpoint_RejectsUnsignedAndStaffSignedRequests()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var payload = new EdgeSigTokenConsumeRequest([new EdgeSigTokenConsumeItem("jti-test-1", SystemClock.Instance.UtcNow.AddMinutes(1))]);

        using HttpClient anonClient = _backendHost.CreateClient();
        HttpResponseMessage unsignedResponse = await anonClient.PostAsJsonAsync(BeaconInternalEdgeProtocol.SigTokenConsumePath, payload, ct);
        unsignedResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpClient staffClient = _backendHost.CreateSignedClient(new GatewayIdentity(
            UserId: "staff-sig-consume-check",
            Roles: ["crc"],
            SiteIds: ["SITE-01"],
            TenantId: ClinicalTenantId.New().ToString(),
            StudyIds: ["*"]));
        HttpResponseMessage staffResponse = await staffClient.PostAsJsonAsync(BeaconInternalEdgeProtocol.SigTokenConsumePath, payload, ct);
        staffResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        byte[] keyBytes = Encoding.UTF8.GetBytes(TestSecurityContext.BeaconEdgeInternalKey);
        string tenantId = ClinicalTenantId.New().ToString();
        string participantId = ClinicalParticipantId.New().ToString();
        string encodedDisplayName = BeaconInternalEdgeProtocol.EncodeDisplayName("Signed Participant");
        long ts = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        byte[] signedBodyBytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        string validNonce = BeaconInternalEdgeProtocol.GenerateNonce();
        string validSig = BeaconInternalEdgeProtocol.ComputeSignature(
            keyBytes,
            HttpMethod.Post.Method,
            BeaconInternalEdgeProtocol.SigTokenConsumePath,
            ts,
            validNonce,
            tenantId,
            participantId,
            string.Empty,
            encodedDisplayName,
            verifiedSigTokenId: null,
            bodySha256Hex: BeaconInternalEdgeProtocol.ComputeBodySha256Hex(signedBodyBytes));

        var tamperedPayload = new EdgeSigTokenConsumeRequest([new EdgeSigTokenConsumeItem("jti-tampered-999", SystemClock.Instance.UtcNow.AddMinutes(1))]);
        byte[] tamperedBytes = JsonSerializer.SerializeToUtf8Bytes(tamperedPayload);
        using HttpRequestMessage tamperedReq = CreateSignedConsumeRequest(tamperedBytes, tenantId, participantId, ts, validNonce, validSig);
        HttpResponseMessage tamperedResponse = await anonClient.SendAsync(tamperedReq, ct);
        tamperedResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Minor backward clock skew (-5s, within MaxClockSkew) is tolerated and clamped to a brief retention window.
        var minorSkewPayload = new EdgeSigTokenConsumeRequest([new EdgeSigTokenConsumeItem("jti-minor-skew-1", SystemClock.Instance.UtcNow.AddSeconds(-5))]);
        byte[] minorSkewBytes = JsonSerializer.SerializeToUtf8Bytes(minorSkewPayload);
        string minorSkewNonce = BeaconInternalEdgeProtocol.GenerateNonce();
        string minorSkewSig = BeaconInternalEdgeProtocol.ComputeSignature(
            keyBytes, HttpMethod.Post.Method, BeaconInternalEdgeProtocol.SigTokenConsumePath, ts, minorSkewNonce,
            tenantId, participantId, string.Empty, encodedDisplayName, verifiedSigTokenId: null,
            bodySha256Hex: BeaconInternalEdgeProtocol.ComputeBodySha256Hex(minorSkewBytes));
        using HttpRequestMessage minorSkewReq = CreateSignedConsumeRequest(minorSkewBytes, tenantId, participantId, ts, minorSkewNonce, minorSkewSig);
        HttpResponseMessage minorSkewResponse = await anonClient.SendAsync(minorSkewReq, ct);
        minorSkewResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        // Retention older than now - MaxClockSkew (-90s) is still rejected with 400 INVALID_SIG_TOKEN_RETENTION.
        var pastPayload = new EdgeSigTokenConsumeRequest([new EdgeSigTokenConsumeItem("jti-past-1", SystemClock.Instance.UtcNow.AddSeconds(-90))]);
        byte[] pastBytes = JsonSerializer.SerializeToUtf8Bytes(pastPayload);
        string pastNonce = BeaconInternalEdgeProtocol.GenerateNonce();
        string pastSig = BeaconInternalEdgeProtocol.ComputeSignature(
            keyBytes, HttpMethod.Post.Method, BeaconInternalEdgeProtocol.SigTokenConsumePath, ts, pastNonce,
            tenantId, participantId, string.Empty, encodedDisplayName, verifiedSigTokenId: null,
            bodySha256Hex: BeaconInternalEdgeProtocol.ComputeBodySha256Hex(pastBytes));
        using HttpRequestMessage pastReq = CreateSignedConsumeRequest(pastBytes, tenantId, participantId, ts, pastNonce, pastSig);
        HttpResponseMessage pastResponse = await anonClient.SendAsync(pastReq, ct);
        pastResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await pastResponse.Content.ReadAsStringAsync(ct)).Should().Contain("INVALID_SIG_TOKEN_RETENTION");

        var farFuturePayload = new EdgeSigTokenConsumeRequest([new EdgeSigTokenConsumeItem("jti-far-1", SystemClock.Instance.UtcNow.AddMinutes(10))]);
        byte[] farFutureBytes = JsonSerializer.SerializeToUtf8Bytes(farFuturePayload);
        string farFutureNonce = BeaconInternalEdgeProtocol.GenerateNonce();
        string farFutureSig = BeaconInternalEdgeProtocol.ComputeSignature(
            keyBytes, HttpMethod.Post.Method, BeaconInternalEdgeProtocol.SigTokenConsumePath, ts, farFutureNonce,
            tenantId, participantId, string.Empty, encodedDisplayName, verifiedSigTokenId: null,
            bodySha256Hex: BeaconInternalEdgeProtocol.ComputeBodySha256Hex(farFutureBytes));
        using HttpRequestMessage farFutureReq = CreateSignedConsumeRequest(farFutureBytes, tenantId, participantId, ts, farFutureNonce, farFutureSig);
        HttpResponseMessage farFutureResponse = await anonClient.SendAsync(farFutureReq, ct);
        farFutureResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await farFutureResponse.Content.ReadAsStringAsync(ct)).Should().Contain("INVALID_SIG_TOKEN_RETENTION");
    }

    private static HttpRequestMessage CreateSignedConsumeRequest(
        byte[] bodyBytes,
        string tenantId,
        string participantId,
        long timestamp,
        string nonce,
        string signature)
    {
        var content = new ByteArrayContent(bodyBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        var request = new HttpRequestMessage(HttpMethod.Post, BeaconInternalEdgeProtocol.SigTokenConsumePath)
        {
            Content = content,
        };
        request.Headers.Add(BeaconInternalEdgeProtocol.TenantIdHeader, tenantId);
        request.Headers.Add(BeaconInternalEdgeProtocol.SubjectHeader, participantId);
        request.Headers.Add(BeaconInternalEdgeProtocol.StudiesHeader, string.Empty);
        request.Headers.Add(BeaconInternalEdgeProtocol.DisplayNameHeader, BeaconInternalEdgeProtocol.EncodeDisplayName("Signed Participant"));
        request.Headers.Add(BeaconInternalEdgeProtocol.TimestampHeader, timestamp.ToString());
        request.Headers.Add(BeaconInternalEdgeProtocol.NonceHeader, nonce);
        request.Headers.Add(BeaconInternalEdgeProtocol.SignatureHeader, signature);
        return request;
    }

    private sealed class MockKeycloakHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
