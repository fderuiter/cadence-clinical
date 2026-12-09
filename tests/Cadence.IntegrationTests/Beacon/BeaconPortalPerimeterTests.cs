using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon.Contracts;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.IntegrationTests.Beacon;

public sealed class BeaconPortalPerimeterTests : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IDisposable
{
    private const string SampleDigest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret

    private static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["q1"] = "voluntary",
        ["q2"] = "withdraw-anytime",
    };

    private readonly WebApplicationFactory<BeaconPortalEntryPoint> _factory;

    public BeaconPortalPerimeterTests(WebApplicationFactory<BeaconPortalEntryPoint> factory)
    {
        _factory = factory.WithWebHostBuilder(builder => builder.UseTestBeaconPortalKeys());
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void BeaconPortalAssembly_HasZeroReferencesToStaffOrAllocateAssemblies()
    {
        string[] referenced = typeof(BeaconPortalEntryPoint).Assembly
            .GetReferencedAssemblies()
            .Select(static a => a.Name ?? string.Empty)
            .ToArray();

        string[] forbiddenPrefixes =
        [
            "Cadence.Platform.Host",
            "Cadence.Products.Allocate",
            "Cadence.Products.Atlas",
            "Cadence.Products.Blueprint",
            "Cadence.Products.Assure",
            "Cadence.Products.Vigil",
            "Cadence.Products.Lens",
            "Cadence.Workspace",
            "Microsoft.EntityFrameworkCore",
            "Npgsql",
        ];

        foreach (string forbidden in forbiddenPrefixes)
        {
            referenced.Should().NotContain(
                name => name.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase),
                "Cadence.Beacon.Portal must remain physically isolated from staff, blinding, and database assemblies");
        }
    }

    [Theory]
    [InlineData("/healthz/live")]
    [InlineData("/healthz/ready")]
    [InlineData("/status")]
    [KernelRule("K-SCOPE-1")]
    public async Task AnonymousHealthAndStatusRoutes_ReturnOk(string path)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = _factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync(path, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/api/v1/beacon/studies/00000000-0000-0000-0000-000000000001/templates")]
    [InlineData("/api/v1/core/modules")]
    [InlineData("/api/v1/allocate/randomizations")]
    [InlineData("/api/v1/atlas/sites")]
    [KernelRule("K-SCOPE-1")]
    public async Task StaffAndBlindingRoutes_ArePhysicallyBlockedEvenWithValidParticipantToken(string staffRoute)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = _factory.CreateClient();
        var validator = (HmacParticipantTokenValidator)_factory.Services.GetRequiredService<IParticipantTokenValidator>();
        string token = validator.IssueParticipantToken(ClinicalTenantId.New(), ClinicalParticipantId.New());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response = await client.GetAsync(staffRoute, ct);

        response.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantRoutes_RejectMissingAndNonParticipantStaffTokens()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = _factory.CreateClient();
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        HttpResponseMessage unauthenticated = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        unauthenticated.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // A staff gateway token is NOT a valid participant-edge credential.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "staff-jwt-token-not-participant");
        HttpResponseMessage staffRejected = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        staffRejected.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task ParticipantEndToEnd_OutOfScopeDenied_DuplicateReplayDeduplicated_AndWithdrawalBlocksReplay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        ClinicalParticipantId otherParticipantKey = ClinicalParticipantId.New();
        const string password = "participant-stepup-pass-1!";

        await PinTemplateAsync(tenantKey, studyKey, ct);
        RegisterCredential(tenantKey, participantKey, password, "Jane Participant");

        using HttpClient client = CreateParticipantClient(tenantKey, participantKey, "Jane Participant");

        string comprehensionToken = await ObtainComprehensionTokenAsync(client, tenantKey, studyKey, participantKey, ct);
        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string livenessToken = IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey);

        // Out-of-scope participant consent submission is rejected with 403 even with a valid step-up token.
        string outOfScopeSigToken = await ObtainStepUpTokenAsync(client, password, consentPath, "beacon.consent.capture", ct);
        using var outOfScopeReq = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, otherParticipantKey,
                "ICF-PORTAL", "v1.0", "en-US", comprehensionToken, livenessToken,
                "I consent", SampleDigest)),
        };
        outOfScopeReq.Headers.Add(GatewayHeaders.SigToken, outOfScopeSigToken);
        HttpResponseMessage outOfScope = await client.SendAsync(outOfScopeReq, ct);
        outOfScope.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Valid participant consent capture with step-up X-Sig-Token, signed comprehension, and signed liveness succeeds.
        string consentSigToken = await ObtainStepUpTokenAsync(client, password, consentPath, "beacon.consent.capture", ct);
        using var consentReq = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-PORTAL", "v1.0", "en-US", comprehensionToken, livenessToken,
                "I consent", SampleDigest)),
        };
        consentReq.Headers.Add(GatewayHeaders.SigToken, consentSigToken);
        HttpResponseMessage consentResponse = await client.SendAsync(consentReq, ct);
        consentResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        ParticipantConsentConfirmation? confirmation = await consentResponse.Content.ReadFromJsonAsync<ParticipantConsentConfirmation>(ct);
        confirmation.Should().NotBeNull();
        confirmation!.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        confirmation.AuditBlockHash.Should().NotBeNullOrWhiteSpace();

        // Verify Part 11 signature audit trail recorded the participant signing event.
        IGxPMerkleAuditService audit = _factory.Services.GetRequiredService<IGxPMerkleAuditService>();
        audit.GetChain(tenantKey).Should().Contain(e =>
            e.Action == "ESIGN" && e.ActorId == participantKey.ToString());

        // Duplicate offline replay returns 201 then 200 with the exact same ReceiptId.
        var envelope = new OfflineSubmissionEnvelope(
            "idem-portal-001",
            "v1.0",
            participantKey,
            new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            "sha256:portal-ecoa-1",
            "en-US");

        HttpResponseMessage firstReplay = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/offline-submissions", envelope, ct);
        firstReplay.StatusCode.Should().Be(HttpStatusCode.Created);
        OfflineSubmissionResult? firstBody = await firstReplay.Content.ReadFromJsonAsync<OfflineSubmissionResult>(ct);

        HttpResponseMessage secondReplay = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/offline-submissions", envelope, ct);
        secondReplay.StatusCode.Should().Be(HttpStatusCode.OK);
        OfflineSubmissionResult? secondBody = await secondReplay.Content.ReadFromJsonAsync<OfflineSubmissionResult>(ct);

        secondBody.Should().NotBeNull();
        secondBody!.WasDuplicateReplay.Should().BeTrue();
        secondBody.ReceiptId.Should().Be(firstBody!.ReceiptId);

        using HttpResponseMessage changedReplay = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/offline-submissions",
            envelope with { CapturedAtUtc = envelope.CapturedAtUtc.AddSeconds(1) }, ct);
        changedReplay.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Withdraw consent with step-up X-Sig-Token and verify subsequent replayed offline submission is denied with 403.
        string withdrawPath = $"/api/v1/participant/studies/{studyKey}/consent/withdraw";
        string withdrawSigToken = await ObtainStepUpTokenAsync(client, password, withdrawPath, "beacon.consent.withdraw", ct);
        using var withdrawReq = new HttpRequestMessage(HttpMethod.Post, withdrawPath)
        {
            Content = JsonContent.Create(new { Reason = "Participant opted out" }),
        };
        withdrawReq.Headers.Add(GatewayHeaders.SigToken, withdrawSigToken);
        HttpResponseMessage withdrawResponse = await client.SendAsync(withdrawReq, ct);
        withdrawResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        ParticipantEligibilityStatus? withdrawn = await withdrawResponse.Content.ReadFromJsonAsync<ParticipantEligibilityStatus>(ct);
        withdrawn!.IsWithdrawn.Should().BeTrue();
        withdrawn.PriorSignedEvidenceCount.Should().Be(1);

        HttpResponseMessage postWithdrawReplay = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/offline-submissions",
            envelope,
            ct);
        postWithdrawReplay.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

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
        const string password = "participant-stepup-pass-2!";

        await PinTemplateAsync(tenantKey, studyKey, ct);
        RegisterCredential(tenantKey, participantKey, password, "StepUp Participant");

        using HttpClient client = CreateParticipantClient(tenantKey, participantKey, "StepUp Participant");
        string compToken = await ObtainComprehensionTokenAsync(client, tenantKey, studyKey, participantKey, ct);
        string livenessToken = IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey);

        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string withdrawPath = $"/api/v1/participant/studies/{studyKey}/consent/withdraw";
        var payload = new ParticipantConsentSubmissionRequest(
            tenantKey, studyKey, siteKey, participantKey,
            "ICF-PORTAL", "v1.0", "en-US", compToken, livenessToken,
            "I consent", SampleDigest);

        IGxPMerkleAuditService audit = _factory.Services.GetRequiredService<IGxPMerkleAuditService>();
        int baselineAuditCount = audit.GetChain(tenantKey).Count;

        // 1. Missing X-Sig-Token on consent -> 401 REAUTHENTICATION_REQUIRED, zero state/audit writes.
        HttpResponseMessage missingConsent = await client.PostAsJsonAsync(consentPath, payload, ct);
        missingConsent.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await missingConsent.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");
        audit.GetChain(tenantKey).Count.Should().Be(baselineAuditCount);

        // 2. Missing X-Sig-Token on withdraw -> 401 REAUTHENTICATION_REQUIRED.
        HttpResponseMessage missingWithdraw = await client.PostAsJsonAsync(withdrawPath, new { Reason = "Withdraw" }, ct);
        missingWithdraw.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await missingWithdraw.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");
        audit.GetChain(tenantKey).Count.Should().Be(baselineAuditCount);

        // 3. Staff GATEWAY_SECRET-signed X-Sig-Token must be rejected on Beacon.Portal (cryptographic secret isolation).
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

        // 4. Wrong-action X-Sig-Token (minted for withdraw, used on consent) -> 401.
        string wrongActionToken = await ObtainStepUpTokenAsync(client, password, withdrawPath, "beacon.consent.withdraw", ct);
        using (var req = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(payload) })
        {
            req.Headers.Add(GatewayHeaders.SigToken, wrongActionToken);
            (await client.SendAsync(req, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 5. Wrong-subject X-Sig-Token -> 401.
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

        // 6. Expired X-Sig-Token -> 401.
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

        // Zero audit writes occurred across all failed step-up attempts.
        audit.GetChain(tenantKey).Count.Should().Be(baselineAuditCount);

        // 7. Valid X-Sig-Token succeeds once, and replaying the exact same X-Sig-Token fails with 401.
        string validToken = await ObtainStepUpTokenAsync(client, password, consentPath, "beacon.consent.capture", ct);
        using var firstReq = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(payload) };
        firstReq.Headers.Add(GatewayHeaders.SigToken, validToken);
        (await client.SendAsync(firstReq, ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var replayReq = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(payload) };
        replayReq.Headers.Add(GatewayHeaders.SigToken, validToken);
        (await client.SendAsync(replayReq, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantSignatureVerification_RejectsBadCredentialsAndNonParticipantActions_AndEnforcesRateLimit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        const string password = "participant-rate-pass-3!";

        RegisterCredential(tenantKey, participantKey, password, "Rate Limited Participant");
        using HttpClient client = CreateParticipantClient(tenantKey, participantKey, "Rate Limited Participant");

        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";

        // Invalid password -> 401.
        HttpResponseMessage badPassword = await client.PostAsJsonAsync(
            "/api/v1/participant/auth/signature-verification",
            new ParticipantSignatureVerificationRequest(null, "wrong-password", null, consentPath, "beacon.consent.capture", null),
            ct);
        badPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Non-participant action path -> 400.
        HttpResponseMessage staffAction = await client.PostAsJsonAsync(
            "/api/v1/participant/auth/signature-verification",
            new ParticipantSignatureVerificationRequest(null, password, null, $"/api/v1/beacon/studies/{studyKey}/templates", "beacon.template.pin", null),
            ct);
        staffAction.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Note: badPassword and staffAction already hit the per-subject rate limiter (2 of 5 requests).
        // Issue remaining 3 requests within the 1-minute window, then the 6th total request must return 429 TooManyRequests.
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

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task BeaconPortal_ProductionBoot_PassesWithMediatedDurableStore_AndFailsWithNonDurableReplayCache()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        // Default wiring registers MediatedSigTokenUseStore (IDurableSigTokenUseStore), so Production boot succeeds.
        using WebApplicationFactory<BeaconPortalEntryPoint> prodFactory = new WebApplicationFactory<BeaconPortalEntryPoint>()
            .WithWebHostBuilder(builder => builder
                .UseEnvironment("Production")
                .UseTestBeaconPortalKeys());
        using HttpClient client = prodFactory.CreateClient();
        HttpResponseMessage ready = await client.GetAsync("/healthz/ready", ct);
        ready.StatusCode.Should().Be(HttpStatusCode.OK);

        // Replacing ISigTokenUseStore with non-durable ReplayCache must fail fast in Production via SigTokenUseStoreStartupCheck.
        using WebApplicationFactory<BeaconPortalEntryPoint> nonDurableFactory = new WebApplicationFactory<BeaconPortalEntryPoint>()
            .WithWebHostBuilder(builder => builder
                .UseEnvironment("Production")
                .UseTestBeaconPortalKeys()
                .ConfigureTestServices(services =>
                {
                    services.RemoveAll<ISigTokenUseStore>();
                    services.AddSingleton<ISigTokenUseStore>(sp => new ReplayCache(sp.GetRequiredService<IClock>()));
                }));

        Action bootNonDurable = () => nonDurableFactory.CreateClient();
        bootNonDurable.Should().Throw<InvalidOperationException>()
            .WithMessage("*process memory*");
    }

    private async Task PinTemplateAsync(ClinicalTenantId tenantKey, ClinicalStudyId studyKey, CancellationToken ct)
    {
        IBeaconConsentService consentService = _factory.Services.GetRequiredService<IBeaconConsentService>();
        var staffCaller = new GxPCallerContext(
            "crc-portal-test",
            tenantKey,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-01"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null,
            "CRC Portal Test");

        await consentService.PinTemplateAsync(
            staffCaller,
            tenantKey,
            studyKey,
            new ConsentTemplateSummary("ICF-PORTAL", "v1.0", "en-US", "P-1.0", SampleDigest, 80, false, DateTimeOffset.UnixEpoch, DefaultAnswerKey),
            ct);
    }

    private void RegisterCredential(
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        string password,
        string displayName)
    {
        var verifier = (InMemoryParticipantCredentialVerifier)_factory.Services.GetRequiredService<IParticipantCredentialVerifier>();
        verifier.RegisterCredential(tenantKey, participantKey, password, displayName);
    }

    private HttpClient CreateParticipantClient(
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        string displayName)
    {
        var validator = (HmacParticipantTokenValidator)_factory.Services.GetRequiredService<IParticipantTokenValidator>();
        string token = validator.IssueParticipantToken(tenantKey, participantKey, displayName);
        HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<string> ObtainComprehensionTokenAsync(
        HttpClient client,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken ct)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/comprehension-attempts",
            new ParticipantComprehensionAttemptRequest(
                tenantKey, studyKey, participantKey, "ICF-PORTAL", "v1.0", "en-US", SampleDigest, DefaultAnswerKey),
            ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        ParticipantComprehensionAttemptOutcome? outcome = await response.Content.ReadFromJsonAsync<ParticipantComprehensionAttemptOutcome>(ct);
        outcome.Should().NotBeNull();
        outcome!.Passed.Should().BeTrue();
        outcome.AttestationToken.Should().NotBeNullOrWhiteSpace();
        return outcome.AttestationToken!;
    }

    private static async Task<string> ObtainStepUpTokenAsync(
        HttpClient client,
        string password,
        string action,
        string semanticAction,
        CancellationToken ct)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/participant/auth/signature-verification",
            new ParticipantSignatureVerificationRequest(null, password, null, action, semanticAction, null),
            ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        ParticipantSignatureTokenResponse? body = await response.Content.ReadFromJsonAsync<ParticipantSignatureTokenResponse>(ct);
        body.Should().NotBeNull();
        body!.SigToken.Should().NotBeNullOrWhiteSpace();
        return body.SigToken;
    }

    private static string IssueLivenessToken(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        ClinicalParticipantId participantKey,
        decimal score = 0.97m) =>
        BiometricLivenessTokenService.IssueToken(
            subjectPseudonym: participantKey.ToString(),
            antiSpoofScore: score,
            isLive: true,
            mode: BiometricLivenessTokenService.CameraMode,
            secret: TestSecurityContext.BiometricLivenessKeyBytes,
            now: SystemClock.Instance.UtcNow,
            tenantId: tenantKey.ToString(),
            issuerId: participantKey.ToString(),
            studyId: studyKey.ToString(),
            siteId: siteKey.ToString());
}
