using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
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

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;
using Cadence.Security.Authentication;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// End-to-end integration tests for Beacon biometric liveness HTTP evaluation, participant context
/// hydration, internal tenant mismatch rejection, and coordinator fallback attestation.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconLivenessAndContextIntegrationTests(WebApplicationFactory<BeaconPortalEntryPoint> basePortalFactory)
    : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IAsyncLifetime
{
    private static readonly IReadOnlyList<string> ValidFrames =
    [
        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2dIAAAAASUVORK5CYII=",
        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==",
    ];

    private static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["q1"] = "voluntary",
    };

    private sealed class SwitchableLivenessHttpHandler : HttpMessageHandler
    {
        public HttpStatusCode NextStatusCode { get; set; } = HttpStatusCode.OK;
        public string NextBody { get; set; } = """{"is_live":true,"anti_spoof_score":0.96,"status":"VERIFIED"}""";
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(new HttpResponseMessage(NextStatusCode)
            {
                Content = new StringContent(NextBody, Encoding.UTF8, "application/json"),
            });
        }
    }

    private readonly SwitchableLivenessHttpHandler _livenessHandler = new();
    private SingleProductTestHost _backendHost = null!;
    private WebApplicationFactory<BeaconPortalEntryPoint> _portalFactory = null!;

    public async ValueTask InitializeAsync()
    {
        _backendHost = await BeaconIntegrationHostSupport.StartInMemoryBeaconHostAsync(
            $"beacon-liveness-ctx-{Guid.NewGuid():N}",
            configureBuilder: builder =>
            {
                builder.UseSetting("Beacon:BiometricLiveness:Endpoint", "http://127.0.0.1:18888/api/v1/liveness/evaluate");
                builder.UseSetting("Beacon:BiometricLiveness:MinimumAntiSpoofScore", "0.80");
                builder.UseSetting("Beacon:BiometricLiveness:TimeoutSeconds", "5");
            },
            configureServices: services =>
            {
                services.AddHttpClient(BeaconBiometricLivenessOptions.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => _livenessHandler);
            });

        _portalFactory = BeaconIntegrationHostSupport.CreatePortalFactory(
            basePortalFactory,
            _backendHost,
            configureOidc: true);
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

        _livenessHandler.Dispose();
    }

    private static string CreateOidcParticipantToken(
        ClinicalTenantId tenantId,
        ClinicalParticipantId participantId,
        IReadOnlyList<string> studyIds,
        IReadOnlyList<string>? siteIds = null)
    {
        DateTimeOffset now = SystemClock.Instance.UtcNow;
        var claims = new List<Claim>
        {
            new("sub", participantId.ToString()),
            new("tenant_id", tenantId.ToString()),
            new("roles", "participant"),
            new("name", "Test Participant"),
        };
        foreach (string studyId in studyIds)
        {
            claims.Add(new Claim("study_ids", studyId));
        }

        if (siteIds is not null)
        {
            foreach (string siteId in siteIds)
            {
                claims.Add(new Claim("site_ids", siteId));
            }
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = BeaconIntegrationHostSupport.TestOidcIssuer,
            Audience = BeaconPortalAuthOptions.DefaultOidcAudience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now.AddMinutes(-1).UtcDateTime,
            Expires = now.AddMinutes(15).UtcDateTime,
            SigningCredentials = new SigningCredentials(BeaconIntegrationHostSupport.TestOidcSigningKey, SecurityAlgorithms.HmacSha256),
        };
        return new JwtSecurityTokenHandler().CreateEncodedJwt(descriptor);
    }

    private async Task SeedEnrolledSubjectAsync(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        ClinicalSiteId siteId,
        ClinicalParticipantId participantId,
        int enrollmentIndex,
        CancellationToken ct)
    {
        using IServiceScope scope = _backendHost.Services.CreateScope();
        BeaconDbContext db = scope.ServiceProvider.GetRequiredService<BeaconDbContext>();
        var subject = ClinicalSubject.Create(
            tenantId,
            new BeaconSubjectCode($"SUBJ-{enrollmentIndex:D4}-{participantId.Value.ToString("N")[..6]}"),
            new BeaconStudyCode(studyId.ToString()),
            new BeaconSiteCode(siteId.ToString()),
            enrollmentIndex,
            encryptedDemographics: null,
            stratFactors: null,
            kernelEnrollmentId: null,
            id: new BeaconSubjectId(participantId.Value));
        db.ClinicalSubjects.Add(subject);
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedParticipantAndTemplateAsync(
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        ClinicalSiteId siteId,
        CancellationToken ct)
    {
        using IServiceScope scope = _backendHost.Services.CreateScope();
        IBeaconConsentService consentService = scope.ServiceProvider.GetRequiredService<IBeaconConsentService>();

        var staffCaller = new GxPCallerContext(
            "crc-seed-1",
            tenantId,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteId.ToString()], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.ToString()], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null,
            DisplayName: "Seed CRC");

        await consentService.PinTemplateAsync(
            staffCaller,
            tenantId,
            studyId,
            new ConsentTemplateSummary(
                "ICF-MAIN",
                "v1.0",
                "en",
                "P-1.0",
                BeaconIntegrationHostSupport.SampleDigest,
                80,
                false,
                SystemClock.Instance.UtcNow,
                DefaultAnswerKey),
            ct);
    }

    [Fact]
    public async Task EndToEnd_RealHttpBiometricLivenessEvaluator_IssuesToken_AndFailsClosedOnUpstream503()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();

        await SeedParticipantAndTemplateAsync(tenantId, studyId, siteId, ct);

        _backendHost.Services.GetRequiredService<IBeaconBiometricLivenessEvaluator>()
            .Should().BeOfType<HttpBeaconBiometricLivenessEvaluator>();

        using HttpClient portalClient = _portalFactory.CreateClient();
        string jwt = CreateOidcParticipantToken(tenantId, participantId, [studyId.ToString()], [siteId.ToString()]);
        portalClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        // 1. Upstream 200 verified -> issues real 15-min token, and empty tenant_key is normalized from HMAC caller
        _livenessHandler.NextStatusCode = HttpStatusCode.OK;
        _livenessHandler.NextBody = """{"is_live":true,"anti_spoof_score":0.96,"status":"VERIFIED"}""";

        HttpResponseMessage livenessResponse = await portalClient.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyId}/consent/liveness",
            new EdgeParticipantLivenessRequest(
                new EdgeTenantId(Guid.Empty),
                new EdgeStudyId(studyId.Value),
                new EdgeSiteId(siteId.Value),
                new EdgeParticipantId(participantId.Value),
                ValidFrames,
                "blink-and-center"),
            ct);

        livenessResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantLivenessOutcome? livenessOutcome = await livenessResponse.Content.ReadFromJsonAsync<EdgeParticipantLivenessOutcome>(ct);
        livenessOutcome.Should().NotBeNull();
        livenessOutcome!.IsLive.Should().BeTrue();
        livenessOutcome.Status.Should().Be("VERIFIED");
        livenessOutcome.LivenessToken.Should().NotBeNullOrWhiteSpace();
        _livenessHandler.CallCount.Should().Be(1);

        // 2. Upstream 503 -> fail-closed UNAVAILABLE with null token
        _livenessHandler.NextStatusCode = HttpStatusCode.ServiceUnavailable;
        _livenessHandler.NextBody = """{"error":"service unavailable"}""";

        HttpResponseMessage unavailableResponse = await portalClient.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyId}/consent/liveness",
            new EdgeParticipantLivenessRequest(
                new EdgeTenantId(tenantId.Value),
                new EdgeStudyId(studyId.Value),
                new EdgeSiteId(siteId.Value),
                new EdgeParticipantId(participantId.Value),
                ValidFrames,
                "blink-and-center"),
            ct);

        unavailableResponse.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        string unavailableBody = await unavailableResponse.Content.ReadAsStringAsync(ct);
        unavailableBody.Should().Contain("UNAVAILABLE");
        unavailableBody.Should().NotContain("liveness_token\":\"");
    }

    [Fact]
    public async Task ParticipantContextEndpoint_HydratesCanonicalGuids_ForExplicitAndWildcardStudyClaims()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();

        await SeedParticipantAndTemplateAsync(tenantId, studyId, siteId, ct);

        // 1. Explicit canonical study_ids and site_ids in JWT
        using HttpClient explicitClient = _portalFactory.CreateClient();
        explicitClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateOidcParticipantToken(tenantId, participantId, [studyId.ToString()], [siteId.ToString()]));

        HttpResponseMessage explicitRes = await explicitClient.GetAsync("/api/v1/participant/context", ct);
        explicitRes.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantContextResponse? explicitCtx = await explicitRes.Content.ReadFromJsonAsync<EdgeParticipantContextResponse>(ct);
        explicitCtx.Should().NotBeNull();
        explicitCtx!.TenantId.Value.Should().Be(tenantId.Value);
        explicitCtx.ParticipantId.Value.Should().Be(participantId.Value);
        explicitCtx.AssignedStudies.Should().Contain(studyId.Value);
        explicitCtx.AssignedSites.Should().Contain(siteId.Value);

        // 2. Wildcard study_ids: ["*"] and empty site_ids for an UNLINKED participant must NOT leak tenant studies from BeaconConsentTemplates
        using HttpClient wildcardClient = _portalFactory.CreateClient();
        wildcardClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateOidcParticipantToken(tenantId, participantId, ["*"], null));

        HttpResponseMessage unlinkedRes = await wildcardClient.GetAsync("/api/v1/participant/context", ct);
        unlinkedRes.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantContextResponse? unlinkedCtx = await unlinkedRes.Content.ReadFromJsonAsync<EdgeParticipantContextResponse>(ct);
        unlinkedCtx.Should().NotBeNull();
        unlinkedCtx!.TenantId.Value.Should().Be(tenantId.Value);
        unlinkedCtx.ParticipantId.Value.Should().Be(participantId.Value);
        unlinkedCtx.AssignedStudies.Should().BeEmpty();
        unlinkedCtx.StudyAssignments.Should().BeEmpty();

        // 2b. Once enrolled in two studies (one with non-GUID SiteCode "SITE-01" and one with a canonical GUID site),
        // GET /api/v1/participant/context returns paired study_assignments with deterministic kernel site resolution.
        ClinicalStudyId secondStudyId = ClinicalStudyId.New();
        ClinicalSiteId secondSiteId = ClinicalSiteId.New();
        ClinicalSiteId expectedNonGuidSiteId = Cadence.Products.Beacon.Subjects.BeaconSubjectService.ToKernelSiteId("SITE-01");
        using (IServiceScope seedScope = _backendHost.Services.CreateScope())
        {
            BeaconDbContext db = seedScope.ServiceProvider.GetRequiredService<BeaconDbContext>();
            db.ClinicalSubjects.Add(ClinicalSubject.Create(
                tenantId,
                new BeaconSubjectCode($"SUBJ-CTX1-{participantId.Value.ToString("N")[..6]}"),
                new BeaconStudyCode(studyId.ToString()),
                new BeaconSiteCode("SITE-01"),
                10,
                encryptedDemographics: null,
                stratFactors: null,
                kernelEnrollmentId: null,
                id: new BeaconSubjectId(participantId.Value)));
            db.ClinicalSubjects.Add(ClinicalSubject.Create(
                tenantId,
                new BeaconSubjectCode($"SUBJ-CTX2-{participantId.Value.ToString("N")[..6]}"),
                new BeaconStudyCode(secondStudyId.ToString()),
                new BeaconSiteCode(secondSiteId.ToString()),
                11,
                encryptedDemographics: null,
                stratFactors: null,
                kernelEnrollmentId: null,
                id: new BeaconSubjectId(Guid.CreateVersion7())));
            await db.SaveChangesAsync(ct);
        }

        HttpResponseMessage enrolledWildcardRes = await wildcardClient.GetAsync("/api/v1/participant/context", ct);
        enrolledWildcardRes.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantContextResponse? wildcardCtx = await enrolledWildcardRes.Content.ReadFromJsonAsync<EdgeParticipantContextResponse>(ct);
        wildcardCtx.Should().NotBeNull();
        wildcardCtx!.AssignedStudies.Should().Contain(studyId.Value);
        wildcardCtx.AssignedSites.Should().Contain(expectedNonGuidSiteId.Value);
        wildcardCtx.StudyAssignments.Should().NotBeNull();
        wildcardCtx.StudyAssignments!.Should().Contain(a =>
            a.StudyId.Value == studyId.Value && a.SiteId != null && a.SiteId.Value.Value == expectedNonGuidSiteId.Value);

        // 3. Wildcard-only token fails closed with 403 on study-scoped routes, while explicit study token succeeds and echoes canonical tenant_id/study_id.
        HttpResponseMessage wildcardTemplateRes = await wildcardClient.GetAsync(
            $"/api/v1/participant/studies/{studyId}/consent/template?locale=en", ct);
        wildcardTemplateRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        HttpResponseMessage templateRes = await explicitClient.GetAsync(
            $"/api/v1/participant/studies/{studyId}/consent/template?locale=en", ct);
        templateRes.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantConsentTemplate? template = await templateRes.Content.ReadFromJsonAsync<EdgeParticipantConsentTemplate>(ct);
        template.Should().NotBeNull();
        template!.TenantId!.Value.Value.Should().Be(tenantId.Value);
        template.StudyId!.Value.Value.Should().Be(studyId.Value);
    }

    [Fact]
    public async Task InternalEndpoint_RejectsMismatchedTenantKey_With403()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalTenantId wrongTenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();

        await SeedParticipantAndTemplateAsync(tenantId, studyId, siteId, ct);

        using HttpClient portalClient = _portalFactory.CreateClient();
        portalClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateOidcParticipantToken(tenantId, participantId, [studyId.ToString()], [siteId.ToString()]));

        HttpResponseMessage mismatchRes = await portalClient.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyId}/consent/liveness",
            new EdgeParticipantLivenessRequest(
                new EdgeTenantId(wrongTenantId.Value),
                new EdgeStudyId(studyId.Value),
                new EdgeSiteId(siteId.Value),
                new EdgeParticipantId(participantId.Value),
                ValidFrames,
                "blink-and-center"),
            ct);

        mismatchRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task StaffCoordinatorFallbackEndpoint_IssuesTokenForAuthorizedStaff_AndBlocksCrossStudyCaller()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantId = ClinicalTenantId.New();
        ClinicalStudyId studyId = ClinicalStudyId.New();
        ClinicalStudyId otherStudyId = ClinicalStudyId.New();
        ClinicalSiteId siteId = ClinicalSiteId.New();
        ClinicalSiteId otherSiteId = ClinicalSiteId.New();
        ClinicalParticipantId participantId = ClinicalParticipantId.New();
        ClinicalParticipantId otherSiteParticipantId = ClinicalParticipantId.New();
        ClinicalParticipantId unknownParticipantId = ClinicalParticipantId.New();

        await SeedParticipantAndTemplateAsync(tenantId, studyId, siteId, ct);
        await SeedEnrolledSubjectAsync(tenantId, studyId, siteId, participantId, 1, ct);
        await SeedEnrolledSubjectAsync(tenantId, studyId, otherSiteId, otherSiteParticipantId, 2, ct);

        using (IServiceScope grantScope = _backendHost.Services.CreateScope())
        {
            IGxPAuthorityStore authorityStore = grantScope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();
            authorityStore.Grant(tenantId, "crc-fallback-staff", "beacon.consent.manage");
            authorityStore.Grant(tenantId, "crc-other-study", "beacon.consent.manage");
        }

        string url = $"/api/v1/beacon/studies/{studyId}/participants/{participantId}/consent/liveness-fallback";
        using HttpClient staffClient = _backendHost.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-fallback-staff",
            Roles: ["STUDY_COORDINATOR"],
            TenantId: tenantId.ToString(),
            StudyIds: [studyId.ToString()],
            SiteIds: [siteId.ToString()],
            ProductFamilies: TestSecurityContext.AllProductFamilies));

        // 1a. Missing Part 11 X-Sig-Token is rejected with 401 Unauthorized
        HttpResponseMessage missingSigRes = await staffClient.PostAsJsonAsync(
            url,
            new { site_key = siteId.Value, reason = "In-person clinic government ID verification", tenant_key = tenantId.Value },
            ct);
        missingSigRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 1b. Authorized staff caller with valid Part 11 X-Sig-Token (beacon.consent.liveness_fallback) succeeds and stages fallback
        string staffSigToken = TestSecurityContext.CreateSigToken(
            "crc-fallback-staff",
            url,
            "beacon.consent.liveness_fallback",
            roles: ["STUDY_COORDINATOR"],
            secret: TestSecurityContext.GatewaySecret);
        using var issueReq = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new
            {
                site_key = siteId.Value,
                reason = "In-person clinic government ID verification",
                tenant_key = tenantId.Value,
            }),
        };
        issueReq.Headers.Add(GatewayHeaders.SigToken, staffSigToken);

        HttpResponseMessage authorizedRes = await staffClient.SendAsync(issueReq, ct);
        authorizedRes.StatusCode.Should().Be(HttpStatusCode.OK);
        string rawIssueJson = await authorizedRes.Content.ReadAsStringAsync(ct);
        rawIssueJson.Should().NotContain("liveness_token");
        rawIssueJson.Should().NotContain("livenessToken");

        using (JsonDocument issueDoc = JsonDocument.Parse(rawIssueJson))
        {
            issueDoc.RootElement.TryGetProperty("liveness_token", out _).Should().BeFalse();
            foreach (JsonProperty prop in issueDoc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    string val = prop.Value.GetString() ?? string.Empty;
                    val.Split('.').Length.Should().NotBe(3, "staff issue receipt must never return a JWT-shaped token");
                }
            }
        }

        CoordinatorLivenessFallbackIssueReceipt? fallbackReceipt = JsonSerializer.Deserialize<CoordinatorLivenessFallbackIssueReceipt>(
            rawIssueJson,
            SingleProductTestHost.PlatformJsonOptions);
        fallbackReceipt.Should().NotBeNull();
        fallbackReceipt!.Issued.Should().BeTrue();
        fallbackReceipt.FallbackId.Should().NotBeEmpty();
        fallbackReceipt.LivenessJti.Should().NotBeNullOrWhiteSpace();
        fallbackReceipt.ExpiresAtUtc.Should().NotBe(default);
        fallbackReceipt.Status.Should().Be("STAGED");

        // 1c. Participant claims staged fallback ONCE via stateless Cadence.Beacon.Portal BFF proxy, then replay returns 409
        using HttpClient portalParticipantClient = _portalFactory.CreateClient();
        portalParticipantClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateOidcParticipantToken(tenantId, participantId, [studyId.ToString()], [siteId.ToString()]));

        string claimPath = $"/api/v1/participant/studies/{studyId}/consent/liveness/coordinator-fallback/claim";
        HttpResponseMessage claimRes = await portalParticipantClient.PostAsJsonAsync(claimPath, new { }, ct);
        claimRes.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantLivenessOutcome? claimedResult = await claimRes.Content.ReadFromJsonAsync<EdgeParticipantLivenessOutcome>(ct);
        claimedResult.Should().NotBeNull();
        claimedResult!.IsLive.Should().BeTrue();
        claimedResult.AntiSpoofScore.Should().Be(0m);
        claimedResult.Status.Should().Be("VERIFIED");
        claimedResult.LivenessToken.Should().NotBeNullOrWhiteSpace();
        claimedResult.ExpiresAtUtc.Should().Be(fallbackReceipt.ExpiresAtUtc);
        rawIssueJson.Should().NotContain(claimedResult.LivenessToken!);

        HttpResponseMessage replayClaimRes = await portalParticipantClient.PostAsJsonAsync(claimPath, new { }, ct);
        replayClaimRes.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 1d. Capture consent with the claimed coordinator fallback token and assert 1:1 liveness_jti correlation in audit trail
        using (IServiceScope captureScope = _backendHost.Services.CreateScope())
        {
            IBeaconConsentService consentService = captureScope.ServiceProvider.GetRequiredService<IBeaconConsentService>();
            BeaconDbContext beaconDb = captureScope.ServiceProvider.GetRequiredService<BeaconDbContext>();

            var participantCaller = new GxPCallerContext(
                participantId.ToString(),
                tenantId,
                new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>([siteId.ToString()], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>([studyId.ToString()], StringComparer.OrdinalIgnoreCase),
                IsParticipant: true,
                ParticipantSubject: participantId.ToString(),
                DisplayName: "Fallback Participant");

            ParticipantComprehensionAttemptOutcome comp = await consentService.SubmitComprehensionAttemptAsync(
                participantCaller,
                new ParticipantComprehensionAttemptRequest(
                    tenantId, studyId, participantId, "ICF-MAIN", "v1.0", "en",
                    BeaconIntegrationHostSupport.SampleDigest, DefaultAnswerKey),
                ct);
            comp.Passed.Should().BeTrue();

            ParticipantConsentCaptureOutcome capture = await consentService.SubmitConsentAsync(
                participantCaller,
                new ParticipantConsentSubmissionRequest(
                    tenantId, studyId, siteId, participantId, "ICF-MAIN", "v1.0", "en",
                    ComprehensionAttestationToken: comp.AttestationToken!,
                    LivenessAttestationToken: claimedResult.LivenessToken!,
                    SigningIntent: "I voluntarily consent",
                    DocumentDigestSha256: BeaconIntegrationHostSupport.SampleDigest),
                ct);
            capture.Succeeded.Should().BeTrue();

            List<BeaconConsentRecord> records = await beaconDb.ConsentRecords
                .AsNoTracking()
                .Where(r => r.TenantId == tenantId && r.StudyKey == studyId && r.ParticipantKey == participantId)
                .ToListAsync(ct);
            records.Should().ContainSingle();
            records[0].LivenessScore.Should().BeNull();
            records[0].LivenessMode.Should().Be(GxPAttestationConstants.CoordinatorFallbackLivenessMode);
            records[0].LivenessAttestedBy.Should().Be("crc-fallback-staff");

            var allAudits = await beaconDb.AuditLogEntries.AsNoTracking().ToListAsync(ct);
            var issuedAudit = allAudits.Should().ContainSingle(e => e.Action == "LIVENESS_COORDINATOR_FALLBACK_ISSUED").Subject;
            var claimedAudit = allAudits.Should().ContainSingle(e => e.Action == "LIVENESS_COORDINATOR_FALLBACK_CLAIMED").Subject;
            var captureAudit = allAudits.Should().ContainSingle(e => e.Action == "CAPTURE_CONSENT").Subject;

            using JsonDocument issuedDoc = JsonDocument.Parse(issuedAudit.ChangesJson!);
            using JsonDocument claimedDoc = JsonDocument.Parse(claimedAudit.ChangesJson!);
            using JsonDocument captureDoc = JsonDocument.Parse(captureAudit.ChangesJson!);

            string? issuedJti = issuedDoc.RootElement.GetProperty("liveness_jti").GetString();
            string? claimedJti = claimedDoc.RootElement.GetProperty("liveness_jti").GetString();
            string? captureJti = captureDoc.RootElement.GetProperty("liveness_jti").GetString();

            issuedJti.Should().NotBeNullOrWhiteSpace();
            issuedJti.Should().Be(fallbackReceipt.LivenessJti);
            claimedJti.Should().Be(issuedJti);
            captureJti.Should().Be(issuedJti);

            captureDoc.RootElement.GetProperty("liveness_score").ValueKind.Should().Be(JsonValueKind.Null);
            captureDoc.RootElement.GetProperty("liveness_mode").GetString().Should().Be(GxPAttestationConstants.CoordinatorFallbackLivenessMode);
            captureDoc.RootElement.GetProperty("liveness_attested_by").GetString().Should().Be("crc-fallback-staff");
        }

        // 1e. Site-A coordinator requesting fallback for a Site-B participant is rejected with 403
        string otherSiteUrl = $"/api/v1/beacon/studies/{studyId}/participants/{otherSiteParticipantId}/consent/liveness-fallback";
        using (var crossSiteReq = new HttpRequestMessage(HttpMethod.Post, otherSiteUrl)
        {
            Content = JsonContent.Create(new { site_key = siteId.Value, reason = "Cross-site attempt should fail", tenant_key = tenantId.Value }),
        })
        {
            crossSiteReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken("crc-fallback-staff", otherSiteUrl, "beacon.consent.liveness_fallback", roles: ["STUDY_COORDINATOR"], secret: TestSecurityContext.GatewaySecret));
            HttpResponseMessage crossSiteRes = await staffClient.SendAsync(crossSiteReq, ct);
            crossSiteRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 1f. Unknown / unenrolled participant is rejected with 404
        string unknownUrl = $"/api/v1/beacon/studies/{studyId}/participants/{unknownParticipantId}/consent/liveness-fallback";
        using (var unknownReq = new HttpRequestMessage(HttpMethod.Post, unknownUrl)
        {
            Content = JsonContent.Create(new { site_key = siteId.Value, reason = "Unknown participant attempt should fail", tenant_key = tenantId.Value }),
        })
        {
            unknownReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken("crc-fallback-staff", unknownUrl, "beacon.consent.liveness_fallback", roles: ["STUDY_COORDINATOR"], secret: TestSecurityContext.GatewaySecret));
            HttpResponseMessage unknownRes = await staffClient.SendAsync(unknownReq, ct);
            unknownRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        // 2. Cross-study staff caller is rejected with 403
        using HttpClient crossStudyClient = _backendHost.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-other-study",
            Roles: ["STUDY_COORDINATOR"],
            TenantId: tenantId.ToString(),
            StudyIds: [otherStudyId.ToString()],
            SiteIds: [siteId.ToString()],
            ProductFamilies: TestSecurityContext.AllProductFamilies));
        using var crossStudyReq = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new { site_key = siteId.Value, reason = "Cross-study attempt should fail", tenant_key = tenantId.Value }),
        };
        crossStudyReq.Headers.Add(
            GatewayHeaders.SigToken,
            TestSecurityContext.CreateSigToken("crc-other-study", url, "beacon.consent.liveness_fallback", roles: ["STUDY_COORDINATOR"], secret: TestSecurityContext.GatewaySecret));
        HttpResponseMessage crossStudyRes = await crossStudyClient.SendAsync(crossStudyReq, ct);
        crossStudyRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
