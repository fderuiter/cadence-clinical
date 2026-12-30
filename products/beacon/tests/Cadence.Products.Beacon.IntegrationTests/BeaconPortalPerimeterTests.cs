using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Identity;
using Cadence.Kernel.Time;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// Perimeter, assembly-isolation (PLAT-UNIQUE-003), OIDC/HMAC auth, rate-limiting, and production boot tests
/// for <see cref="BeaconPortalEntryPoint"/> against a co-located <see cref="SingleProductTestHost"/> Beacon host.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconPortalPerimeterTests : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IAsyncLifetime
{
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

    private readonly WebApplicationFactory<BeaconPortalEntryPoint> _baseFactory;
    private SingleProductTestHost _backendHost = null!;
    private WebApplicationFactory<BeaconPortalEntryPoint> _factory = null!;

    /// <summary>
    /// Initializes a new instance of the <see cref="BeaconPortalPerimeterTests"/> class.
    /// </summary>
    public BeaconPortalPerimeterTests(WebApplicationFactory<BeaconPortalEntryPoint> factory)
    {
        _baseFactory = factory;
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _backendHost = await BeaconIntegrationHostSupport.StartInMemoryBeaconHostAsync(
            $"beacon-portal-perimeter-{Guid.NewGuid():N}");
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
    /// Verifies PLAT-UNIQUE-003 physical isolation of <c>Cadence.Beacon.Portal</c> from staff, blinding,
    /// GxP, security, and database assemblies across its full transitive closure.
    /// </summary>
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

    /// <summary>
    /// Verifies anonymous health and status endpoints on <c>Cadence.Beacon.Portal</c> return 200 OK.
    /// </summary>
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

    /// <summary>
    /// Verifies staff and blinding routes are physically blocked with 403 even with a valid participant token.
    /// </summary>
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
        HmacParticipantTokenValidator validator = BeaconIntegrationHostSupport.GetHmacValidator(_factory);
        string token = validator.IssueParticipantToken(EdgeTenantId.New(), EdgeParticipantId.New());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response = await client.GetAsync(staffRoute, ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// Verifies participant routes reject missing, staff, and expired tokens.
    /// </summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantRoutes_RejectMissingNonParticipantStaffAndExpiredTokens()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = _factory.CreateClient();
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        HttpResponseMessage unauthenticated = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        unauthenticated.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "staff-jwt-token-not-participant");
        HttpResponseMessage staffRejected = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        staffRejected.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        HmacParticipantTokenValidator validator = BeaconIntegrationHostSupport.GetHmacValidator(_factory);
        string expiredToken = validator.IssueParticipantToken(
            EdgeTenantId.New(),
            EdgeParticipantId.New(),
            displayName: "Expired Participant",
            expiresAtUtc: SystemClock.Instance.UtcNow.AddMinutes(-5));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", expiredToken);
        HttpResponseMessage expiredRejected = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        expiredRejected.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// Verifies OIDC validation accepts <c>cadence-participant</c> JWTs and rejects staff client, role, or audience JWTs.
    /// </summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantOidcValidation_AcceptsCadenceParticipantJwt_AndRejectsStaffCadenceWebOrStaffRoleJwt()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        using HttpClient client = _factory.CreateClient();

        string validParticipantJwt = BeaconIntegrationHostSupport.MintOidcJwt(
            sub: participantKey.ToString(),
            tenantId: tenantKey.ToString(),
            audience: BeaconPortalAuthOptions.DefaultOidcAudience,
            azp: "cadence-participant",
            roles: ["participant"],
            studyIds: [studyKey.ToString()]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", validParticipantJwt);
        HttpResponseMessage okResponse = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        okResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        string staffClientJwt = BeaconIntegrationHostSupport.MintOidcJwt(
            sub: participantKey.ToString(),
            tenantId: tenantKey.ToString(),
            audience: BeaconPortalAuthOptions.DefaultOidcAudience,
            azp: "cadence-web",
            roles: ["participant"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffClientJwt);
        HttpResponseMessage staffClientRejected = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        staffClientRejected.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        string staffRoleJwt = BeaconIntegrationHostSupport.MintOidcJwt(
            sub: participantKey.ToString(),
            tenantId: tenantKey.ToString(),
            audience: BeaconPortalAuthOptions.DefaultOidcAudience,
            azp: "cadence-participant",
            roles: ["participant", "crc"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffRoleJwt);
        HttpResponseMessage staffRoleRejected = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        staffRoleRejected.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        string staffAudienceJwt = BeaconIntegrationHostSupport.MintOidcJwt(
            sub: participantKey.ToString(),
            tenantId: tenantKey.ToString(),
            audience: "cadence-api",
            azp: "cadence-participant",
            roles: ["participant"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", staffAudienceJwt);
        HttpResponseMessage staffAudienceRejected = await client.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        staffAudienceRejected.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// Verifies <c>Cadence.Beacon.Portal</c> fails closed on startup when neither OIDC nor participant token secret is configured.
    /// </summary>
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

    /// <summary>
    /// Verifies sliding-window rate limiting with <c>Retry-After</c> for both anonymous and authenticated participant traffic.
    /// </summary>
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
                        .ConfigurePrimaryHttpMessageHandler(() => _backendHost.Server.CreateHandler());
                }));

        ClinicalStudyId studyKey = ClinicalStudyId.New();

        using HttpClient anonClient = rateLimitedFactory.CreateClient();
        (await anonClient.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        HttpResponseMessage anonThrottled = await anonClient.GetAsync($"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        anonThrottled.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        anonThrottled.Headers.RetryAfter.Should().NotBeNull();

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

    /// <summary>
    /// Verifies Production startup validation for HTTPS endpoints, OIDC credentials, and durable sig-token replay stores.
    /// </summary>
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

        using var missingStoreEndpointFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret));
        missingStoreEndpointFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("BeaconPortal:SigTokenStoreEndpoint");

        using var malformedStoreEndpointFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", "not-a-valid-uri"));
        malformedStoreEndpointFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("BeaconPortal:SigTokenStoreEndpoint");

        using var plainHttpStoreEndpointFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", plainHttpConsumeEndpoint));
        plainHttpStoreEndpointFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("https");

        using var missingInternalUrlFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        missingInternalUrlFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("BEACON_INTERNAL_URL");

        using var malformedInternalUrlFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("BEACON_INTERNAL_URL", "not-a-valid-uri")
            .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        malformedInternalUrlFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("BEACON_INTERNAL_URL");

        using var plainHttpInternalUrlFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("BEACON_INTERNAL_URL", plainHttpInternalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        plainHttpInternalUrlFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("https");

        using var missingOidcFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        missingOidcFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("OIDC_AUTHORITY");

        using var hmacFallbackInProdFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseTestBeaconPortalKeys()
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        hmacFallbackInProdFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("HMAC");

        using var plainHttpTokenEndpointFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
            .UseSetting("OIDC_TOKEN_ENDPOINT", plainHttpTokenEndpoint)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        plainHttpTokenEndpointFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("https");

        using var missingClientSecretFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        missingClientSecretFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET");

        using var blankClientSecretFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
            .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", "   ")
            .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        blankClientSecretFactory.ValidateStartup()
            .Should().BeOfType<OptionsValidationException>()
            .Which.Message.Should().Contain("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET");

        using WebApplicationFactory<BeaconPortalEntryPoint> prodFactory = new WebApplicationFactory<BeaconPortalEntryPoint>()
            .WithWebHostBuilder(builder => builder
                .UseEnvironment("Production")
                .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
                .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
                .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
                .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
                .UseSetting("OIDC_PARTICIPANT_SIGNATURE_CLIENT_SECRET", signingClientSecret)
                .UseSetting("BeaconPortal:SigTokenStoreEndpoint", consumeEndpoint));
        using HttpClient client = prodFactory.CreateClient();
        HttpResponseMessage ready = await client.GetAsync("/healthz/ready", ct);
        ready.StatusCode.Should().Be(HttpStatusCode.OK);
        prodFactory.Services.GetRequiredService<IParticipantCredentialVerifier>()
            .Should().BeOfType<KeycloakParticipantCredentialVerifier>();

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

        using var nonDurableFactory = new StartupValidationFactory<BeaconPortalEntryPoint>(builder => builder
            .UseEnvironment("Production")
            .UseSetting("BEACON_PORTAL_SIGNATURE_SECRET", TestSecurityContext.BeaconPortalSignatureSecret)
            .UseSetting("BEACON_EDGE_INTERNAL_KEY", TestSecurityContext.BeaconEdgeInternalKey)
            .UseSetting("BEACON_INTERNAL_URL", internalBackendUrl)
            .UseSetting("OIDC_AUTHORITY", BeaconIntegrationHostSupport.TestOidcIssuer)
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

    /// <summary>
    /// Verifies the declarative <see cref="BeaconPublicEdgeAllowlist"/> fails closed with 404 Not Found
    /// on undeclared participant subpaths and malformed study GUIDs (<c>PLAT-NFR-701</c>).
    /// </summary>
    [Theory]
    [InlineData("/api/v1/participant/admin")]
    [InlineData("/api/v1/participant/randomization")]
    [InlineData("/api/v1/participant/studies/00000000-0000-0000-0000-000000000001/randomization")]
    [InlineData("/api/v1/participant/studies/00000000-0000-0000-0000-000000000001/treatment-arm")]
    [InlineData("/api/v1/participant/studies/not-a-guid/eligibility")]
    [InlineData("/api/v1/participant/studies/00000000-0000-0000-0000-000000000000/eligibility")]
    [KernelRule("K-SCOPE-1")]
    public async Task DeclarativeAllowlist_UndeclaredParticipantSubpaths_Return404(string path)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = BeaconIntegrationHostSupport.CreateParticipantClient(
            _factory,
            ClinicalTenantId.New(),
            new ClinicalStudyId(Guid.Parse("00000000-0000-0000-0000-000000000001")),
            ClinicalParticipantId.New(),
            "Participant Allowlist Test");

        HttpResponseMessage response = await client.GetAsync(path, ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// Verifies the declarative <see cref="BeaconPublicEdgeAllowlist"/> fails closed with 405 Method Not Allowed
    /// and an explicit <c>Allow</c> header when an unsupported HTTP method targets a declared participant route.
    /// </summary>
    [Theory]
    [InlineData("DELETE", "/api/v1/participant/context", "GET")]
    [InlineData("POST", "/api/v1/participant/context", "GET")]
    [InlineData("GET", "/api/v1/participant/auth/signature-verification", "POST")]
    [InlineData("PUT", "/api/v1/participant/studies/00000000-0000-0000-0000-000000000001/eligibility", "GET")]
    [InlineData("DELETE", "/api/v1/participant/studies/00000000-0000-0000-0000-000000000001/epro/submissions", "GET, POST")]
    [InlineData("POST", "/healthz/live", "GET")]
    [KernelRule("K-SCOPE-1")]
    public async Task DeclarativeAllowlist_UnsupportedHttpMethods_Return405WithAllowHeader(
        string method,
        string path,
        string expectedAllow)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = BeaconIntegrationHostSupport.CreateParticipantClient(
            _factory,
            ClinicalTenantId.New(),
            new ClinicalStudyId(Guid.Parse("00000000-0000-0000-0000-000000000001")),
            ClinicalParticipantId.New(),
            "Participant Method Test");

        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        HttpResponseMessage response = await client.SendAsync(request, ct);

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        response.Content.Headers.Allow.Should().Contain(expectedAllow.Split(", ", StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Verifies that participant-facing responses across all declared Beacon public edge endpoints
    /// (context, eligibility, consent template, comprehension, liveness, consent submission/withdrawal,
    /// offline replay, and ePRO submissions) expose zero treatment-arm names, blinding-rule identifiers,
    /// or indirect randomization artifacts (<c>PLAT-NFR-701</c>, ASVS 5.0.0 V14.2.1).
    /// </summary>
    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantEdgeResponses_ExposeZeroDirectOrIndirectTreatmentDisclosures()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        Guid studyId = studyKey.Value;

        string[] forbiddenTreatmentMarkers =
        [
            "ARM-ACTIVE",
            "ARM-PLACEBO",
            "treatment_arm",
            "treatmentArm",
            "blinding_rule",
            "blindingRule",
            "randomization_scheme",
            "randomizationScheme",
            "kit_allocation",
            "kitAllocation",
            "EC-BLIND",
        ];

        using HttpClient client = BeaconIntegrationHostSupport.CreateParticipantClient(
            _factory,
            tenantKey,
            studyKey,
            participantKey,
            "Participant Blinding Test");

        (HttpMethod Method, string Path, string? JsonBody)[] participantEdgeRequests =
        [
            (HttpMethod.Get, "/api/v1/participant/context", null),
            (HttpMethod.Get, $"/api/v1/participant/studies/{studyId:D}/eligibility", null),
            (HttpMethod.Get, $"/api/v1/participant/studies/{studyId:D}/consent/template", null),
            (HttpMethod.Post, $"/api/v1/participant/studies/{studyId:D}/consent/comprehension-attempts", "{}"),
            (HttpMethod.Post, $"/api/v1/participant/studies/{studyId:D}/consent/comprehension", "{}"),
            (HttpMethod.Post, $"/api/v1/participant/studies/{studyId:D}/consent/liveness", "{}"),
            (HttpMethod.Post, $"/api/v1/participant/studies/{studyId:D}/consent", "{}"),
            (HttpMethod.Post, $"/api/v1/participant/studies/{studyId:D}/consent/withdraw", "{}"),
            (HttpMethod.Post, $"/api/v1/participant/studies/{studyId:D}/offline-submissions", "{}"),
            (HttpMethod.Get, $"/api/v1/participant/studies/{studyId:D}/offline-submissions", null),
            (HttpMethod.Post, $"/api/v1/participant/studies/{studyId:D}/epro/submissions", "{}"),
            (HttpMethod.Get, $"/api/v1/participant/studies/{studyId:D}/epro/submissions", null),
        ];

        foreach ((HttpMethod method, string path, string? jsonBody) in participantEdgeRequests)
        {
            using var request = new HttpRequestMessage(method, path);
            if (jsonBody is not null)
            {
                request.Content = new StringContent(jsonBody, System.Text.Encoding.UTF8, "application/json");
            }

            HttpResponseMessage response = await client.SendAsync(request, ct);
            string body = await response.Content.ReadAsStringAsync(ct);

            foreach (string marker in forbiddenTreatmentMarkers)
            {
                body.Should().NotContain(
                    marker,
                    "participant edge {0} {1} must never leak treatment-arm or blinding marker '{2}'",
                    method,
                    path,
                    marker);
            }
        }
    }
}
