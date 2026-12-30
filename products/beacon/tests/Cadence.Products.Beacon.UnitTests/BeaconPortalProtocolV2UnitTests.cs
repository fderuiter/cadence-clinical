using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon;
using Cadence.Products.Beacon.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

public sealed class BeaconPortalProtocolV2UnitTests
{
    private const string ValidEdgeKey = "beacon-edge-unit-test-key-0123456789abcdef"; // pragma: allowlist secret
    private const string ValidSigSecret = "beacon-portal-sig-unit-secret-0123456789abcdef"; // pragma: allowlist secret

    [Fact]
    public async Task ParticipantSigTokenVerifier_RejectsCrossTenantToken_AndAcceptsSameTenant()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        EdgeTenantId tenantA = EdgeTenantId.New();
        EdgeTenantId tenantB = EdgeTenantId.New();
        string subject = EdgeParticipantId.New().ToString();
        byte[] secret = Encoding.UTF8.GetBytes(ValidSigSecret);
        string action = "/api/v1/participant/studies/00000000-0000-0000-0000-000000000001/consent";

        string token = ParticipantSigTokenVerifier.IssueToken(
            tenantA,
            subject,
            "Participant A",
            ["participant"],
            action,
            "beacon.consent.capture",
            batchId: null,
            SystemClock.Instance.UtcNow,
            secret);

        var verifier = new ParticipantSigTokenVerifier(
            new InMemoryParticipantSigTokenReplayCache(SystemClock.Instance),
            Options.Create(new ParticipantSignatureSigningOptions { SigningSecret = ValidSigSecret }),
            SystemClock.Instance);

        VerifiedParticipantSigToken? crossTenant = await verifier.VerifyAndConsumeAsync(
            token, tenantB, subject, action, "beacon.consent.capture", ct);
        crossTenant.Should().BeNull("tokens issued for Tenant A must never validate under Tenant B");

