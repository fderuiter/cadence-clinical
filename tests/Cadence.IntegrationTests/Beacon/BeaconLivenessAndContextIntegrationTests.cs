using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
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
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Kernel.Time;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

using Xunit;

namespace Cadence.IntegrationTests.Beacon;

public sealed class BeaconLivenessAndContextIntegrationTests : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IDisposable
{
    private const string SampleDigest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret
    private const string TestOidcIssuer = "https://auth.cadence.test/realms/cadence";
    private const string TestOidcSigningSecret = "cadence-test-participant-oidc-hs256-signing-key-0123456789"; // pragma: allowlist secret

    private static readonly SymmetricSecurityKey TestOidcSigningKey =
        new(Encoding.UTF8.GetBytes(TestOidcSigningSecret));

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
    private readonly WebApplicationFactory<Cadence.Platform.Host.Program> _platformFactory;
    private readonly WebApplicationFactory<BeaconPortalEntryPoint> _portalFactory;

    public BeaconLivenessAndContextIntegrationTests(WebApplicationFactory<BeaconPortalEntryPoint> portalFactory)
    {
        _platformFactory = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseSetting("Beacon:BiometricLiveness:Endpoint", "http://127.0.0.1:18888/api/v1/liveness/evaluate")
                .UseSetting("Beacon:BiometricLiveness:MinimumAntiSpoofScore", "0.80")
                .UseSetting("Beacon:BiometricLiveness:TimeoutSeconds", "5")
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
                    ["Beacon:BiometricLiveness:Endpoint"] = "http://127.0.0.1:18888/api/v1/liveness/evaluate",
                    ["Beacon:BiometricLiveness:MinimumAntiSpoofScore"] = "0.80",
                    ["Beacon:BiometricLiveness:TimeoutSeconds"] = "5",
                });
            });
            builder.ConfigureTestServices(services =>
            {
                string dbPrefix = $"beacon-liveness-ctx-{Guid.NewGuid():N}";
                ReplaceWithInMemory<AssureDbContext>(services, $"{dbPrefix}-assure");
                ReplaceWithInMemory<CoreAuditDbContext>(services, $"{dbPrefix}-core-audit");
                ReplaceWithInMemory<CoreSignatureTokenDbContext>(services, $"{dbPrefix}-core-sig");
                ReplaceWithInMemory<BeaconDbContext>(services, $"{dbPrefix}-beacon");
                services.Replace(ServiceDescriptor.Singleton<ISigTokenUseStore, ReplayCache>());
                // Keep the real HttpBeaconBiometricLivenessEvaluator wired by BeaconModule; only swap the HTTP transport handler.
                services.AddHttpClient(BeaconBiometricLivenessOptions.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => _livenessHandler);
            });
        });

        _portalFactory = portalFactory.WithWebHostBuilder(builder => builder
            .UseTestBeaconPortalKeys()
            .ConfigureTestServices(services =>
            {
                services.Configure<BeaconPortalAuthOptions>(options =>
                {
                    options.OidcValidIssuer = TestOidcIssuer;
                    options.OidcSigningKey = TestOidcSigningKey;
                    options.OidcAudience = BeaconPortalAuthOptions.DefaultOidcAudience;
                });
                services.AddHttpClient<BeaconInternalParticipantClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => _platformFactory.Server.CreateHandler());
            }));
    }

    public void Dispose()
    {
        _portalFactory.Dispose();
        _platformFactory.Dispose();
        _livenessHandler.Dispose();
    }

    private static void ReplaceWithInMemory<TContext>(IServiceCollection services, string dbName)
        where TContext : DbContext
    {
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.AddDbContext<TContext>(options =>
        {
            options.UseInMemoryDatabase(dbName);
            options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        });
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
            Issuer = TestOidcIssuer,
            Audience = BeaconPortalAuthOptions.DefaultOidcAudience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now.AddMinutes(-1).UtcDateTime,
            Expires = now.AddMinutes(15).UtcDateTime,
            SigningCredentials = new SigningCredentials(TestOidcSigningKey, SecurityAlgorithms.HmacSha256),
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
        using IServiceScope scope = _platformFactory.Services.CreateScope();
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
        using IServiceScope scope = _platformFactory.Services.CreateScope();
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
                SampleDigest,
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

        _platformFactory.Services.GetRequiredService<IBeaconBiometricLivenessEvaluator>()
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

        // 2. Wildcard study_ids: ["*"] and empty site_ids -> mediated lookup hydrates canonical study GUIDs from Beacon
        using HttpClient wildcardClient = _portalFactory.CreateClient();
        wildcardClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateOidcParticipantToken(tenantId, participantId, ["*"], null));

        HttpResponseMessage wildcardRes = await wildcardClient.GetAsync("/api/v1/participant/context", ct);
        wildcardRes.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantContextResponse? wildcardCtx = await wildcardRes.Content.ReadFromJsonAsync<EdgeParticipantContextResponse>(ct);
        wildcardCtx.Should().NotBeNull();
        wildcardCtx!.TenantId.Value.Should().Be(tenantId.Value);
        wildcardCtx.ParticipantId.Value.Should().Be(participantId.Value);
        wildcardCtx.AssignedStudies.Should().Contain(studyId.Value);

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

        using (IServiceScope grantScope = _platformFactory.Services.CreateScope())
        {
            IGxPAuthorityStore authorityStore = grantScope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();
            authorityStore.Grant(tenantId, "crc-fallback-staff", "beacon.consent.manage");
            authorityStore.Grant(tenantId, "crc-other-study", "beacon.consent.manage");
        }

        using HttpClient platformClient = _platformFactory.CreateClient();
        string url = $"/api/v1/beacon/studies/{studyId}/participants/{participantId}/consent/liveness-fallback";

        // 1. Authorized staff caller with beacon.consent.manage capability and matching study/site scope
        using var authorizedReq = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new
            {
                site_key = siteId.Value,
                reason = "In-person clinic government ID verification",
                tenant_key = tenantId.Value,
            }),
        };
        foreach (var (name, value) in TestSecurityContext.CreateHmacHeaders(new GatewayIdentity(
            UserId: "crc-fallback-staff",
            Roles: ["STUDY_COORDINATOR"],
            TenantId: tenantId.ToString(),
            StudyIds: [studyId.ToString()],
            SiteIds: [siteId.ToString()],
            ProductFamilies: TestSecurityContext.AllProductFamilies)))
        {
            authorizedReq.Headers.TryAddWithoutValidation(name, value);
        }

        HttpResponseMessage authorizedRes = await platformClient.SendAsync(authorizedReq, ct);
        authorizedRes.StatusCode.Should().Be(HttpStatusCode.OK);
        ParticipantLivenessVerificationOutcome? fallbackResult = await authorizedRes.Content.ReadFromJsonAsync<ParticipantLivenessVerificationOutcome>(
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower },
            ct);
        fallbackResult.Should().NotBeNull();
        fallbackResult!.Status.Should().Be("VERIFIED");
        fallbackResult.IsLive.Should().BeTrue();
        fallbackResult.AntiSpoofScore.Should().Be(0m);
        fallbackResult.LivenessToken.Should().NotBeNullOrWhiteSpace();

        // 1b. Capture consent with the coordinator fallback token and assert stored record + CAPTURE_CONSENT audit entry
        using (IServiceScope captureScope = _platformFactory.Services.CreateScope())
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
                    tenantId,
                    studyId,
                    participantId,
                    "ICF-MAIN",
                    "v1.0",
                    "en",
                    SampleDigest,
                    DefaultAnswerKey),
                ct);
            comp.Passed.Should().BeTrue();

            ParticipantConsentCaptureOutcome capture = await consentService.SubmitConsentAsync(
                participantCaller,
                new ParticipantConsentSubmissionRequest(
                    tenantId,
                    studyId,
                    siteId,
                    participantId,
                    "ICF-MAIN",
                    "v1.0",
                    "en",
                    ComprehensionAttestationToken: comp.AttestationToken!,
                    LivenessAttestationToken: fallbackResult.LivenessToken!,
                    SigningIntent: "I voluntarily consent",
                    DocumentDigestSha256: SampleDigest),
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

            var captureAudits = await beaconDb.AuditLogEntries
                .AsNoTracking()
                .ToListAsync(ct);
            var captureAudit = captureAudits
                .Should().ContainSingle(e => e.Action == "CAPTURE_CONSENT").Subject;
            captureAudit.ChangesJson.Should().NotBeNullOrWhiteSpace();
            using JsonDocument payloadDoc = JsonDocument.Parse(captureAudit.ChangesJson!);
            payloadDoc.RootElement.GetProperty("liveness_score").ValueKind.Should().Be(JsonValueKind.Null);
            payloadDoc.RootElement.GetProperty("liveness_mode").GetString().Should().Be(GxPAttestationConstants.CoordinatorFallbackLivenessMode);
            payloadDoc.RootElement.GetProperty("liveness_attested_by").GetString().Should().Be("crc-fallback-staff");
        }

        // 1c. Site-A coordinator requesting fallback for a Site-B participant is rejected with 403
        string otherSiteUrl = $"/api/v1/beacon/studies/{studyId}/participants/{otherSiteParticipantId}/consent/liveness-fallback";
        using var crossSiteReq = new HttpRequestMessage(HttpMethod.Post, otherSiteUrl)
        {
            Content = JsonContent.Create(new
            {
                site_key = siteId.Value,
                reason = "Cross-site attempt should fail",
                tenant_key = tenantId.Value,
            }),
        };
        foreach (var (name, value) in TestSecurityContext.CreateHmacHeaders(new GatewayIdentity(
            UserId: "crc-fallback-staff",
            Roles: ["STUDY_COORDINATOR"],
            TenantId: tenantId.ToString(),
            StudyIds: [studyId.ToString()],
            SiteIds: [siteId.ToString()],
            ProductFamilies: TestSecurityContext.AllProductFamilies)))
        {
            crossSiteReq.Headers.TryAddWithoutValidation(name, value);
        }

        HttpResponseMessage crossSiteRes = await platformClient.SendAsync(crossSiteReq, ct);
        crossSiteRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 1d. Unknown / unenrolled participant is rejected with 404
        string unknownUrl = $"/api/v1/beacon/studies/{studyId}/participants/{unknownParticipantId}/consent/liveness-fallback";
        using var unknownReq = new HttpRequestMessage(HttpMethod.Post, unknownUrl)
        {
            Content = JsonContent.Create(new
            {
                site_key = siteId.Value,
                reason = "Unknown participant attempt should fail",
                tenant_key = tenantId.Value,
            }),
        };
        foreach (var (name, value) in TestSecurityContext.CreateHmacHeaders(new GatewayIdentity(
            UserId: "crc-fallback-staff",
            Roles: ["STUDY_COORDINATOR"],
            TenantId: tenantId.ToString(),
            StudyIds: [studyId.ToString()],
            SiteIds: [siteId.ToString()],
            ProductFamilies: TestSecurityContext.AllProductFamilies)))
        {
            unknownReq.Headers.TryAddWithoutValidation(name, value);
        }

        HttpResponseMessage unknownRes = await platformClient.SendAsync(unknownReq, ct);
        unknownRes.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 2. Cross-study staff caller is rejected with 403
        using var crossStudyReq = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new
            {
                site_key = siteId.Value,
                reason = "Cross-study attempt should fail",
                tenant_key = tenantId.Value,
            }),
        };
        foreach (var (name, value) in TestSecurityContext.CreateHmacHeaders(new GatewayIdentity(
            UserId: "crc-other-study",
            Roles: ["STUDY_COORDINATOR"],
            TenantId: tenantId.ToString(),
            StudyIds: [otherStudyId.ToString()],
            SiteIds: [siteId.ToString()],
            ProductFamilies: TestSecurityContext.AllProductFamilies)))
        {
            crossStudyReq.Headers.TryAddWithoutValidation(name, value);
        }

        HttpResponseMessage crossStudyRes = await platformClient.SendAsync(crossStudyReq, ct);
        crossStudyRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
