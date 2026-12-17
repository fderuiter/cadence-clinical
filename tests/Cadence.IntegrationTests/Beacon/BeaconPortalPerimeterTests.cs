using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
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
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using Xunit;

namespace Cadence.IntegrationTests.Beacon;

public sealed class BeaconPortalPerimeterTests : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IDisposable
{
    private const string SampleDigest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret
    private const string TestOidcIssuer = "https://auth.cadence.test/realms/cadence";
    private const string TestOidcSigningSecret = "cadence-test-participant-oidc-hs256-signing-key-0123456789"; // pragma: allowlist secret

    private static readonly SymmetricSecurityKey TestOidcSigningKey =
        new(Encoding.UTF8.GetBytes(TestOidcSigningSecret));

    private static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["q1"] = "voluntary",
        ["q2"] = "withdraw-anytime",
    };

    private static readonly string[] ForbiddenPortalPrefixes =
    [
        "Cadence.Database",
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
        "MassTransit.EntityFrameworkCore",
        "Cadence.Platform.Host",
        "Cadence.Core.GxP",
        "Cadence.Security",
        "Cadence.Workspace",
        "Cadence.Products.",
    ];

    private readonly WebApplicationFactory<Cadence.Platform.Host.Program> _platformFactory;
    private readonly WebApplicationFactory<BeaconPortalEntryPoint> _factory;

    public BeaconPortalPerimeterTests(WebApplicationFactory<BeaconPortalEntryPoint> factory)
    {
        _platformFactory = CreatePlatformHostFactory();
        _factory = factory.WithWebHostBuilder(builder => builder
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
        _factory.Dispose();
        _platformFactory.Dispose();
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreatePlatformHostFactory() =>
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
                string auditDbName = $"beacon-portal-perimeter-audit-{Guid.NewGuid():N}";
                services.RemoveAll<DbContextOptions<AssureDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AssureDbContext>>();
                services.AddDbContext<AssureDbContext>(options =>
                {
                    options.UseInMemoryDatabase(auditDbName);
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<CoreAuditDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CoreAuditDbContext>>();
                services.AddDbContext<CoreAuditDbContext>(options =>
                {
                    options.UseInMemoryDatabase($"{auditDbName}-core");
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<CoreSignatureTokenDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CoreSignatureTokenDbContext>>();
                services.AddDbContext<CoreSignatureTokenDbContext>(options =>
                {
                    options.UseInMemoryDatabase($"{auditDbName}-core-sig");
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.RemoveAll<DbContextOptions<BeaconDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<BeaconDbContext>>();
                services.AddDbContext<BeaconDbContext>(options =>
                {
                    options.UseInMemoryDatabase($"{auditDbName}-beacon");
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.Replace(ServiceDescriptor.Singleton<ISigTokenUseStore, ReplayCache>());
                services.Replace(ServiceDescriptor.Singleton<IBeaconBiometricLivenessEvaluator>(new PortalTestLivenessEvaluator()));
            });
        });

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void BeaconPortalAssembly_HasZeroReferencesToStaffOrAllocateAssemblies()
    {
        Assembly portalAssembly = typeof(BeaconPortalEntryPoint).Assembly;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<Assembly>();
        queue.Enqueue(portalAssembly);
        visited.Add(portalAssembly.GetName().Name!);

        while (queue.Count > 0)
        {
            Assembly current = queue.Dequeue();
            foreach (AssemblyName reference in current.GetReferencedAssemblies())
            {
                string name = reference.Name ?? string.Empty;
                if (string.IsNullOrEmpty(name) || !visited.Add(name))
                {
                    continue;
                }

                try
                {
                    queue.Enqueue(Assembly.Load(reference));
                }
                catch
                {
                    // Framework or platform-specific reference not loaded; name is still checked below.
                }
            }
        }

        visited.Remove("Cadence.Beacon.Portal");

        foreach (string forbidden in ForbiddenPortalPrefixes)
        {
            visited.Should().NotContain(
                name => name.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase),
                "Cadence.Beacon.Portal must remain physically isolated from staff, blinding, GxP, security, and database assemblies across its full transitive closure");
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
    [InlineData("/api/v1/vigil/cases")]
    [InlineData("/api/v1/lens/labs")]
    [InlineData("/api/v1/folio/forms")]
    [InlineData("/api/v1/blueprint/studies")]
    [InlineData("/api/v1/assure/readiness")]
    [InlineData("/api/v1/ai/biometrics/verify-liveness")]
    [KernelRule("K-SCOPE-1")]
    public async Task StaffAndBlindingRoutes_ArePhysicallyBlockedEvenWithValidParticipantToken(string staffRoute)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = _factory.CreateClient();
        HmacParticipantTokenValidator validator = GetHmacValidator();
        string token = validator.IssueParticipantToken(EdgeTenantId.New(), EdgeParticipantId.New());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response = await client.GetAsync(staffRoute, ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantRoutes_RejectMissingNonParticipantStaffAndExpiredTokens()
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

        // An expired pt.* token is rejected with 403.
        HmacParticipantTokenValidator validator = GetHmacValidator();
        string expiredToken = validator.IssueParticipantToken(
            EdgeTenantId.New(),
            EdgeParticipantId.New(),
            displayName: "Expired Participant",
            expiresAtUtc: SystemClock.Instance.UtcNow.AddMinutes(-5));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", expiredToken);
        HttpResponseMessage expiredRejected = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        expiredRejected.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantOidcValidation_AcceptsCadenceParticipantJwt_AndRejectsStaffCadenceWebOrStaffRoleJwt()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        using HttpClient client = _factory.CreateClient();

        // 1. Valid cadence-participant OIDC JWT succeeds.
        string validParticipantJwt = MintOidcJwt(
            sub: participantKey.ToString(),
            tenantId: tenantKey.ToString(),
            audience: BeaconPortalAuthOptions.DefaultOidcAudience,
            azp: "cadence-participant",
            roles: ["participant"],
            studyIds: [studyKey.ToString()]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", validParticipantJwt);
        HttpResponseMessage okResponse = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        okResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Staff cadence-web JWT is rejected even if it carries the participant audience and role.
        string staffClientJwt = MintOidcJwt(
            sub: participantKey.ToString(),
            tenantId: tenantKey.ToString(),
            audience: BeaconPortalAuthOptions.DefaultOidcAudience,
            azp: "cadence-web",
            roles: ["participant"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffClientJwt);
        HttpResponseMessage staffClientRejected = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        staffClientRejected.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Token carrying a staff role (e.g. crc) is rejected.
        string staffRoleJwt = MintOidcJwt(
            sub: participantKey.ToString(),
            tenantId: tenantKey.ToString(),
            audience: BeaconPortalAuthOptions.DefaultOidcAudience,
            azp: "cadence-participant",
            roles: ["participant", "crc"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffRoleJwt);
        HttpResponseMessage staffRoleRejected = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        staffRoleRejected.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 4. Token carrying staff cadence-api audience is rejected.
        string staffAudienceJwt = MintOidcJwt(
            sub: participantKey.ToString(),
            tenantId: tenantKey.ToString(),
            audience: "cadence-api",
            azp: "cadence-participant",
            roles: ["participant"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffAudienceJwt);
        HttpResponseMessage staffAudienceRejected = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        staffAudienceRejected.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void BeaconPortal_FailsClosedOnStartup_WhenNeitherOidcNorExplicitParticipantTokenSecretConfigured()
    {
        using var unconfiguredFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey));

        unconfiguredFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Match("*OIDC_AUTHORITY*ParticipantTokenSecret*");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantEdgeRateLimiting_EnforcesSlidingWindowWithRetryAfter_ForAnonymousAndAuthenticatedTraffic()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using WebApplicationFactory<BeaconPortalEntryPoint> rateLimitedFactory = new WebApplicationFactory<BeaconPortalEntryPoint>()
            .WithWebHostBuilder(builder => builder
                .UseTestBeaconPortalKeys()
                .UseSetting("BeaconPortal:RateLimiting:AnonymousPermitLimit", "2")
                .UseSetting("BeaconPortal:RateLimiting:ParticipantPermitLimit", "3")
                .UseSetting("BeaconPortal:RateLimiting:WindowSeconds", "60")
                .ConfigureTestServices(services =>
                {
                    services.AddHttpClient<BeaconInternalParticipantClient>()
                        .ConfigurePrimaryHttpMessageHandler(() => _platformFactory.Server.CreateHandler());
                }));

        ClinicalStudyId studyKey = ClinicalStudyId.New();

        // Anonymous ingress: 2 permitted (returning 401), 3rd returns 429 + Retry-After.
        using HttpClient anonClient = rateLimitedFactory.CreateClient();
        (await anonClient.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        HttpResponseMessage anonThrottled = await anonClient.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        anonThrottled.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        anonThrottled.Headers.RetryAfter.Should().NotBeNull();

        // Authenticated participant: 3 permitted (returning 200), 4th returns 429 + Retry-After.
        var composite = (CompositeParticipantTokenValidator)rateLimitedFactory.Services.GetRequiredService<IParticipantTokenValidator>();
        string token = composite.HmacValidator!.IssueParticipantToken(
            EdgeTenantId.New(),
            EdgeParticipantId.New(),
            displayName: null,
            studyKey.ToString());
        using HttpClient authClient = rateLimitedFactory.CreateClient();
        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        for (int i = 0; i < 3; i++)
        {
            (await authClient.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        HttpResponseMessage authThrottled = await authClient.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        authThrottled.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        authThrottled.Headers.RetryAfter.Should().NotBeNull();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task InternalBeaconBackend_RejectsUnauthenticatedAndStaffGatewaySecretRequests()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        string internalPath = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/studies/{studyKey}/eligibility";

        // 1. Unauthenticated request to internal Beacon route -> 401.
        using HttpClient anonPlatformClient = _platformFactory.CreateClient();
        HttpResponseMessage unauth = await anonPlatformClient.GetAsync(internalPath, ct);
        unauth.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Staff gateway-signed request -> 401 (internal Beacon route rejects staff gateway headers).
        using HttpClient staffClient = _platformFactory.CreateSignedClient();
        HttpResponseMessage staffRejected = await staffClient.GetAsync(internalPath, ct);
        staffRejected.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 3. Request signed with staff GATEWAY_SECRET instead of BEACON_EDGE_INTERNAL_KEY -> 401.
        using var forgedRequest = new HttpRequestMessage(HttpMethod.Get, internalPath);
        long ts = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        string tenantId = ClinicalTenantId.New().ToString();
        string participantId = ClinicalParticipantId.New().ToString();
        string forgedSig = BeaconInternalEdgeProtocol.ComputeSignature(
            Encoding.UTF8.GetBytes(TestSecurityContext.GatewaySecret),
            "GET",
            internalPath,
            ts,
            tenantId,
            participantId,
            "*",
            "Forged");
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.TenantIdHeader, tenantId);
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.SubjectHeader, participantId);
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.DisplayNameHeader, "Forged");
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.StudiesHeader, "*");
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.TimestampHeader, ts.ToString());
        forgedRequest.Headers.TryAddWithoutValidation(BeaconInternalEdgeProtocol.SignatureHeader, forgedSig);

        HttpResponseMessage forgedRejected = await anonPlatformClient.SendAsync(forgedRequest, ct);
        forgedRejected.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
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
        const string password = "participant-stepup-pass-1!"; // # pragma: allowlist secret

        await PinTemplateAsync(tenantKey, studyKey, ct);
        RegisterCredential(tenantKey, participantKey, password, "Jane Participant");

        using HttpClient client = CreateParticipantClient(tenantKey, studyKey, participantKey, "Jane Participant");

        string comprehensionToken = await ObtainComprehensionTokenAsync(client, tenantKey, studyKey, participantKey, ct);
        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string livenessToken = IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey);

        // Out-of-scope participant consent submission is rejected with 403 even with a valid step-up token.
        string outOfScopeSigToken = await ObtainStepUpTokenAsync(client, password, consentPath, "beacon.consent.capture", ct);
        using var outOfScopeReq = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(otherParticipantKey.Value),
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
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value),
                "ICF-PORTAL", "v1.0", "en-US", comprehensionToken, livenessToken,
                "I consent", SampleDigest)),
        };
        consentReq.Headers.Add(GatewayHeaders.SigToken, consentSigToken);
        HttpResponseMessage consentResponse = await client.SendAsync(consentReq, ct);
        consentResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeConsentConfirmation? confirmation = await consentResponse.Content.ReadFromJsonAsync<EdgeConsentConfirmation>(ct);
        confirmation.Should().NotBeNull();
        confirmation!.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        confirmation.AuditBlockHash.Should().NotBeNullOrWhiteSpace();

        // Verify Part 11 signature audit trail recorded the participant signing event on Platform.Host.
        IGxPMerkleAuditService audit = _platformFactory.Services.GetRequiredService<IGxPMerkleAuditService>();
        (await audit.GetChainAsync(tenantKey, cancellationToken: ct)).Should().Contain(e =>
            e.Action == "ESIGN" && e.ActorId == participantKey.ToString());

        // Duplicate offline replay returns 201 then 200 with the exact same ReceiptId.
        var envelope = new EdgeOfflineSubmissionEnvelope(
            "idem-portal-001",
            "v1.0",
            new EdgeParticipantId(participantKey.Value),
            new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            "sha256:portal-ecoa-1",
            "en-US");

        HttpResponseMessage firstReplay = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/offline-submissions", envelope, ct);
        firstReplay.StatusCode.Should().Be(HttpStatusCode.Created);
        EdgeOfflineSubmissionResult? firstBody = await firstReplay.Content.ReadFromJsonAsync<EdgeOfflineSubmissionResult>(ct);

        HttpResponseMessage secondReplay = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/offline-submissions", envelope, ct);
        secondReplay.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeOfflineSubmissionResult? secondBody = await secondReplay.Content.ReadFromJsonAsync<EdgeOfflineSubmissionResult>(ct);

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
        EdgeParticipantEligibilityStatus? withdrawn = await withdrawResponse.Content.ReadFromJsonAsync<EdgeParticipantEligibilityStatus>(ct);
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
        const string password = "participant-stepup-pass-2!"; // # pragma: allowlist secret

        await PinTemplateAsync(tenantKey, studyKey, ct);
        RegisterCredential(tenantKey, participantKey, password, "StepUp Participant");

        using HttpClient client = CreateParticipantClient(tenantKey, studyKey, participantKey, "StepUp Participant");
        string compToken = await ObtainComprehensionTokenAsync(client, tenantKey, studyKey, participantKey, ct);
        string livenessToken = IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey);

        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string withdrawPath = $"/api/v1/participant/studies/{studyKey}/consent/withdraw";
        var payload = new EdgeConsentSubmissionRequest(
            new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value),
            "ICF-PORTAL", "v1.0", "en-US", compToken, livenessToken,
            "I consent", SampleDigest);

        IGxPMerkleAuditService audit = _platformFactory.Services.GetRequiredService<IGxPMerkleAuditService>();
        int baselineAuditCount = (await audit.GetChainAsync(tenantKey, cancellationToken: ct)).Count;

        // 1. Missing X-Sig-Token on consent -> 401 REAUTHENTICATION_REQUIRED, zero state/audit writes.
        HttpResponseMessage missingConsent = await client.PostAsJsonAsync(consentPath, payload, ct);
        missingConsent.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await missingConsent.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");
        (await audit.GetChainAsync(tenantKey, cancellationToken: ct)).Count.Should().Be(baselineAuditCount);

        // 2. Missing X-Sig-Token on withdraw -> 401 REAUTHENTICATION_REQUIRED.
        HttpResponseMessage missingWithdraw = await client.PostAsJsonAsync(withdrawPath, new { Reason = "Withdraw" }, ct);
        missingWithdraw.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await missingWithdraw.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");
        (await audit.GetChainAsync(tenantKey, cancellationToken: ct)).Count.Should().Be(baselineAuditCount);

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
        (await audit.GetChainAsync(tenantKey, cancellationToken: ct)).Count.Should().Be(baselineAuditCount);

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
        const string password = "participant-rate-pass-3!"; // # pragma: allowlist secret

        RegisterCredential(tenantKey, participantKey, password, "Rate Limited Participant");
        using HttpClient client = CreateParticipantClient(tenantKey, studyKey, participantKey, "Rate Limited Participant");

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
        const string internalBackendUrl = "https://platform-host:8443";
        const string plainHttpInternalBackendUrl = "http://platform-host:8080";
        const string consumeEndpoint = "https://platform-host:8443/internal/v1/beacon/participant/sig-tokens/consume";
        const string plainHttpConsumeEndpoint = "http://platform-host:8080/internal/v1/beacon/participant/sig-tokens/consume";
        const string plainHttpTokenEndpoint = "http://auth.cadence.test/realms/cadence/protocol/openid-connect/token";
        const string signingClientSecret = "prod-participant-esignature-client-secret-01"; // pragma: allowlist secret

        // 1. Production boot MUST FAIL when BeaconPortal:SigTokenStoreEndpoint is unset, even though MediatedSigTokenUseStore is registered.
        using var missingStoreEndpointFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret));
        missingStoreEndpointFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("BeaconPortal:SigTokenStoreEndpoint");

        // 2. Production boot MUST FAIL when BeaconPortal:SigTokenStoreEndpoint is malformed or plain HTTP.
        using var malformedStoreEndpointFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", "not-a-valid-uri"));
        malformedStoreEndpointFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("BeaconPortal:SigTokenStoreEndpoint");

        using var plainHttpStoreEndpointFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", plainHttpConsumeEndpoint));
        plainHttpStoreEndpointFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("https");

        // 3. Production boot MUST FAIL when BEACON_INTERNAL_URL is unset, malformed, or plain HTTP.
        using var missingInternalUrlFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("OIDC_AUTHORITY", TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        missingInternalUrlFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("BEACON_INTERNAL_URL");

        using var malformedInternalUrlFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("BEACON_INTERNAL_URL", "not-a-valid-uri")
            .UseSetting("OIDC_AUTHORITY", TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        malformedInternalUrlFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("BEACON_INTERNAL_URL");

        using var plainHttpInternalUrlFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("BEACON_INTERNAL_URL", plainHttpInternalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        plainHttpInternalUrlFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("https");

        // 4. Production boot MUST FAIL when OIDC_AUTHORITY / OIDC_TOKEN_ENDPOINT is missing or plain HTTP.
        using var missingOidcFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        missingOidcFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("OIDC_TOKEN_ENDPOINT");

        using var plainHttpTokenEndpointFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", TestOidcIssuer)
            .UseSetting("OIDC_TOKEN_ENDPOINT", plainHttpTokenEndpoint)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        plainHttpTokenEndpointFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("https");

        // 5. Production boot MUST FAIL when OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET is missing or whitespace.
        using var missingClientSecretFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", TestOidcIssuer)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        missingClientSecretFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET");

        using var blankClientSecretFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", "   ")
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        blankClientSecretFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET");

        // 6. Production boot SUCCEEDS when HTTPS BEACON_INTERNAL_URL, HTTPS SigTokenStoreEndpoint, BEACON_EDGE_INTERNAL_KEY, HTTPS OIDC authority, and confidential client secret are all configured.
        using WebApplicationFactory<BeaconPortalEntryPoint> prodFactory = new WebApplicationFactory<BeaconPortalEntryPoint>()
            .WithWebHostBuilder(builder => builder
                .UseEnvironment("Production")
                .UseTestBeaconPortalKeys()
                .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
                .UseSetting("OIDC_AUTHORITY", TestOidcIssuer)
                .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
                .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        using HttpClient client = prodFactory.CreateClient();
        HttpResponseMessage ready = await client.GetAsync("/healthz/ready", ct);
        ready.StatusCode.Should().Be(HttpStatusCode.OK);
        prodFactory.Services.GetRequiredService<IParticipantCredentialVerifier>()
            .Should().BeOfType<KeycloakParticipantCredentialVerifier>();

        // 7. Test environment boots consistently without BEACON_INTERNAL_URL or BeaconPortal:SigTokenStoreEndpoint (matching verifier Test handling).
        using WebApplicationFactory<BeaconPortalEntryPoint> testEnvFactory = new WebApplicationFactory<BeaconPortalEntryPoint>()
            .WithWebHostBuilder(builder => builder
                .UseEnvironment("Test")
                .UseTestBeaconPortalKeys());
        using HttpClient testEnvClient = testEnvFactory.CreateClient();
        HttpResponseMessage testReady = await testEnvClient.GetAsync("/healthz/ready", ct);
        testReady.StatusCode.Should().Be(HttpStatusCode.OK);
        IParticipantSigTokenUseStore testStore = testEnvFactory.Services.GetRequiredService<IParticipantSigTokenUseStore>();
        bool firstUse = await testStore.TryRecordFirstUseAsync("test-env-fallback-jti", SystemClock.Instance.UtcNow.AddSeconds(30), ct);
        firstUse.Should().BeTrue();
        bool replayUse = await testStore.TryRecordFirstUseAsync("test-env-fallback-jti", SystemClock.Instance.UtcNow.AddSeconds(30), ct);
        replayUse.Should().BeFalse();

        // 8. Replacing IParticipantSigTokenUseStore with non-durable InMemoryParticipantSigTokenReplayCache must fail fast in Production.
        using var nonDurableFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint)
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IParticipantSigTokenUseStore>();
                services.AddSingleton<IParticipantSigTokenUseStore>(sp =>
                    new InMemoryParticipantSigTokenReplayCache(sp.GetRequiredService<IClock>()));
            }));

        nonDurableFactory.ValidateStartup().Should().BeNull();
        ParticipantSigTokenUseStoreStartupCheck startupCheck = nonDurableFactory.Services
            .GetServices<IHostedService>()
            .OfType<ParticipantSigTokenUseStoreStartupCheck>()
            .Single();

        Func<Task> bootNonDurable = () => startupCheck.StartAsync(ct);
        await bootNonDurable.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*process memory*");
    }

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
            string jwt = MintOidcJwt(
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
                .UseSetting("OIDC_TOKEN_ENDPOINT", $"{TestOidcIssuer}/protocol/openid-connect/token")
                .ConfigureTestServices(services =>
                {
                    services.Configure<BeaconPortalAuthOptions>(options =>
                    {
                        options.OidcValidIssuer = TestOidcIssuer;
                        options.OidcSigningKey = TestOidcSigningKey;
                        options.OidcAudience = BeaconPortalAuthOptions.DefaultOidcAudience;
                    });
                    services.AddHttpClient<KeycloakParticipantCredentialVerifier>()
                        .ConfigurePrimaryHttpMessageHandler(() => keycloakHandler);
                }));

        string bearerJwt = MintOidcJwt(
            sub: participantKey.ToString(),
            tenantId: tenantKey.ToString(),
            audience: BeaconPortalAuthOptions.DefaultOidcAudience,
            azp: "cadence-participant",
            roles: ["participant"]);

        using HttpClient client = keycloakPortalFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerJwt);

        // 1. Valid Keycloak response with matching sub succeeds and revokes ephemeral session.
        HttpResponseMessage okResponse = await client.PostAsJsonAsync(
            ParticipantSignatureVerificationEndpoints.Path,
            new ParticipantSignatureVerificationRequest(null, "good-pass", "654321", consentPath, "beacon.consent.capture", null),
            ct);
        okResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        ParticipantSignatureTokenResponse? issued = await okResponse.Content.ReadFromJsonAsync<ParticipantSignatureTokenResponse>(ct);
        issued.Should().NotBeNull();
        issued!.SigToken.Should().NotBeNullOrWhiteSpace();
        logoutInvoked.Should().BeTrue();

        // 2. Mismatched sub from Keycloak token endpoint is rejected with 401 INVALID_CREDENTIALS.
        HttpResponseMessage mismatchResponse = await client.PostAsJsonAsync(
            ParticipantSignatureVerificationEndpoints.Path,
            new ParticipantSignatureVerificationRequest(null, "wrong-sub-pass", null, consentPath, "beacon.consent.capture", null),
            ct);
        mismatchResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await mismatchResponse.Content.ReadAsStringAsync(ct)).Should().Contain("INVALID_CREDENTIALS");
    }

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
        string consumeEndpoint = $"http://localhost{BeaconInternalEdgeProtocol.SigTokenConsumePath}";

        await PinTemplateAsync(tenantKey, studyKey, ct);

        WebApplicationFactory<BeaconPortalEntryPoint> CreateReplica() =>
            new WebApplicationFactory<BeaconPortalEntryPoint>()
                .WithWebHostBuilder(builder => builder
                    .UseTestBeaconPortalKeys()
                    .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint)
                    .ConfigureTestServices(services =>
                    {
                        services.AddHttpClient<BeaconInternalParticipantClient>()
                            .ConfigurePrimaryHttpMessageHandler(() => _platformFactory.Server.CreateHandler());
                        services.AddHttpClient(MediatedSigTokenUseStore.HttpClientName)
                            .ConfigurePrimaryHttpMessageHandler(() => _platformFactory.Server.CreateHandler());
                    }));

        using WebApplicationFactory<BeaconPortalEntryPoint> replicaA = CreateReplica();
        using WebApplicationFactory<BeaconPortalEntryPoint> replicaB = CreateReplica();

        ((InMemoryParticipantCredentialVerifier)replicaA.Services.GetRequiredService<IParticipantCredentialVerifier>())
            .RegisterCredential(new EdgeTenantId(tenantKey.Value), new EdgeParticipantId(participantKey.Value), password, "Cross Replica Participant");

        var validatorA = ((CompositeParticipantTokenValidator)replicaA.Services.GetRequiredService<IParticipantTokenValidator>()).HmacValidator!;
        string bearerToken = validatorA.IssueParticipantToken(
            new EdgeTenantId(tenantKey.Value),
            new EdgeParticipantId(participantKey.Value),
            "Cross Replica Participant",
            studyKey.ToString());

        using HttpClient clientA = replicaA.CreateClient();
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        using HttpClient clientB = replicaB.CreateClient();
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        string compToken = await ObtainComprehensionTokenAsync(clientA, tenantKey, studyKey, participantKey, ct);
        string livenessToken = IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey);
        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string sigToken = await ObtainStepUpTokenAsync(clientA, password, consentPath, "beacon.consent.capture", ct);

        var consentPayload = new EdgeConsentSubmissionRequest(
            new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
            new EdgeParticipantId(participantKey.Value), "ICF-PORTAL", "v1.0", "en-US",
            compToken, livenessToken, "I consent across replicas", SampleDigest);

        // First use on Replica A succeeds and records the token in Platform.Host's shared ISigTokenUseStore.
        using var reqA = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(consentPayload) };
        reqA.Headers.Add(GatewayHeaders.SigToken, sigToken);
        HttpResponseMessage resA = await clientA.SendAsync(reqA, ct);
        resA.StatusCode.Should().Be(HttpStatusCode.OK);

        // Replaying the exact same X-Sig-Token against Replica B returns 401 REAUTHENTICATION_REQUIRED (via 409 Conflict from Platform.Host).
        using var reqB = new HttpRequestMessage(HttpMethod.Post, consentPath) { Content = JsonContent.Create(consentPayload) };
        reqB.Headers.Add(GatewayHeaders.SigToken, sigToken);
        HttpResponseMessage resB = await clientB.SendAsync(reqB, ct);
        resB.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await resB.Content.ReadAsStringAsync(ct)).Should().Contain(ParticipantSigTokenVerifier.ReauthenticationRequired);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task InternalSigTokenConsumeEndpoint_RejectsUnsignedAndStaffSignedRequests()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var payload = new EdgeSigTokenConsumeRequest([new EdgeSigTokenConsumeItem("jti-test-1", SystemClock.Instance.UtcNow.AddMinutes(1))]);

        // 1. Unsigned direct POST -> 401 Unauthorized.
        using HttpClient anonClient = _platformFactory.CreateClient();
        HttpResponseMessage unsignedResponse = await anonClient.PostAsJsonAsync(BeaconInternalEdgeProtocol.SigTokenConsumePath, payload, ct);
        unsignedResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Staff gateway-signed POST (X-Gateway-Signature) -> 401 Unauthorized.
        using HttpClient staffClient = _platformFactory.CreateSignedClient();
        HttpResponseMessage staffResponse = await staffClient.PostAsJsonAsync(BeaconInternalEdgeProtocol.SigTokenConsumePath, payload, ct);
        staffResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 3. Validly HMAC-signed POST with tampered body (altered token_id) -> 401 Unauthorized.
        byte[] keyBytes = Encoding.UTF8.GetBytes(TestSecurityContext.BeaconEdgeInternalKey);
        string tenantId = ClinicalTenantId.New().ToString();
        string participantId = ClinicalParticipantId.New().ToString();
        string encodedDisplayName = BeaconInternalEdgeProtocol.EncodeDisplayName("Signed Participant");
        long ts = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        byte[] signedBodyBytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        string validSig = BeaconInternalEdgeProtocol.ComputeSignature(
            keyBytes,
            HttpMethod.Post.Method,
            BeaconInternalEdgeProtocol.SigTokenConsumePath,
            ts,
            tenantId,
            participantId,
            string.Empty,
            encodedDisplayName,
            verifiedSigTokenId: null,
            bodySha256Hex: BeaconInternalEdgeProtocol.ComputeBodySha256Hex(signedBodyBytes));

        var tamperedPayload = new EdgeSigTokenConsumeRequest([new EdgeSigTokenConsumeItem("jti-tampered-999", SystemClock.Instance.UtcNow.AddMinutes(1))]);
        byte[] tamperedBytes = JsonSerializer.SerializeToUtf8Bytes(tamperedPayload);
        using HttpRequestMessage tamperedReq = CreateSignedConsumeRequest(tamperedBytes, tenantId, participantId, ts, validSig);
        HttpResponseMessage tamperedResponse = await anonClient.SendAsync(tamperedReq, ct);
        tamperedResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 4. Validly HMAC-signed POST with retain_until in the past -> 400 Bad Request (INVALID_SIG_TOKEN_RETENTION).
        var pastPayload = new EdgeSigTokenConsumeRequest([new EdgeSigTokenConsumeItem("jti-past-1", SystemClock.Instance.UtcNow.AddSeconds(-5))]);
        byte[] pastBytes = JsonSerializer.SerializeToUtf8Bytes(pastPayload);
        string pastSig = BeaconInternalEdgeProtocol.ComputeSignature(
            keyBytes, HttpMethod.Post.Method, BeaconInternalEdgeProtocol.SigTokenConsumePath, ts,
            tenantId, participantId, string.Empty, encodedDisplayName, verifiedSigTokenId: null,
            bodySha256Hex: BeaconInternalEdgeProtocol.ComputeBodySha256Hex(pastBytes));
        using HttpRequestMessage pastReq = CreateSignedConsumeRequest(pastBytes, tenantId, participantId, ts, pastSig);
        HttpResponseMessage pastResponse = await anonClient.SendAsync(pastReq, ct);
        pastResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await pastResponse.Content.ReadAsStringAsync(ct)).Should().Contain("INVALID_SIG_TOKEN_RETENTION");

        // 5. Validly HMAC-signed POST with retain_until beyond max token lifetime + skew -> 400 Bad Request (INVALID_SIG_TOKEN_RETENTION).
        var farFuturePayload = new EdgeSigTokenConsumeRequest([new EdgeSigTokenConsumeItem("jti-far-1", SystemClock.Instance.UtcNow.AddMinutes(10))]);
        byte[] farFutureBytes = JsonSerializer.SerializeToUtf8Bytes(farFuturePayload);
        string farFutureSig = BeaconInternalEdgeProtocol.ComputeSignature(
            keyBytes, HttpMethod.Post.Method, BeaconInternalEdgeProtocol.SigTokenConsumePath, ts,
            tenantId, participantId, string.Empty, encodedDisplayName, verifiedSigTokenId: null,
            bodySha256Hex: BeaconInternalEdgeProtocol.ComputeBodySha256Hex(farFutureBytes));
        using HttpRequestMessage farFutureReq = CreateSignedConsumeRequest(farFutureBytes, tenantId, participantId, ts, farFutureSig);
        HttpResponseMessage farFutureResponse = await anonClient.SendAsync(farFutureReq, ct);
        farFutureResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await farFutureResponse.Content.ReadAsStringAsync(ct)).Should().Contain("INVALID_SIG_TOKEN_RETENTION");
    }

    private static HttpRequestMessage CreateSignedConsumeRequest(
        byte[] bodyBytes,
        string tenantId,
        string participantId,
        long timestamp,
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
        request.Headers.Add(BeaconInternalEdgeProtocol.SignatureHeader, signature);
        return request;
    }

    private sealed class MockKeycloakHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private HmacParticipantTokenValidator GetHmacValidator()
    {
        var composite = (CompositeParticipantTokenValidator)_factory.Services.GetRequiredService<IParticipantTokenValidator>();
        return composite.HmacValidator!;
    }

    private static string MintOidcJwt(
        string sub,
        string tenantId,
        string audience,
        string azp,
        IReadOnlyList<string> roles,
        IReadOnlyList<string>? studyIds = null)
    {
        DateTime now = SystemClock.Instance.UtcNow.UtcDateTime;
        var claims = new List<Claim>
        {
            new("sub", sub),
            new("tenant_id", tenantId),
            new("azp", azp),
            new("preferred_username", "participant.oidc"),
        };
        foreach (string role in roles)
        {
            claims.Add(new Claim("role", role));
        }

        if (studyIds is not null)
        {
            foreach (string studyId in studyIds)
            {
                claims.Add(new Claim("study_ids", studyId));
            }
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = TestOidcIssuer,
            Audience = audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now.AddMinutes(-1),
            Expires = now.AddMinutes(10),
            SigningCredentials = new SigningCredentials(TestOidcSigningKey, SecurityAlgorithms.HmacSha256),
        };
        var handler = new JwtSecurityTokenHandler();
        return handler.WriteToken(handler.CreateToken(descriptor));
    }

    private async Task PinTemplateAsync(ClinicalTenantId tenantKey, ClinicalStudyId studyKey, CancellationToken ct)
    {
        using IServiceScope scope = _platformFactory.Services.CreateScope();
        IBeaconConsentService consentService = scope.ServiceProvider.GetRequiredService<IBeaconConsentService>();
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
        verifier.RegisterCredential(new EdgeTenantId(tenantKey.Value), new EdgeParticipantId(participantKey.Value), password, displayName);
    }

    private HttpClient CreateParticipantClient(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        string displayName)
    {
        HmacParticipantTokenValidator validator = GetHmacValidator();
        string token = validator.IssueParticipantToken(
            new EdgeTenantId(tenantKey.Value),
            new EdgeParticipantId(participantKey.Value),
            displayName,
            studyKey.ToString());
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
            new EdgeComprehensionAttemptRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeParticipantId(participantKey.Value), "ICF-PORTAL", "v1.0", "en-US", SampleDigest, DefaultAnswerKey),
            ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeComprehensionAttemptOutcome? outcome = await response.Content.ReadFromJsonAsync<EdgeComprehensionAttemptOutcome>(ct);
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

    private sealed class PortalTestLivenessEvaluator : IBeaconBiometricLivenessEvaluator
    {
        public Task<BeaconBiometricLivenessVerdict> EvaluateAsync(
            BeaconBiometricLivenessCheck check,
            CancellationToken cancellationToken = default)
        {
            if (string.Equals(check.ChallengeId, "force-unavailable", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new BeaconBiometricLivenessVerdict(
                    BeaconBiometricLivenessVerdictStatus.Unavailable, 0m, "Biometric upstream unavailable"));
            }

            return Task.FromResult(new BeaconBiometricLivenessVerdict(
                BeaconBiometricLivenessVerdictStatus.Verified, 0.96m, null));
        }
    }

    private static readonly string ValidPngFrameBase64 = Convert.ToBase64String(
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
    ]);

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantEdgeEconsentFlow_TemplateComprehensionLivenessAndCapture_SucceedsThroughPortalBff()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        using IServiceScope consentScope = _platformFactory.Services.CreateScope();
        IBeaconConsentService consentService = consentScope.ServiceProvider.GetRequiredService<IBeaconConsentService>();
        var staffCaller = new GxPCallerContext(
            "crc-portal-edge",
            tenantKey,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-01"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null,
            "CRC Portal Edge");

        await consentService.PinTemplateAsync(
            staffCaller,
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(
                "ICF-PORTAL", "v1.0", "es-ES", "P-1.0", SampleDigest, 80, false, DateTimeOffset.UnixEpoch, DefaultAnswerKey,
                TemplateTitle: "Consentimiento Informado",
                Clauses: [new ConsentClause("c1", "Participación Voluntaria", "Usted puede retirarse en cualquier momento.")],
                ComprehensionQuestions: [new ConsentComprehensionQuestion("q1", "¿Es voluntaria su participación?", ["voluntary", "mandatory"])]),
            ct);

        RegisterCredential(tenantKey, participantKey, "PortalEdgePass!99", "Elena Vance");
        using HttpClient client = CreateParticipantClient(tenantKey, studyKey, participantKey, "Elena Vance");

        // 1. Fetch localized template with query string (?locale=es) through Portal BFF.
        HttpResponseMessage templateResponse = await client.GetAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/template?locale=es", ct);
        templateResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantConsentTemplate? template = await templateResponse.Content.ReadFromJsonAsync<EdgeParticipantConsentTemplate>(ct);
        template.Should().NotBeNull();
        template!.Locale.Should().Be("es-ES");
        template.TemplateTitle.Should().Be("Consentimiento Informado");
        template.DocumentDigestSha256.Should().Be(SampleDigest);
        template.Clauses.Should().ContainSingle();
        template.Questions.Should().ContainSingle();

        // 2. Submit comprehension check through /consent/comprehension alias.
        HttpResponseMessage compResponse = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/comprehension",
            new EdgeComprehensionAttemptRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeParticipantId(participantKey.Value),
                "ICF-PORTAL", "v1.0", "es-ES", SampleDigest, DefaultAnswerKey),
            ct);
        compResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeComprehensionAttemptOutcome? compOutcome = await compResponse.Content.ReadFromJsonAsync<EdgeComprehensionAttemptOutcome>(ct);
        compOutcome.Should().NotBeNull();
        compOutcome!.Passed.Should().BeTrue();
        compOutcome.AttestationToken.Should().NotBeNullOrWhiteSpace();

        // 3. Unavailable liveness returns 503 Service Unavailable.
        HttpResponseMessage unavailableLiveness = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/liveness",
            new EdgeParticipantLivenessRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), [ValidPngFrameBase64], "force-unavailable"),
            ct);
        unavailableLiveness.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // 4. Valid liveness frames return 200 OK with single-use 15-minute token.
        HttpResponseMessage livenessResponse = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/liveness",
            new EdgeParticipantLivenessRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), [ValidPngFrameBase64], "blink"),
            ct);
        livenessResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantLivenessOutcome? livenessOutcome = await livenessResponse.Content.ReadFromJsonAsync<EdgeParticipantLivenessOutcome>(ct);
        livenessOutcome.Should().NotBeNull();
        livenessOutcome!.IsLive.Should().BeTrue();
        livenessOutcome.LivenessToken.Should().NotBeNullOrWhiteSpace();

        // 5. Capture Part 11 consent using step-up sig token + comprehension token + liveness token.
        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string sigToken = await ObtainStepUpTokenAsync(
            client, "PortalEdgePass!99", consentPath, "beacon.consent.capture", ct);
        using var captureRequest = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), "ICF-PORTAL", "v1.0", "es-ES",
                compOutcome.AttestationToken!, livenessOutcome.LivenessToken!, "I agree to participate", SampleDigest)),
        };
        captureRequest.Headers.Add(GatewayHeaders.SigToken, sigToken);
        HttpResponseMessage captureResponse = await client.SendAsync(captureRequest, ct);
        captureResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void PlatformHost_GatewayTenantDiffersFromRawTenantClaim_ResolvesGatewayTenantAndFailsClosed()
    {
        Guid gatewayTenantId = Guid.CreateVersion7();
        Guid spoofedClaimTenantId = Guid.CreateVersion7();

        var resolver = new StubTenantCodeResolver(new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase)
        {
            ["tenant-gateway"] = gatewayTenantId,
            [spoofedClaimTenantId.ToString("D")] = spoofedClaimTenantId,
        });

        // Case 1: Gateway principal tenant differs from raw tenant_id claim -> gateway principal wins.
        var httpContextWithValidGateway = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", "staff-user-1"),
                new Claim("tenant_id", spoofedClaimTenantId.ToString("D")),
            ],
            "TestAuth")),
        };
        httpContextWithValidGateway.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
        {
            UserId = "staff-user-1",
            TenantId = "tenant-gateway",
            Roles = ["crc"],
            RawRoles = ["crc"],
        };

        var accessorWithValidGateway = new CurrentTenantAccessor(
            resolver,
            new HttpContextAccessor { HttpContext = httpContextWithValidGateway });
        accessorWithValidGateway.GetCurrentTenantId().Should().Be(gatewayTenantId);

        // Case 2: Gateway principal tenant is unknown while raw tenant_id claim is a valid GUID -> fails closed (null).
        var httpContextWithUnknownGateway = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", "staff-user-1"),
                new Claim("tenant_id", spoofedClaimTenantId.ToString("D")),
            ],
            "TestAuth")),
        };
        httpContextWithUnknownGateway.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
        {
            UserId = "staff-user-1",
            TenantId = "tenant-unknown",
            Roles = ["crc"],
            RawRoles = ["crc"],
        };

        var accessorWithUnknownGateway = new CurrentTenantAccessor(
            resolver,
            new HttpContextAccessor { HttpContext = httpContextWithUnknownGateway });
        accessorWithUnknownGateway.GetCurrentTenantId().Should().BeNull();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task ParticipantConsentCapture_SatisfiesPendingReconsentRequirement_AndRejectsPlaceholderDigestAndEmptyAttestations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        using IServiceScope consentScope = _platformFactory.Services.CreateScope();
        IBeaconConsentService consentService = consentScope.ServiceProvider.GetRequiredService<IBeaconConsentService>();
        GxPCallerContext staffCaller = new(
            "pi-reconsent-1",
            tenantKey,
            new HashSet<string>(["pi"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        await consentService.PinTemplateAsync(
            staffCaller,
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(
                "ICF-MAIN", "v2.0", "en", "P-2.0", SampleDigest, 80, true, DateTimeOffset.UnixEpoch, DefaultAnswerKey),
            ct);
        await consentService.RequireReconsentAsync(
            staffCaller,
            tenantKey,
            studyKey,
            participantKey,
            "ICF-MAIN",
            "v2.0",
            "Protocol amendment v2.0 requires re-consent",
            ct);

        RegisterCredential(tenantKey, participantKey, "ReconsentPass!99", "Alex Rivera");
        using HttpClient client = CreateParticipantClient(tenantKey, studyKey, participantKey, "Alex Rivera");

        // Confirm pending re-consent requirement is open before signing.
        HttpResponseMessage beforeEligibility = await client.GetAsync(
            $"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        beforeEligibility.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantEligibilityStatus? beforeStatus =
            await beforeEligibility.Content.ReadFromJsonAsync<EdgeParticipantEligibilityStatus>(ct);
        beforeStatus.Should().NotBeNull();
        beforeStatus!.PendingReconsentRevisions.Should().Contain("v2.0");

        // 1. Server rejects 64-zero placeholder digest and empty attestation tokens.
        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string badSigToken = await ObtainStepUpTokenAsync(
            client, "ReconsentPass!99", consentPath, "beacon.consent.capture", ct);
        using var placeholderRequest = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v2.0", "en",
                string.Empty, string.Empty, "Re-consent acknowledgment", new string('0', 64))),
        };
        placeholderRequest.Headers.Add(GatewayHeaders.SigToken, badSigToken);
        HttpResponseMessage placeholderResponse = await client.SendAsync(placeholderRequest, ct);
        placeholderResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        string placeholderBody = await placeholderResponse.Content.ReadAsStringAsync(ct);
        placeholderBody.Should().Contain("BEACON.DIGEST_MISMATCH");

        // 2. Valid comprehension + liveness + real digest closes the pending re-consent requirement.
        HttpResponseMessage compResponse = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/comprehension",
            new EdgeComprehensionAttemptRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeParticipantId(participantKey.Value),
                "ICF-MAIN", "v2.0", "en", SampleDigest, DefaultAnswerKey),
            ct);
        compResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeComprehensionAttemptOutcome? compOutcome =
            await compResponse.Content.ReadFromJsonAsync<EdgeComprehensionAttemptOutcome>(ct);
        compOutcome!.Passed.Should().BeTrue();

        string livenessToken = IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey);
        string validSigToken = await ObtainStepUpTokenAsync(
            client, "ReconsentPass!99", consentPath, "beacon.consent.capture", ct);
        using var validRequest = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v2.0", "en",
                compOutcome.AttestationToken!, livenessToken, "Re-consent acknowledgment", SampleDigest)),
        };
        validRequest.Headers.Add(GatewayHeaders.SigToken, validSigToken);
        HttpResponseMessage validResponse = await client.SendAsync(validRequest, ct);
        validResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Eligibility now shows active consent and zero pending re-consent requirements.
        HttpResponseMessage afterEligibility = await client.GetAsync(
            $"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        afterEligibility.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantEligibilityStatus? afterStatus =
            await afterEligibility.Content.ReadFromJsonAsync<EdgeParticipantEligibilityStatus>(ct);
        afterStatus.Should().NotBeNull();
        afterStatus!.HasActiveConsent.Should().BeTrue();
        afterStatus.ActiveConsentRevision.Should().Be("v2.0");
        afterStatus.PendingReconsentRevisions.Should().BeEmpty();
    }

    private sealed class StubTenantCodeResolver(IReadOnlyDictionary<string, Guid> map) : ITenantCodeResolver
    {
        public Guid? ResolveTenantId(string tenantCode) =>
            map.TryGetValue(tenantCode, out Guid id) ? id : null;

        public ValueTask<Guid?> ResolveTenantIdAsync(string tenantCode, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(ResolveTenantId(tenantCode));

        public Task<IReadOnlyList<Guid>> ListActiveTenantIdsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>(map.Values.Distinct().ToArray());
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