        VerifiedParticipantSigToken? sameTenant = await verifier.VerifyAndConsumeAsync(
            token, tenantA, subject, action, "beacon.consent.capture", ct);
        sameTenant.Should().NotBeNull("failed cross-tenant attempt must not consume the token for Tenant A");
    }

    [Fact]
    public async Task BeaconInternalParticipantClient_SanitizesUpstream500WithSqlAndStackTrace()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string rawUpstreamLeak = """
            {
              "title": "Internal Server Error",
              "detail": "Npgsql.PostgresException (0x80004005): 42P01: relation \"beacon_consents\" does not exist\n   at Cadence.Products.Beacon.Consent.BeaconConsentService.SubmitConsentAsync()",
              "stackTrace": "   at Npgsql.Internal.NpgsqlConnector.ReadMessage()",
              "sql": "SELECT * FROM beacon_consents WHERE tenant_id = 'secret'"
            }
            """;

        using var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent(rawUpstreamLeak, Encoding.UTF8, "application/problem+json"),
        }));

        (int statusCode, string contentType, string body) = await ExecuteForwardGetAsync(handler, ct);

        statusCode.Should().Be(StatusCodes.Status502BadGateway);
        contentType.Should().StartWith("application/problem+json");
        body.Should().Contain(BeaconInternalErrorSanitizer.UpstreamUnavailableCode);
        body.Should().NotContain("Npgsql");
        body.Should().NotContain("PostgresException");
        body.Should().NotContain("beacon_consents");
        body.Should().NotContain("SELECT ");
        body.Should().NotContain("stackTrace");
    }

    [Fact]
    public async Task BeaconInternalParticipantClient_Sanitizes4xx_AllowlistingSafeFields_AndStrippingInternalFields()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string raw400 = """
            {
              "title": "BEACON.CONSENT_REQUIRED",
              "status": 400,
              "detail": "Active consent is required before submitting.",
              "error": "BEACON.CONSENT_REQUIRED",
              "stackTrace": "   at Internal.Secret.Method()",
              "internalSql": "SELECT 1"
            }
            """;

        using var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(raw400, Encoding.UTF8, "application/problem+json"),
        }));

        (int statusCode, string contentType, string body) = await ExecuteForwardGetAsync(handler, ct);

        statusCode.Should().Be(StatusCodes.Status400BadRequest);
        contentType.Should().StartWith("application/problem+json");
        body.Should().Contain("BEACON.CONSENT_REQUIRED");
        body.Should().Contain("Active consent is required before submitting.");
        body.Should().NotContain("stackTrace");
        body.Should().NotContain("internalSql");
        body.Should().NotContain("SELECT 1");
    }

    [Fact]
    public async Task BeaconInternalParticipantClient_Sanitizes409ComprehensionFailure_PreservingScoreExtensions_AndStrippingInternalFields()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string raw409 = """
            {
              "title": "BEACON.COMPREHENSION_FAILED",
              "status": 409,
              "detail": "Comprehension score did not meet the study minimum threshold.",
              "score": 0.5,
              "minimum_required_score": 0.8,
              "remediation_required": true,
              "stackTrace": "   at Cadence.Products.Beacon.Consent.BeaconConsentService.SubmitComprehensionAttemptAsync()",
              "internalSql": "SELECT * FROM beacon_comprehension_attempts",
              "unknownInternalField": "should-be-stripped"
            }
            """;

        using var handler = new StubHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent(raw409, Encoding.UTF8, "application/problem+json"),
        }));

        (int statusCode, string contentType, string body) = await ExecuteForwardGetAsync(handler, ct);

        statusCode.Should().Be(StatusCodes.Status409Conflict);
        contentType.Should().StartWith("application/problem+json");

        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;
        root.GetProperty("title").GetString().Should().Be("BEACON.COMPREHENSION_FAILED");
        root.GetProperty("status").GetInt32().Should().Be(StatusCodes.Status409Conflict);
        root.GetProperty("detail").GetString().Should().Be("Comprehension score did not meet the study minimum threshold.");
        root.GetProperty("score").GetDouble().Should().Be(0.5);
        root.GetProperty("minimum_required_score").GetDouble().Should().Be(0.8);
        root.GetProperty("remediation_required").GetBoolean().Should().BeTrue();
        root.TryGetProperty("stackTrace", out _).Should().BeFalse();
        root.TryGetProperty("internalSql", out _).Should().BeFalse();
        root.TryGetProperty("unknownInternalField", out _).Should().BeFalse();
    }

    [Fact]
    public void AddParticipantCredentialVerification_SharesSingletonBackChannelTokenValidatorAcrossTransientVerifiers()
    {
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ParticipantSignatureCredentialOptions.AuthorityEnvironmentVariable] = "https://idp.cadence.test/realms/cadence",
                [ParticipantSignatureCredentialOptions.ClientIdEnvironmentVariable] = "cadence-participant-esignature",
                [ParticipantSignatureCredentialOptions.ClientSecretEnvironmentVariable] = "test-client-secret", // pragma: allowlist secret
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IClock>(SystemClock.Instance);
        services.AddOptions<BeaconPortalAuthOptions>().Configure(static opts =>
        {
            opts.OidcAuthority = "https://idp.cadence.test/realms/cadence";
        });
        services.AddParticipantCredentialVerification(config, new StubHostEnvironment("Production"));

        using ServiceProvider provider = services.BuildServiceProvider();
        KeycloakBackChannelTokenValidator singletonValidator = provider.GetRequiredService<KeycloakBackChannelTokenValidator>();
        KeycloakParticipantCredentialVerifier first = provider.GetRequiredService<KeycloakParticipantCredentialVerifier>();
        KeycloakParticipantCredentialVerifier second = provider.GetRequiredService<KeycloakParticipantCredentialVerifier>();

        first.Should().NotBeSameAs(second, "typed HttpClient verifiers are transient");
        first.TokenValidator.Should().BeSameAs(singletonValidator);
        second.TokenValidator.Should().BeSameAs(singletonValidator);
    }

    [Fact]
    public async Task BeaconInternalParticipantClient_MapsRedirectAndTransportFailuresToSanitizedProblemDetails()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        using var redirectHandler = new StubHttpHandler((_, _) =>
        {
            var res = new HttpResponseMessage(HttpStatusCode.Found);
            res.Headers.Location = new Uri("https://evil.example/redirect");
            return Task.FromResult(res);
        });
        (int redirectStatus, _, string redirectBody) = await ExecuteForwardGetAsync(redirectHandler, ct);
        redirectStatus.Should().Be(StatusCodes.Status502BadGateway);
        redirectBody.Should().Contain(BeaconInternalErrorSanitizer.UpstreamUnavailableCode);
        redirectBody.Should().NotContain("evil.example");

        using var transportHandler = new StubHttpHandler((_, _) => throw new HttpRequestException("Connection refused to 10.0.0.42:5432"));
        (int transportStatus, _, string transportBody) = await ExecuteForwardGetAsync(transportHandler, ct);
        transportStatus.Should().Be(StatusCodes.Status503ServiceUnavailable);
        transportBody.Should().Contain(BeaconInternalErrorSanitizer.UpstreamUnavailableCode);
        transportBody.Should().NotContain("10.0.0.42");
    }

    [Theory]
    [InlineData("network_error")]
    [InlineData("timeout")]
    [InlineData("bad_gateway")]
    public async Task MediatedSigTokenUseStore_TransientFailure_ThrowsSigTokenStoreUnavailableException(string mode)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var handler = new StubHttpHandler((_, _) => mode switch
        {
            "network_error" => throw new HttpRequestException("Upstream unreachable"),
            "timeout" => throw new TaskCanceledException("Simulated client timeout"),
            "bad_gateway" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)),
            _ => throw new InvalidOperationException($"Unknown mode: {mode}"),
        });

        using HttpClient httpClient = new(handler);
        var caller = new ParticipantCallerIdentity(
            ActorId: EdgeParticipantId.New().ToString(),
            TenantId: EdgeTenantId.New(),
            Roles: new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            AssignedStudies: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            ParticipantSubject: EdgeParticipantId.New().ToString(),
            DisplayName: "Test Participant");
        var httpContext = new DefaultHttpContext();
        httpContext.Items[ParticipantPortalHttpContextKeys.CallerItemKey] = caller;

        var store = new MediatedSigTokenUseStore(
            new SingleHttpClientFactory(httpClient),
            Options.Create(new MediatedSigTokenUseStoreOptions { SigTokenStoreEndpoint = "https://internal.cadence.test/internal/v1/beacon/participant/sig-tokens/consume" }),
            Options.Create(new BeaconInternalClientOptions { InternalEdgeKey = ValidEdgeKey }),
            new HttpContextAccessor { HttpContext = httpContext },
            new StubHostEnvironment("Production"),
            SystemClock.Instance);

        Func<Task> act = () => store.TryRecordFirstUseAsync("jti-123", SystemClock.Instance.UtcNow.AddSeconds(60), ct);
        await act.Should().ThrowAsync<SigTokenStoreUnavailableException>();
    }

    [Theory]
    [InlineData(null, "Production")]
    [InlineData("short-key", "Production")]
    [InlineData("short-key", "Development")]
    [InlineData("shared-gateway-secret-0123456789abcdef", "Production")]
    [InlineData("shared-portal-sig-secret-0123456789abc", "Production")]
    public void BeaconModule_StartupValidation_RejectsInvalidOrCollidingInternalEdgeKey(string? edgeKey, string environmentName)
    {
        var configValues = new Dictionary<string, string?>
        {
            ["ConnectionStrings:cadence"] = "Host=localhost;Database=cadence_test;Username=test;Password=test",
            ["GATEWAY_SECRET"] = "shared-gateway-secret-0123456789abcdef",
            ["BEACON_PORTAL_SIGNATURE_SECRET"] = "shared-portal-sig-secret-0123456789abc",
            ["DemographicsEncryption:KeyBase64"] = Convert.ToBase64String(new byte[32]),
            ["BEACON_COMPREHENSION_TOKEN_KEY"] = Convert.ToBase64String(new byte[32]),
        };
        if (edgeKey is not null)
        {
            configValues["BEACON_EDGE_INTERNAL_KEY"] = edgeKey;
        }

        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(configValues).Build();
        var services = new ServiceCollection();
        services.AddSingleton(config);
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(environmentName));
        services.AddLogging();

        new BeaconModule().RegisterServices(services, config);

        using ServiceProvider provider = services.BuildServiceProvider();
        IOptionsMonitor<BeaconInternalEdgeOptions> monitor = provider.GetRequiredService<IOptionsMonitor<BeaconInternalEdgeOptions>>();

        Action resolve = () => _ = monitor.Get(BeaconInternalEdgeDefaults.Scheme);
        resolve.Should().Throw<OptionsValidationException>();
    }

    private static async Task<(int StatusCode, string ContentType, string Body)> ExecuteForwardGetAsync(
        HttpMessageHandler handler,
        CancellationToken ct)
    {
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://internal.cadence.test/") };
        var client = new BeaconInternalParticipantClient(
            httpClient,
            Options.Create(new BeaconInternalClientOptions
            {
                InternalBackendUrl = "https://internal.cadence.test",
                InternalEdgeKey = ValidEdgeKey,
            }),
            SystemClock.Instance,
            NullLogger<BeaconInternalParticipantClient>.Instance);

        var caller = new ParticipantCallerIdentity(
            ActorId: EdgeParticipantId.New().ToString(),
            TenantId: EdgeTenantId.New(),
            Roles: new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            AssignedStudies: new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            ParticipantSubject: EdgeParticipantId.New().ToString(),
            DisplayName: "Participant");

        IResult result = await client.ForwardGetAsync<object>(caller, "studies/00000000-0000-0000-0000-000000000001/eligibility", ct);
        var httpContext = new DefaultHttpContext();
        httpContext.RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider();
        using var bodyStream = new MemoryStream();
        httpContext.Response.Body = bodyStream;
        await result.ExecuteAsync(httpContext);

        bodyStream.Position = 0;
        string body = await new StreamReader(bodyStream, Encoding.UTF8).ReadToEndAsync(ct);
        return (httpContext.Response.StatusCode, httpContext.Response.ContentType ?? string.Empty, body);
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class SingleHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "TestHost";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
