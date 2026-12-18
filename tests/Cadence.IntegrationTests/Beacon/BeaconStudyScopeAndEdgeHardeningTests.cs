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
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Kernel.Time;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Endpoints;
using Cadence.Products.Beacon.Persistence;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.IntegrationTests.Beacon;

/// <summary>
/// End-to-end integration tests for unified participant and staff study-scope filters,
/// multilingual Unicode display names across both <see cref="BeaconInternalParticipantClient"/>
/// and <see cref="MediatedSigTokenUseStore"/>, and trusted-proxy <c>UseForwardedHeaders</c>
/// rate-limit partitioning on <c>Cadence.Beacon.Portal</c>.
/// </summary>
public sealed class BeaconStudyScopeAndEdgeHardeningTests : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IDisposable
{
    private const string SampleDigest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret

    private static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey =
        new Dictionary<string, string>(StringComparer.Ordinal) { ["q1"] = "voluntary" };

    private static readonly string ValidPngFrameBase64 = Convert.ToBase64String(
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
    ]);

    private readonly List<GxPSignatureRequest> _capturedSignatureRequests = [];
    private readonly WebApplicationFactory<Cadence.Platform.Host.Program> _platformFactory;
    private readonly WebApplicationFactory<BeaconPortalEntryPoint> _portalFactory;

    public BeaconStudyScopeAndEdgeHardeningTests(WebApplicationFactory<BeaconPortalEntryPoint> factory)
    {
        _platformFactory = CreatePlatformHostFactory(_capturedSignatureRequests);
        _portalFactory = factory.WithWebHostBuilder(builder => builder
            .UseTestBeaconPortalKeys()
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", $"http://localhost{BeaconInternalEdgeProtocol.SigTokenConsumePath}")
            .ConfigureTestServices(services =>
            {
                services.AddHttpClient<BeaconInternalParticipantClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => _platformFactory.Server.CreateHandler());
                services.AddHttpClient(MediatedSigTokenUseStore.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => _platformFactory.Server.CreateHandler());
            }));
    }

    public void Dispose()
    {
        _portalFactory.Dispose();
        _platformFactory.Dispose();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantStudyScopeFilters_DenyAll11BffInternalAndDirectStudyRoutes_WithoutConsumingStepUpSigTokens()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId assignedStudy = ClinicalStudyId.New();
        ClinicalStudyId targetStudy = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        const string password = "ScopeTest!Password99"; // pragma: allowlist secret

        await SeedTemplateAsync(tenantKey, targetStudy, ct);
        RegisterCredential(tenantKey, participantKey, password, "Scoped Participant");

        HmacParticipantTokenValidator validator = GetHmacValidator();
        // Token assigned only to assignedStudy (NOT targetStudy).
        string mismatchedBearer = validator.IssueParticipantToken(
            new EdgeTenantId(tenantKey.Value),
            new EdgeParticipantId(participantKey.Value),
            "Scoped Participant",
            assignedStudy.ToString());

        using HttpClient portalClient = _portalFactory.CreateClient();
        portalClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", mismatchedBearer);

        // 1. /api/v1/participant/context remains accessible for hydration even without targetStudy.
        HttpResponseMessage contextResp = await portalClient.GetAsync("/api/v1/participant/context", ct);
        contextResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Obtain valid step-up sig tokens for /consent, /consent/withdraw, /epro/submissions on targetStudy.
        string consentPath = $"/api/v1/participant/studies/{targetStudy}/consent";
        string withdrawPath = $"/api/v1/participant/studies/{targetStudy}/consent/withdraw";
        string eproPath = $"/api/v1/participant/studies/{targetStudy}/epro/submissions";
        string consentSigToken = await ObtainStepUpTokenAsync(portalClient, password, consentPath, "beacon.consent.capture", ct);
        string withdrawSigToken = await ObtainStepUpTokenAsync(portalClient, password, withdrawPath, "beacon.consent.withdraw", ct);
        string eproSigToken = await ObtainStepUpTokenAsync(portalClient, password, eproPath, "beacon.epro.submit", ct);

        // 2. All 11 BFF /api/v1/participant/studies/{targetStudy}/* routes MUST return 403 BEACON.SCOPE_DENIED.
        (HttpMethod Method, string Path, object? Body, string? SigToken)[] bffCalls =
        [
            (HttpMethod.Get, $"/api/v1/participant/studies/{targetStudy}/consent/template?locale=en-US", null, null),
            (HttpMethod.Post, $"/api/v1/participant/studies/{targetStudy}/consent/comprehension-attempts",
                new EdgeComprehensionAttemptRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", SampleDigest, DefaultAnswerKey), null),
            (HttpMethod.Post, $"/api/v1/participant/studies/{targetStudy}/consent/comprehension",
                new EdgeComprehensionAttemptRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", SampleDigest, DefaultAnswerKey), null),
            (HttpMethod.Post, $"/api/v1/participant/studies/{targetStudy}/consent/liveness",
                new EdgeParticipantLivenessRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value), [ValidPngFrameBase64], "blink"), null),
            (HttpMethod.Post, consentPath,
                new EdgeConsentSubmissionRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", "comp", "live", "I consent", SampleDigest), consentSigToken),
            (HttpMethod.Post, withdrawPath, new { Reason = "Withdraw" }, withdrawSigToken),
            (HttpMethod.Get, $"/api/v1/participant/studies/{targetStudy}/eligibility", null, null),
            (HttpMethod.Post, $"/api/v1/participant/studies/{targetStudy}/offline-submissions",
                new EdgeOfflineSubmissionEnvelope("idem-off-1", "v1.0", new EdgeParticipantId(participantKey.Value), SystemClock.Instance.UtcNow, SampleDigest, "en-US"), null),
            (HttpMethod.Get, $"/api/v1/participant/studies/{targetStudy}/offline-submissions", null, null),
            (HttpMethod.Post, eproPath,
                new EdgeEproSubmissionRequest(new EdgeParticipantId(participantKey.Value), "DIARY-01", "idem-epro-1", "v1.0", SystemClock.Instance.UtcNow, "{\"pain\":2}"), eproSigToken),
            (HttpMethod.Get, eproPath, null, null),
        ];

        foreach ((HttpMethod method, string path, object? body, string? sigToken) in bffCalls)
        {
            using var req = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                req.Content = JsonContent.Create(body);
            }

            if (sigToken is not null)
            {
                req.Headers.Add(GatewayHeaders.SigToken, sigToken);
            }

            HttpResponseMessage resp = await portalClient.SendAsync(req, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"BFF {method} {path} must fail closed with 403");
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.SCOPE_DENIED");
        }

        // Prove step-up sig token was NOT consumed when BFF study-scope filter denied the request:
        // Re-issuing a bearer token that DOES include targetStudy allows the exact same withdrawSigToken to be accepted!
        string authorizedBearer = validator.IssueParticipantToken(
            new EdgeTenantId(tenantKey.Value),
            new EdgeParticipantId(participantKey.Value),
            "Scoped Participant",
            targetStudy.ToString());
        using HttpClient authorizedClient = _portalFactory.CreateClient();
        authorizedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", authorizedBearer);
        using (var withdrawRetry = new HttpRequestMessage(HttpMethod.Post, withdrawPath) { Content = JsonContent.Create(new { Reason = "Withdraw" }) })
        {
            withdrawRetry.Headers.Add(GatewayHeaders.SigToken, withdrawSigToken);
            HttpResponseMessage retryResp = await authorizedClient.SendAsync(withdrawRetry, ct);
            retryResp.StatusCode.Should().Be(HttpStatusCode.OK, "unconsumed step-up token should still be valid once caller is authorized for the study");
        }

        // 3. All 11 internal /internal/v1/beacon/participant/studies/{targetStudy}/* routes MUST return 403 BEACON.SCOPE_DENIED
        //    when signed with HMAC edge key for an unassigned or wildcard study.
        using HttpClient platformClient = _platformFactory.CreateClient();
        (HttpMethod Method, string Path, object? Body)[] internalCalls =
        [
            (HttpMethod.Get, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent/template?locale=en-US", null),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent/comprehension-attempts",
                new EdgeComprehensionAttemptRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", SampleDigest, DefaultAnswerKey)),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent/comprehension",
                new EdgeComprehensionAttemptRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", SampleDigest, DefaultAnswerKey)),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent/liveness",
                new EdgeParticipantLivenessRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value), [ValidPngFrameBase64], "blink")),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent",
                new EdgeConsentSubmissionRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", "comp", "live", "I consent", SampleDigest)),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent/withdraw", new { Reason = "Withdraw" }),
            (HttpMethod.Get, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/eligibility", null),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/offline-submissions",
                new EdgeOfflineSubmissionEnvelope("idem-off-2", "v1.0", new EdgeParticipantId(participantKey.Value), SystemClock.Instance.UtcNow, SampleDigest, "en-US")),
            (HttpMethod.Get, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/offline-submissions", null),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/epro/submissions",
                new EdgeEproSubmissionRequest(new EdgeParticipantId(participantKey.Value), "DIARY-01", "idem-epro-2", "v1.0", SystemClock.Instance.UtcNow, "{\"pain\":2}")),
            (HttpMethod.Get, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/epro/submissions", null),
        ];

        foreach ((HttpMethod method, string path, object? body) in internalCalls)
        {
            using HttpRequestMessage signedReq = CreateSignedInternalRequest(
                method,
                path,
                tenantKey,
                participantKey,
                studiesHeader: "*",
                displayName: "Scoped Participant",
                body: body);
            HttpResponseMessage resp = await platformClient.SendAsync(signedReq, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"Internal {method} {path} must reject wildcard study with 403");
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.SCOPE_DENIED");
        }

        // 4. Direct MapBeaconParticipantEndpoints (/api/v1/participant/studies/{targetStudy}/*) enforces ParticipantScopeEndpointFilter study scope.
        await using WebApplication directApp = await StartDirectParticipantAppAsync(
            tenantKey,
            participantKey,
            assignedStudies: [assignedStudy.ToString()],
            ct);
        using HttpClient directUnassignedClient = directApp.GetTestClient();
        HttpResponseMessage directElig = await directUnassignedClient.GetAsync($"/api/v1/participant/studies/{targetStudy}/eligibility", ct);
        directElig.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await directElig.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.SCOPE_DENIED");

        HttpResponseMessage directEpro = await directUnassignedClient.GetAsync($"/api/v1/participant/studies/{targetStudy}/epro/submissions", ct);
        directEpro.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await directEpro.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.SCOPE_DENIED");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task StaffStudyScopeFilter_EnforcesCanAccessStudy_AcrossAllEightBeaconAndEproStaffRoutes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId targetStudy = ClinicalStudyId.New();
        ClinicalStudyId otherStudy = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        // Grant identical Beacon staff capabilities to BOTH callers so the ONLY difference is study assignment.
        using (IServiceScope grantScope = _platformFactory.Services.CreateScope())
        {
            IGxPAuthorityStore authorityStore = grantScope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();
            string[] capabilities =
            [
                "beacon.templates.write",
                "beacon.templates.read",
                "beacon.consent.manage",
                "beacon.consent.read",
                "beacon.epro.read",
            ];
            foreach (string cap in capabilities)
            {
                authorityStore.Grant(tenantKey, "crc-unassigned", cap);
                authorityStore.Grant(tenantKey, "crc-assigned", cap);
            }
        }

        // Staff caller assigned ONLY to otherStudy.
        using HttpClient unassignedStaff = _platformFactory.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-unassigned",
            Roles: ["crc", "pi"],
            SiteIds: ["SITE-01"],
            TenantId: tenantKey.ToString(),
            StudyIds: [otherStudy.ToString()]));

        // Staff caller assigned to targetStudy.
        using HttpClient assignedStaff = _platformFactory.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-assigned",
            Roles: ["crc", "pi"],
            SiteIds: ["SITE-01"],
            TenantId: tenantKey.ToString(),
            StudyIds: [targetStudy.ToString()]));

        var templatePayload = new ConsentTemplateSummary(
            "ICF-STAFF", "v1.0", "en-US", "P-1.0", SampleDigest, 80, false, DateTimeOffset.UnixEpoch, DefaultAnswerKey);

        (HttpMethod Method, string Path, object? Body, HttpStatusCode ExpectedAllowedStatus)[] staffCalls =
        [
            (HttpMethod.Post, $"/api/v1/beacon/studies/{targetStudy}/templates", templatePayload, HttpStatusCode.OK),
            (HttpMethod.Get, $"/api/v1/beacon/studies/{targetStudy}/templates", null, HttpStatusCode.OK),
            (HttpMethod.Post, $"/api/v1/beacon/studies/{targetStudy}/participants/{participantKey}/reconsent",
                new { TemplateCode = "ICF-STAFF", RequiredRevision = "v2.0", Reason = "Protocol amendment" }, HttpStatusCode.NoContent),
            (HttpMethod.Post, $"/api/v1/beacon/studies/{targetStudy}/participants/{participantKey}/revoke-eligibility",
                new { Reason = "Screen failure" }, HttpStatusCode.OK),
            (HttpMethod.Get, $"/api/v1/beacon/studies/{targetStudy}/participants/{participantKey}/eligibility", null, HttpStatusCode.OK),
            (HttpMethod.Get, $"/api/v1/beacon/studies/{targetStudy}/epro/submissions?participantKey={participantKey}", null, HttpStatusCode.OK),
            (HttpMethod.Get, $"/api/v1/beacon/studies/{targetStudy}/epro/quarantined", null, HttpStatusCode.OK),
            (HttpMethod.Get, $"/api/v1/beacon/studies/{targetStudy}/epro/defeated", null, HttpStatusCode.OK),
        ];

        JsonSerializerOptions snakeCaseJson = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

        // Unassigned staff -> 403 BEACON.SCOPE_DENIED on all 8 routes.
        foreach ((HttpMethod method, string path, object? body, _) in staffCalls)
        {
            using var req = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                req.Content = JsonContent.Create(body, options: snakeCaseJson);
            }

            HttpResponseMessage denied = await unassignedStaff.SendAsync(req, ct);
            denied.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"Unassigned staff {method} {path} must return 403");
            (await denied.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.SCOPE_DENIED");
        }

        // Assigned staff -> succeeds on all 8 routes.
        foreach ((HttpMethod method, string path, object? body, HttpStatusCode expectedStatus) in staffCalls)
        {
            using var req = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                req.Content = JsonContent.Create(body, options: snakeCaseJson);
            }

            HttpResponseMessage allowed = await assignedStaff.SendAsync(req, ct);
            string allowedBody = await allowed.Content.ReadAsStringAsync(ct);
            allowed.StatusCode.Should().Be(expectedStatus, $"Assigned staff {method} {path} must succeed (body: {allowedBody})");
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

        await SeedTemplateAsync(tenantKey, studyKey, ct);
        RegisterCredential(tenantKey, participantKey, password, displayName);

        HmacParticipantTokenValidator validator = GetHmacValidator();
        string bearerToken = validator.IssueParticipantToken(
            new EdgeTenantId(tenantKey.Value),
            new EdgeParticipantId(participantKey.Value),
            displayName,
            studyKey.ToString());

        using HttpClient client = _portalFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        // 1. Comprehension attempt via BeaconInternalParticipantClient (shared edge builder).
        HttpResponseMessage compResp = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/comprehension-attempts",
            new EdgeComprehensionAttemptRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeParticipantId(participantKey.Value),
                "ICF-MAIN", "v1.0", "en-US", SampleDigest, DefaultAnswerKey),
            ct);
        compResp.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeComprehensionAttemptOutcome? compOutcome = await compResp.Content.ReadFromJsonAsync<EdgeComprehensionAttemptOutcome>(ct);
        compOutcome!.Passed.Should().BeTrue();

        // 2. Step-up sig token + consent capture (exercises BOTH MediatedSigTokenUseStore and BeaconInternalParticipantClient).
        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string sigToken = await ObtainStepUpTokenAsync(client, password, consentPath, "beacon.consent.capture", ct);
        string livenessToken = BiometricLivenessTokenService.IssueToken(
            subjectPseudonym: participantKey.ToString(),
            antiSpoofScore: 0.97m,
            isLive: true,
            mode: BiometricLivenessTokenService.CameraMode,
            secret: TestSecurityContext.BiometricLivenessKeyBytes,
            now: SystemClock.Instance.UtcNow,
            tenantId: tenantKey.ToString(),
            issuerId: participantKey.ToString(),
            studyId: studyKey.ToString(),
            siteId: siteKey.ToString());

        using var consentReq = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US",
                compOutcome.AttestationToken!, livenessToken, "I voluntarily consent", SampleDigest)),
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
                compOutcome.AttestationToken!, livenessToken, "I voluntarily consent", SampleDigest)),
        };
        replayReq.Headers.Add(GatewayHeaders.SigToken, sigToken);
        HttpResponseMessage replayResp = await client.SendAsync(replayReq, ct);
        replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 3. Direct internal request with raw unencoded/malformed display name header (even with valid HMAC) fails closed with 401.
        using HttpClient platformClient = _platformFactory.CreateClient();
        string eligPath = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/eligibility";
        long nowUnix = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        const string malformedDisplayHeader = "Raw Unencoded Name";
        string sig = BeaconInternalEdgeProtocol.ComputeSignature(
            Encoding.UTF8.GetBytes(TestSecurityContext.BeaconEdgeInternalKey),
            "GET",
            eligPath,
            nowUnix,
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
        malformedReq.Headers.Add(BeaconInternalEdgeProtocol.SignatureHeader, sig);

        HttpResponseMessage malformedResp = await platformClient.SendAsync(malformedReq, ct);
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
                        .ConfigurePrimaryHttpMessageHandler(() => _platformFactory.Server.CreateHandler());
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
                        .ConfigurePrimaryHttpMessageHandler(() => _platformFactory.Server.CreateHandler());
                }));

    private static async Task<WebApplication> StartDirectParticipantAppAsync(
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        string[] assignedStudies,
        CancellationToken ct)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development,
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<IClock>(SystemClock.Instance);
        builder.Services.AddSingleton<IGxPClock>(new FakeGxPClock(SystemClock.Instance.UtcNow));
        builder.Services.AddCadenceCoreGxP();
        builder.Services.AddSingleton(NSubstitute.Substitute.For<IBeaconConsentService>());
        builder.Services.AddSingleton(NSubstitute.Substitute.For<IBeaconEproIngestionService>());
        builder.Services.AddSingleton(NSubstitute.Substitute.For<IBeaconOfflineReplayService>());

        WebApplication app = builder.Build();
        app.Use((context, next) =>
        {
            context.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
            {
                UserId = participantKey.ToString(),
                TenantId = tenantKey.ToString(),
                Roles = ["participant"],
                RawRoles = ["participant"],
                AssignedStudies = assignedStudies,
                AssignedSites = [],
            };
            return next(context);
        });
        app.MapBeaconParticipantEndpoints();
        await app.StartAsync(ct);
        return app;
    }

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

    private static HttpRequestMessage CreateSignedInternalRequest(
        HttpMethod method,
        string pathAndQuery,
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        string studiesHeader,
        string displayName,
        object? body)
    {
        var req = new HttpRequestMessage(method, pathAndQuery);
        string bodySha256Hex = BeaconInternalEdgeProtocol.EmptyBodySha256Hex;
        if (body is not null)
        {
            byte[] bodyBytes = JsonSerializer.SerializeToUtf8Bytes(body);
            bodySha256Hex = BeaconInternalEdgeProtocol.ComputeBodySha256Hex(bodyBytes);
            var content = new ByteArrayContent(bodyBytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            req.Content = content;
        }

        string pathWithoutQuery = pathAndQuery.Split('?', 2)[0];
        long nowUnix = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        string encodedDisplayName = BeaconInternalEdgeProtocol.EncodeDisplayName(displayName);
        string signature = BeaconInternalEdgeProtocol.ComputeSignature(
            Encoding.UTF8.GetBytes(TestSecurityContext.BeaconEdgeInternalKey),
            method.Method,
            pathWithoutQuery,
            nowUnix,
            tenantKey.ToString(),
            participantKey.ToString(),
            studiesHeader,
            encodedDisplayName,
            verifiedSigTokenId: null,
            bodySha256Hex: bodySha256Hex);

        req.Headers.Add(BeaconInternalEdgeProtocol.TenantIdHeader, tenantKey.ToString());
        req.Headers.Add(BeaconInternalEdgeProtocol.SubjectHeader, participantKey.ToString());
        req.Headers.Add(BeaconInternalEdgeProtocol.StudiesHeader, studiesHeader);
        req.Headers.Add(BeaconInternalEdgeProtocol.DisplayNameHeader, encodedDisplayName);
        req.Headers.Add(BeaconInternalEdgeProtocol.TimestampHeader, nowUnix.ToString(CultureInfo.InvariantCulture));
        req.Headers.Add(BeaconInternalEdgeProtocol.SignatureHeader, signature);
        return req;
    }

    private HmacParticipantTokenValidator GetHmacValidator()
    {
        var composite = (CompositeParticipantTokenValidator)_portalFactory.Services.GetRequiredService<IParticipantTokenValidator>();
        return composite.HmacValidator!;
    }

    private void RegisterCredential(
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        string password,
        string displayName)
    {
        var verifier = (InMemoryParticipantCredentialVerifier)_portalFactory.Services.GetRequiredService<IParticipantCredentialVerifier>();
        verifier.RegisterCredential(new EdgeTenantId(tenantKey.Value), new EdgeParticipantId(participantKey.Value), password, displayName);
    }

    private async Task SeedTemplateAsync(ClinicalTenantId tenantKey, ClinicalStudyId studyKey, CancellationToken ct)
    {
        using IServiceScope scope = _platformFactory.Services.CreateScope();
        IBeaconConsentService consentService = scope.ServiceProvider.GetRequiredService<IBeaconConsentService>();
        var staffCaller = new GxPCallerContext(
            "crc-hardening-seed",
            tenantKey,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-01"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyKey.ToString()], StringComparer.OrdinalIgnoreCase),
            false,
            null,
            "CRC Hardening Seed");

        await consentService.PinTemplateAsync(
            staffCaller,
            tenantKey,
            studyKey,
            new ConsentTemplateSummary("ICF-MAIN", "v1.0", "en-US", "P-1.0", SampleDigest, 80, false, DateTimeOffset.UnixEpoch, DefaultAnswerKey),
            ct);
    }

    private static async Task<string> ObtainStepUpTokenAsync(
        HttpClient client,
        string password,
        string actionPath,
        string semanticAction,
        CancellationToken ct)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/participant/auth/signature-verification",
            new ParticipantSignatureVerificationRequest(null, password, null, actionPath, semanticAction, null),
            ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        ParticipantSignatureTokenResponse? body = await response.Content.ReadFromJsonAsync<ParticipantSignatureTokenResponse>(ct);
        body.Should().NotBeNull();
        return body!.SigToken;
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreatePlatformHostFactory(
        List<GxPSignatureRequest> capturedSignatureRequests) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings()
                .UseTestBiometricLivenessKey()
                .UseTestBeaconComprehensionKey();
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
                    ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                    ["Security:GatewaySecret"] = TestSecurityContext.GatewaySecret,
                    ["Security:AuditLogSecretKey"] = TestSecurityContext.AuditLogSecretKey,
                    ["BEACON_EDGE_INTERNAL_KEY"] = TestSecurityContext.BeaconEdgeInternalKey,
                });
            });
            builder.ConfigureTestServices(services =>
            {
                string dbName = $"beacon-hardening-{Guid.NewGuid():N}";
                services.RemoveAll<DbContextOptions<AssureDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AssureDbContext>>();
                services.AddDbContext<AssureDbContext>(o =>
                {
                    o.UseInMemoryDatabase(dbName);
                    o.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<CoreAuditDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CoreAuditDbContext>>();
                services.AddDbContext<CoreAuditDbContext>(o =>
                {
                    o.UseInMemoryDatabase($"{dbName}-core");
                    o.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<CoreSignatureTokenDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CoreSignatureTokenDbContext>>();
                services.AddDbContext<CoreSignatureTokenDbContext>(o =>
                {
                    o.UseInMemoryDatabase($"{dbName}-core-sig");
                    o.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<BeaconDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<BeaconDbContext>>();
                services.AddDbContext<BeaconDbContext>(o =>
                {
                    o.UseInMemoryDatabase($"{dbName}-beacon");
                    o.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.Replace(ServiceDescriptor.Singleton<ISigTokenUseStore, ReplayCache>());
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

                            return new RecordingSignatureService(inner, capturedSignatureRequests);
                        },
                        existingSig.Lifetime));
                }
            });
        });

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
