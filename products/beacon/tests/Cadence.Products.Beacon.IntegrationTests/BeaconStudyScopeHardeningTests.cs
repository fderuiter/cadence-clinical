using System;
using System.Collections.Generic;
using System.Globalization;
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
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Endpoints;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// End-to-end integration tests for unified participant and staff study-scope filters across
/// <c>Cadence.Beacon.Portal</c> BFF, internal edge routes, direct participant routes, and staff routes.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconStudyScopeHardeningTests(WebApplicationFactory<BeaconPortalEntryPoint> basePortalFactory)
    : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IAsyncLifetime
{
    private SingleProductTestHost _backendHost = null!;
    private WebApplicationFactory<BeaconPortalEntryPoint> _portalFactory = null!;

    public async ValueTask InitializeAsync()
    {
        _backendHost = await BeaconIntegrationHostSupport.StartInMemoryBeaconHostAsync(
            $"beacon-study-scope-{Guid.NewGuid():N}");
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

        await BeaconIntegrationHostSupport.PinTemplateAsync(_backendHost, tenantKey, targetStudy, ct, templateCode: "ICF-MAIN");
        BeaconIntegrationHostSupport.RegisterCredential(_portalFactory, tenantKey, participantKey, password, "Scoped Participant");

        HmacParticipantTokenValidator validator = BeaconIntegrationHostSupport.GetHmacValidator(_portalFactory);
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
        string consentSigToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(portalClient, password, consentPath, "beacon.consent.capture", ct);
        string withdrawSigToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(portalClient, password, withdrawPath, "beacon.consent.withdraw", ct);
        string eproSigToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(portalClient, password, eproPath, "beacon.epro.submit", ct);

        // 2. All 11 BFF /api/v1/participant/studies/{targetStudy}/* routes MUST return 403 BEACON.SCOPE_DENIED.
        (HttpMethod Method, string Path, object? Body, string? SigToken)[] bffCalls =
        [
            (HttpMethod.Get, $"/api/v1/participant/studies/{targetStudy}/consent/template?locale=en-US", null, null),
            (HttpMethod.Post, $"/api/v1/participant/studies/{targetStudy}/consent/comprehension-attempts",
                new EdgeComprehensionAttemptRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", BeaconIntegrationHostSupport.SampleDigest, BeaconIntegrationHostSupport.DefaultAnswerKey), null),
            (HttpMethod.Post, $"/api/v1/participant/studies/{targetStudy}/consent/comprehension",
                new EdgeComprehensionAttemptRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", BeaconIntegrationHostSupport.SampleDigest, BeaconIntegrationHostSupport.DefaultAnswerKey), null),
            (HttpMethod.Post, $"/api/v1/participant/studies/{targetStudy}/consent/liveness",
                new EdgeParticipantLivenessRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value), [BeaconIntegrationHostSupport.ValidPngFrameBase64], "blink"), null),
            (HttpMethod.Post, consentPath,
                new EdgeConsentSubmissionRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", "comp", "live", "I consent", BeaconIntegrationHostSupport.SampleDigest), consentSigToken),
            (HttpMethod.Post, withdrawPath, new { Reason = "Withdraw" }, withdrawSigToken),
            (HttpMethod.Get, $"/api/v1/participant/studies/{targetStudy}/eligibility", null, null),
            (HttpMethod.Post, $"/api/v1/participant/studies/{targetStudy}/offline-submissions",
                new EdgeOfflineSubmissionEnvelope("idem-off-1", "v1.0", new EdgeParticipantId(participantKey.Value), SystemClock.Instance.UtcNow, BeaconIntegrationHostSupport.SampleDigest, "en-US"), null),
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

        // Prove step-up sig token was NOT consumed when BFF study-scope filter denied the request.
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

        // 3. All 11 internal /internal/v1/beacon/participant/studies/{targetStudy}/* routes MUST return 403 BEACON.SCOPE_DENIED.
        using HttpClient backendClient = _backendHost.CreateClient();
        (HttpMethod Method, string Path, object? Body)[] internalCalls =
        [
            (HttpMethod.Get, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent/template?locale=en-US", null),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent/comprehension-attempts",
                new EdgeComprehensionAttemptRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", BeaconIntegrationHostSupport.SampleDigest, BeaconIntegrationHostSupport.DefaultAnswerKey)),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent/comprehension",
                new EdgeComprehensionAttemptRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", BeaconIntegrationHostSupport.SampleDigest, BeaconIntegrationHostSupport.DefaultAnswerKey)),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent/liveness",
                new EdgeParticipantLivenessRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value), [BeaconIntegrationHostSupport.ValidPngFrameBase64], "blink")),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent",
                new EdgeConsentSubmissionRequest(new EdgeTenantId(tenantKey.Value), new EdgeStudyId(targetStudy.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v1.0", "en-US", "comp", "live", "I consent", BeaconIntegrationHostSupport.SampleDigest)),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/consent/withdraw", new { Reason = "Withdraw" }),
            (HttpMethod.Get, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/eligibility", null),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/offline-submissions",
                new EdgeOfflineSubmissionEnvelope("idem-off-2", "v1.0", new EdgeParticipantId(participantKey.Value), SystemClock.Instance.UtcNow, BeaconIntegrationHostSupport.SampleDigest, "en-US")),
            (HttpMethod.Get, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/offline-submissions", null),
            (HttpMethod.Post, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/epro/submissions",
                new EdgeEproSubmissionRequest(new EdgeParticipantId(participantKey.Value), "DIARY-01", "idem-epro-2", "v1.0", SystemClock.Instance.UtcNow, "{\"pain\":2}")),
            (HttpMethod.Get, $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{targetStudy}/epro/submissions", null),
        ];

        foreach ((HttpMethod method, string path, object? body) in internalCalls)
        {
            using HttpRequestMessage signedReq = CreateSignedInternalRequest(
                method, path, tenantKey, participantKey, studiesHeader: "*", displayName: "Scoped Participant", body: body);
            HttpResponseMessage resp = await backendClient.SendAsync(signedReq, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"Internal {method} {path} must reject wildcard study with 403");
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.SCOPE_DENIED");
        }

        // 4. Direct MapBeaconParticipantEndpoints (/api/v1/participant/studies/{targetStudy}/*) enforces ParticipantScopeEndpointFilter study scope.
        await using WebApplication directApp = await StartDirectParticipantAppAsync(
            tenantKey, participantKey, assignedStudies: [assignedStudy.ToString()], ct);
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

        using (IServiceScope grantScope = _backendHost.Services.CreateScope())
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

        using HttpClient unassignedStaff = _backendHost.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-unassigned",
            Roles: ["crc", "pi"],
            SiteIds: ["SITE-01"],
            TenantId: tenantKey.ToString(),
            StudyIds: [otherStudy.ToString()]));

        using HttpClient assignedStaff = _backendHost.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-assigned",
            Roles: ["crc", "pi"],
            SiteIds: ["SITE-01"],
            TenantId: tenantKey.ToString(),
            StudyIds: [targetStudy.ToString()]));

        var templatePayload = new ConsentTemplateSummary(
            "ICF-STAFF", "v1.0", "en-US", "P-1.0", BeaconIntegrationHostSupport.SampleDigest, 80, false,
            DateTimeOffset.UnixEpoch, BeaconIntegrationHostSupport.DefaultAnswerKey);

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

        foreach ((HttpMethod method, string path, object? body, _) in staffCalls)
        {
            using var req = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                req.Content = JsonContent.Create(body, options: SingleProductTestHost.PlatformJsonOptions);
            }

            HttpResponseMessage denied = await unassignedStaff.SendAsync(req, ct);
            denied.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"Unassigned staff {method} {path} must return 403");
            (await denied.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.SCOPE_DENIED");
        }

        foreach ((HttpMethod method, string path, object? body, HttpStatusCode expectedStatus) in staffCalls)
        {
            using var req = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                req.Content = JsonContent.Create(body, options: SingleProductTestHost.PlatformJsonOptions);
            }

            HttpResponseMessage allowed = await assignedStaff.SendAsync(req, ct);
            string allowedBody = await allowed.Content.ReadAsStringAsync(ct);
            allowed.StatusCode.Should().Be(expectedStatus, $"Assigned staff {method} {path} must succeed (body: {allowedBody})");
        }
    }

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

        long nowUnix = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        string nonce = BeaconInternalEdgeProtocol.GenerateNonce();
        string encodedDisplayName = BeaconInternalEdgeProtocol.EncodeDisplayName(displayName);
        string signature = BeaconInternalEdgeProtocol.ComputeSignature(
            Encoding.UTF8.GetBytes(TestSecurityContext.BeaconEdgeInternalKey),
            method.Method,
            pathAndQuery,
            nowUnix,
            nonce,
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
        req.Headers.Add(BeaconInternalEdgeProtocol.NonceHeader, nonce);
        req.Headers.Add(BeaconInternalEdgeProtocol.SignatureHeader, signature);
        return req;
    }
}
