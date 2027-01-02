using System;
using System.Collections.Generic;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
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
using Cadence.Database;
using Cadence.Products.Beacon;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

public sealed class HttpBeaconBiometricLivenessEvaluatorTests
{
    private const string SampleDigest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret
    private static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["q1"] = "voluntary",
    };

    private static readonly byte[] SamplePngBytes =
        Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2dIAAAAASUVORK5CYII=");

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return handler(request, cancellationToken);
        }
    }

    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class CapturingAuditService(IGxPMerkleAuditService<BeaconDbContext> inner)
        : IGxPMerkleAuditService<BeaconDbContext>
    {
        public List<GxPAuditEntryInput> Inputs { get; } = [];

        public Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default)
        {
            Inputs.Add(input);
            return inner.AppendAsync(input, cancellationToken);
        }

        public Task<GxPAuditChainEntry> StageAppendAsync(
            BeaconDbContext db,
            GxPAuditEntryInput input,
            CancellationToken cancellationToken = default)
        {
            Inputs.Add(input);
            return inner.StageAppendAsync(db, input, cancellationToken);
        }

        public Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(
            ClinicalTenantId tenantId,
            string? entityName = null,
            CancellationToken cancellationToken = default) =>
            inner.GetChainAsync(tenantId, entityName, cancellationToken);

        public Task<GxPAuditVerificationResult> VerifyChainAsync(
            ClinicalTenantId tenantId,
            string? entityName = null,
            CancellationToken cancellationToken = default) =>
            inner.VerifyChainAsync(tenantId, entityName, cancellationToken);
    }

    private static HttpBeaconBiometricLivenessEvaluator CreateEvaluator(
        HttpMessageHandler handler,
        BeaconBiometricLivenessOptions? options = null)
    {
        var opts = options ?? new BeaconBiometricLivenessOptions
        {
            Endpoint = new Uri("http://127.0.0.1:8000/api/v1/liveness/evaluate"),
            TimeoutSeconds = 5,
            MinimumAntiSpoofScore = 0.80m,
        };
        var client = new HttpClient(handler);
        return new HttpBeaconBiometricLivenessEvaluator(
            new SingleClientFactory(client),
            opts,
            NullLogger<HttpBeaconBiometricLivenessEvaluator>.Instance);
    }

    private static BeaconBiometricLivenessCheck CreateSampleCheck() =>
        new(
            ClinicalParticipantId.New(),
            ClinicalTenantId.New(),
            ClinicalStudyId.New(),
            ClinicalSiteId.New(),
            "blink-and-center",
            [new BeaconBiometricFrameInput("image/png", SamplePngBytes)]);

    [Fact]
    public async Task EvaluateAsync_ReturnsVerified_AndSendsBearerApiKey_WhenAboveThreshold()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"is_live":true,"anti_spoof_score":0.94,"status":"VERIFIED"}""", Encoding.UTF8, "application/json"),
            }));

        var evaluator = CreateEvaluator(handler, new BeaconBiometricLivenessOptions
        {
            Endpoint = new Uri("http://127.0.0.1:8000/api/v1/liveness/evaluate"),
            ApiKey = "unit-test-liveness-bearer-key", // pragma: allowlist secret
            MinimumAntiSpoofScore = 0.80m,
        });

        BeaconBiometricLivenessVerdict result = await evaluator.EvaluateAsync(CreateSampleCheck(), CancellationToken.None);

        result.Status.Should().Be(BeaconBiometricLivenessVerdictStatus.Verified);
        result.AntiSpoofScore.Should().Be(0.94m);
        handler.LastRequest.Should().NotBeNull();
        handler.LastRequest!.Headers.Authorization?.Scheme.Should().Be("Bearer");
        handler.LastRequest.Headers.Authorization?.Parameter.Should().Be("unit-test-liveness-bearer-key");
    }

    [Theory]
    [InlineData("""{"is_live":false,"anti_spoof_score":0.95,"status":"REJECTED"}""", "0.95")]
    [InlineData("""{"is_live":true,"anti_spoof_score":0.55,"status":"VERIFIED"}""", "0.55")]
    [InlineData("""{"is_live":true,"anti_spoof_score":0.79996,"status":"VERIFIED"}""", "0.8000")]
    public async Task EvaluateAsync_ReturnsRejected_WhenNotLiveOrBelowThreshold(string json, string expectedScore)
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            }));

        BeaconBiometricLivenessVerdict result = await CreateEvaluator(handler).EvaluateAsync(CreateSampleCheck(), CancellationToken.None);

        result.Status.Should().Be(BeaconBiometricLivenessVerdictStatus.Rejected);
        result.AntiSpoofScore.Should().Be(decimal.Parse(expectedScore, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, """{"error":"boom"}""")]
    [InlineData(HttpStatusCode.ServiceUnavailable, """{"status":"UNAVAILABLE"}""")]
    [InlineData(HttpStatusCode.OK, """{"is_live":true,"anti_spoof_score":0.95,"status":"UNAVAILABLE"}""")]
    [InlineData(HttpStatusCode.OK, """{"is_live":true,"anti_spoof_score":1.5}""")]
    [InlineData(HttpStatusCode.OK, "not-valid-json")]
    public async Task EvaluateAsync_ReturnsUnavailable_OnUpstreamFailureOrMalformedPayload(HttpStatusCode statusCode, string body)
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            }));

        BeaconBiometricLivenessVerdict result = await CreateEvaluator(handler).EvaluateAsync(CreateSampleCheck(), CancellationToken.None);

        result.Status.Should().Be(BeaconBiometricLivenessVerdictStatus.Unavailable);
    }

    [Fact]
    public async Task EvaluateAsync_ReturnsUnavailable_OnNetworkErrorOrTimeout()
    {
        var networkHandler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("Connection refused"));
        BeaconBiometricLivenessVerdict networkResult = await CreateEvaluator(networkHandler).EvaluateAsync(CreateSampleCheck(), CancellationToken.None);
        networkResult.Status.Should().Be(BeaconBiometricLivenessVerdictStatus.Unavailable);

        var timeoutHandler = new StubHttpMessageHandler((_, _) => throw new TaskCanceledException("Timed out"));
        BeaconBiometricLivenessVerdict timeoutResult = await CreateEvaluator(timeoutHandler).EvaluateAsync(CreateSampleCheck(), CancellationToken.None);
        timeoutResult.Status.Should().Be(BeaconBiometricLivenessVerdictStatus.Unavailable);
    }

    [Theory]
    [InlineData("http://127.0.0.1:8000/api/v1/liveness", true)]
    [InlineData("http://localhost:8080/liveness", true)]
    [InlineData("http://10.0.4.12:8080/liveness", true)]
    [InlineData("http://172.16.0.5:8080/liveness", true)]
    [InlineData("http://192.168.1.20:8080/liveness", true)]
    [InlineData("http://liveness-sidecar:8000/evaluate", true)]
    [InlineData("https://liveness.beacon.svc.cluster.local/evaluate", true)]
    [InlineData("https://liveness.cadence.internal/evaluate", true)]
    [InlineData("https://8.8.8.8/evaluate", false)]
    [InlineData("https://api.example.com/liveness", false)]
    [InlineData("ftp://127.0.0.1:8000/liveness", false)]
    [InlineData("http://user:pass@localhost:8000/liveness", false)] // pragma: allowlist secret
    public void BeaconInDeploymentEndpoint_EnforcesInDeploymentAllowlist(string endpoint, bool expectedValid)
    {
        string? problem = BeaconInDeploymentEndpoint.Problem(new Uri(endpoint));

        if (expectedValid)
        {
            problem.Should().BeNull();
        }
        else
        {
            problem.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void BindWithFallback_PrefersBeaconSection_AndFallsBackToIntelligenceSection()
    {
        IConfiguration primaryConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Beacon:BiometricLiveness:Endpoint"] = "http://beacon-liveness:8080/evaluate",
                ["Beacon:BiometricLiveness:MinimumAntiSpoofScore"] = "0.85",
                ["Intelligence:BiometricLiveness:Endpoint"] = "http://legacy-intel:8080/evaluate",
            })
            .Build();

        BeaconBiometricLivenessOptions primary = BeaconBiometricLivenessOptions.BindWithFallback(primaryConfig);
        primary.Endpoint.Should().Be(new Uri("http://beacon-liveness:8080/evaluate"));
        primary.MinimumAntiSpoofScore.Should().Be(0.85m);

        IConfiguration fallbackConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Intelligence:BiometricLiveness:Endpoint"] = "http://legacy-intel:8080/evaluate",
                ["Intelligence:BiometricLiveness:TimeoutSeconds"] = "9",
            })
            .Build();

        BeaconBiometricLivenessOptions fallback = BeaconBiometricLivenessOptions.BindWithFallback(fallbackConfig);
        fallback.Endpoint.Should().Be(new Uri("http://legacy-intel:8080/evaluate"));
        fallback.TimeoutSeconds.Should().Be(9);
    }

    [Fact]
    public void BeaconModule_WiresHttpEvaluator_WhenEndpointConfigured_AndUnavailableWithStartupWarning_WhenUnset()
    {
        var module = new BeaconModule();

        var configuredServices = new ServiceCollection();
        configuredServices.AddLogging();
        IConfiguration configured = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
                ["Beacon:BiometricLiveness:Endpoint"] = "http://127.0.0.1:8088/evaluate",
            })
            .Build();
        module.RegisterServices(configuredServices, configured);
        using ServiceProvider configuredSp = configuredServices.BuildServiceProvider();
        configuredSp.GetRequiredService<IBeaconBiometricLivenessEvaluator>()
            .Should().BeOfType<HttpBeaconBiometricLivenessEvaluator>();

        var unsetServices = new ServiceCollection();
        unsetServices.AddLogging();
        IConfiguration unset = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
            })
            .Build();
        module.RegisterServices(unsetServices, unset);
        using ServiceProvider unsetSp = unsetServices.BuildServiceProvider();
        unsetSp.GetRequiredService<IBeaconBiometricLivenessEvaluator>()
            .Should().BeSameAs(UnavailableBeaconBiometricLivenessEvaluator.Instance);
        unsetSp.GetServices<IHostedService>()
            .Should().Contain(s => s is BeaconBiometricLivenessStartupWarningService);
    }

    [Fact]
    public async Task IssueCoordinatorLivenessFallbackAsync_IssuesSingleUseTokenAcceptedByConsent_AndBlocksUnauthorizedOrIneligible()
    {
        var initial = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeGxPClock(initial);
        var kernelClock = new FakeClock(initial);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        using ServiceProvider sp = services.BuildServiceProvider();

        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync(CancellationToken.None);
        DbContextOptions<BeaconDbContext> dbOptions = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseSqlite(sqlite)
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.Sqlite)
            .AddInterceptors(new GxPAuditInterceptor(() => "crc-coordinator-1", kernelClock))
            .Options;
        await using var db = new BeaconDbContext(dbOptions);
        await db.Database.EnsureCreatedAsync(CancellationToken.None);
        var audit = new CapturingAuditService(sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>());
        IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();
        var sigTokenUseStore = new ReplayCache(kernelClock);
        var verifier = new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions);
        var issuer = new BiometricLivenessGxPIssuer(TestSecurityContext.BiometricLivenessOptions);
        var comprehensionOptions = Options.Create(new BeaconComprehensionOptions
        {
            KeyBase64 = TestSecurityContext.BeaconComprehensionKeyBase64,
        });

        var consent = new BeaconConsentService(
            db,
            clock,
            audit,
            signatures,
            new SigTokenUseStoreGxPAdapter(sigTokenUseStore),
            verifier,
            comprehensionOptions,
            issuer,
            UnavailableBeaconBiometricLivenessEvaluator.Instance);

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalSiteId otherSiteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        ClinicalParticipantId otherSiteParticipantKey = ClinicalParticipantId.New();
        ClinicalParticipantId unknownParticipantKey = ClinicalParticipantId.New();

        db.ClinicalSubjects.AddRange(
            ClinicalSubject.Create(
                tenant,
                new BeaconSubjectCode("SUBJ-001"),
                new BeaconStudyCode(studyKey.ToString()),
                new BeaconSiteCode(siteKey.ToString()),
                1,
                null,
                null,
                id: new BeaconSubjectId(participantKey.Value)),
            ClinicalSubject.Create(
                tenant,
                new BeaconSubjectCode("SUBJ-002"),
                new BeaconStudyCode(studyKey.ToString()),
                new BeaconSiteCode(otherSiteKey.ToString()),
                2,
                null,
                null,
                id: new BeaconSubjectId(otherSiteParticipantKey.Value)));
        await db.SaveChangesAsync(CancellationToken.None);

        var staffCaller = new GxPCallerContext(
            "crc-coordinator-1",
            tenant,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteKey.ToString()], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyKey.ToString()], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null,
            DisplayName: "Study Coordinator");

        var participantCaller = new GxPCallerContext(
            participantKey.ToString(),
            tenant,
            new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyKey.ToString()], StringComparer.OrdinalIgnoreCase),
            IsParticipant: true,
            ParticipantSubject: participantKey.ToString(),
            DisplayName: "Participant");

        await consent.PinTemplateAsync(
            staffCaller,
            tenant,
            studyKey,
            new ConsentTemplateSummary("ICF-MAIN", "v1.0", "en", "P-1.0", SampleDigest, 80, false, clock.UtcNow, DefaultAnswerKey),
            CancellationToken.None);

        // 1. Participant cannot call coordinator fallback
        CoordinatorLivenessFallbackIssueOutcome participantAttempt = await consent.IssueCoordinatorLivenessFallbackAsync(
            participantCaller,
            new CoordinatorLivenessFallbackRequest(tenant, studyKey, siteKey, participantKey, "Participant has no camera on clinic tablet"),
            CancellationToken.None);
        participantAttempt.Issued.Should().BeFalse();
        participantAttempt.FailureCode.Should().Be("BEACON.SCOPE_DENIED");
        participantAttempt.FallbackId.Should().BeNull();
        participantAttempt.LivenessJti.Should().BeNull();

        // 1b. Unknown participant is refused
        CoordinatorLivenessFallbackIssueOutcome unknownAttempt = await consent.IssueCoordinatorLivenessFallbackAsync(
            staffCaller,
            new CoordinatorLivenessFallbackRequest(tenant, studyKey, siteKey, unknownParticipantKey, "Unknown participant attempt"),
            CancellationToken.None);
        unknownAttempt.Issued.Should().BeFalse();
        unknownAttempt.FailureCode.Should().Be("BEACON.PARTICIPANT_NOT_ENROLLED");
        unknownAttempt.FallbackId.Should().BeNull();
        unknownAttempt.LivenessJti.Should().BeNull();

        // 1c. Site-A coordinator cannot issue fallback for a participant enrolled at Site B
        CoordinatorLivenessFallbackIssueOutcome crossSiteAttempt = await consent.IssueCoordinatorLivenessFallbackAsync(
            staffCaller,
            new CoordinatorLivenessFallbackRequest(tenant, studyKey, siteKey, otherSiteParticipantKey, "Cross-site attempt"),
            CancellationToken.None);
        crossSiteAttempt.Issued.Should().BeFalse();
        crossSiteAttempt.FailureCode.Should().Be("BEACON.SCOPE_DENIED");
        crossSiteAttempt.FallbackId.Should().BeNull();
        crossSiteAttempt.LivenessJti.Should().BeNull();

        // 1d. Study-wide staff with empty AssignedSites cannot issue fallback without explicit site assignment
        var studyWideNoSitesCaller = new GxPCallerContext(
            "study-manager-1",
            tenant,
            new HashSet<string>(["study_manager"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null,
            DisplayName: "Study Manager");
        CoordinatorLivenessFallbackIssueOutcome studyWideAttempt = await consent.IssueCoordinatorLivenessFallbackAsync(
            studyWideNoSitesCaller,
            new CoordinatorLivenessFallbackRequest(tenant, studyKey, siteKey, participantKey, "Study-wide caller without explicit site assignment"),
            CancellationToken.None);
        studyWideAttempt.Issued.Should().BeFalse();
        studyWideAttempt.FailureCode.Should().Be("BEACON.SCOPE_DENIED");
        studyWideAttempt.FallbackId.Should().BeNull();
        studyWideAttempt.LivenessJti.Should().BeNull();

        // 2. Authorized staff stages coordinator fallback receipt (raw token remains server-side)
        CoordinatorLivenessFallbackIssueOutcome fallbackResult = await consent.IssueCoordinatorLivenessFallbackAsync(
            staffCaller,
            new CoordinatorLivenessFallbackRequest(tenant, studyKey, siteKey, participantKey, "Verified government ID in person at clinic"),
            CancellationToken.None);

        fallbackResult.Status.Should().Be("STAGED");
        fallbackResult.Issued.Should().BeTrue();
        fallbackResult.FallbackId.Should().NotBeNull();
        fallbackResult.FallbackId!.Value.Should().NotBeEmpty();
        fallbackResult.LivenessJti.Should().NotBeNullOrWhiteSpace();
        fallbackResult.ExpiresAtUtc.Should().Be(initial.AddMinutes(15));

        IReadOnlyList<GxPAuditChainEntry> auditEntries = await audit.GetChainAsync(tenant, cancellationToken: CancellationToken.None);
        auditEntries.Should().Contain(e => e.Action == "LIVENESS_COORDINATOR_FALLBACK_ISSUED");

        // 2b. Participant claims the staged fallback token once; replay is rejected
        ParticipantLivenessVerificationOutcome claimedFallback = await consent.ClaimCoordinatorLivenessFallbackAsync(
            participantCaller,
            tenant,
            studyKey,
            participantKey,
            CancellationToken.None);
        claimedFallback.IsLive.Should().BeTrue();
        claimedFallback.Status.Should().Be("VERIFIED");
        claimedFallback.AntiSpoofScore.Should().Be(0m);
        claimedFallback.LivenessToken.Should().NotBeNullOrWhiteSpace();
        claimedFallback.ExpiresAtUtc.Should().Be(initial.AddMinutes(15));

        ParticipantLivenessVerificationOutcome replayClaim = await consent.ClaimCoordinatorLivenessFallbackAsync(
            participantCaller,
            tenant,
            studyKey,
            participantKey,
            CancellationToken.None);
        replayClaim.IsLive.Should().BeFalse();
        replayClaim.FailureCode.Should().Be("BEACON.LIVENESS_FALLBACK_ALREADY_CONSUMED");
        replayClaim.LivenessToken.Should().BeNull();

        // 3. Token is accepted by SubmitConsentAsync and records fallback mode + coordinator actor (not score 1.0)
        ParticipantComprehensionAttemptOutcome comp = await consent.SubmitComprehensionAttemptAsync(
            participantCaller,
            new ParticipantComprehensionAttemptRequest(
                tenant,
                studyKey,
                participantKey,
                "ICF-MAIN",
                "v1.0",
                "en",
                SampleDigest,
                DefaultAnswerKey),
            CancellationToken.None);
        comp.Passed.Should().BeTrue();

        ParticipantConsentCaptureOutcome capture = await consent.SubmitConsentAsync(
            participantCaller,
            new ParticipantConsentSubmissionRequest(
                tenant,
                studyKey,
                siteKey,
                participantKey,
                "ICF-MAIN",
                "v1.0",
                "en",
                ComprehensionAttestationToken: comp.AttestationToken!,
                LivenessAttestationToken: claimedFallback.LivenessToken!,
                SigningIntent: "I voluntarily consent",
                DocumentDigestSha256: SampleDigest),
            CancellationToken.None);

        capture.Succeeded.Should().BeTrue();

        List<BeaconConsentRecord> storedRecords = await db.ConsentRecords
            .AsNoTracking()
            .Where(r => r.TenantId == tenant && r.StudyKey == studyKey && r.ParticipantKey == participantKey)
            .ToListAsync(CancellationToken.None);
        storedRecords.Should().ContainSingle();
        storedRecords[0].LivenessScore.Should().BeNull();
        storedRecords[0].LivenessMode.Should().Be(GxPAttestationConstants.CoordinatorFallbackLivenessMode);
        storedRecords[0].LivenessAttestedBy.Should().Be("crc-coordinator-1");

        GxPAuditEntryInput captureAudit = audit.Inputs.Should().ContainSingle(e => e.Action == "CAPTURE_CONSENT").Subject;
        using (var doc = System.Text.Json.JsonDocument.Parse(captureAudit.PayloadJson))
        {
            doc.RootElement.GetProperty("liveness_score").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
            doc.RootElement.GetProperty("liveness_mode").GetString().Should().Be(GxPAttestationConstants.CoordinatorFallbackLivenessMode);
            doc.RootElement.GetProperty("liveness_attested_by").GetString().Should().Be("crc-coordinator-1");
        }

        // 4. Withdrawn participant cannot receive fallback token
        await consent.WithdrawConsentAsync(participantCaller, tenant, studyKey, participantKey, "Withdrawing", CancellationToken.None);
        CoordinatorLivenessFallbackIssueOutcome withdrawnAttempt = await consent.IssueCoordinatorLivenessFallbackAsync(
            staffCaller,
            new CoordinatorLivenessFallbackRequest(tenant, studyKey, siteKey, participantKey, "Retry after withdrawal"),
            CancellationToken.None);
        withdrawnAttempt.Issued.Should().BeFalse();
        withdrawnAttempt.FailureCode.Should().Be("BEACON.CONSENT_WITHDRAWN");
    }

    [Fact]
    public async Task ParticipantPortalAuth_ExtractsAssignedSites_FromOidcAndHmacTokens()
    {
        var now = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(now);
        Guid tenantId = Guid.NewGuid();
        Guid studyId = Guid.NewGuid();
        Guid siteId = Guid.NewGuid();
        Guid participantId = Guid.NewGuid();

        const string signingSecret = "cadence-unit-test-portal-oidc-signing-secret-0123456789"; // pragma: allowlist secret
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingSecret));
        var oidcOptions = Options.Create(new BeaconPortalAuthOptions
        {
            OidcValidIssuer = "https://auth.cadence.test/realms/cadence",
            OidcAudience = BeaconPortalAuthOptions.DefaultOidcAudience,
            OidcSigningKey = signingKey,
        });

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Issuer = "https://auth.cadence.test/realms/cadence",
            Audience = BeaconPortalAuthOptions.DefaultOidcAudience,
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", participantId.ToString("D")),
                new Claim("tenant_id", tenantId.ToString("D")),
                new Claim("study_ids", studyId.ToString("D")),
                new Claim("site_ids", siteId.ToString("D")),
                new Claim("roles", "participant"),
            ]),
            NotBefore = now.AddMinutes(-1).UtcDateTime,
            Expires = now.AddMinutes(10).UtcDateTime,
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256),
        };
        string jwt = new JwtSecurityTokenHandler().CreateEncodedJwt(tokenDescriptor);

        var oidcValidator = new OidcParticipantTokenValidator(oidcOptions, clock);
        ParticipantCallerIdentity? oidcCaller = await oidcValidator.ValidateAsync(jwt, CancellationToken.None);
        oidcCaller.Should().NotBeNull();
        oidcCaller!.TenantId.Value.Should().Be(tenantId);
        oidcCaller.AssignedStudies.Should().Contain(studyId.ToString("D"));
        oidcCaller.AssignedSites.Should().Contain(siteId.ToString("D"));

        // HMAC participant token validator
        const string hmacSecret = "cadence-unit-test-hmac-secret-0123456789abcdef"; // pragma: allowlist secret
        var hmacValidator = new HmacParticipantTokenValidator(hmacSecret, clock);
        string hmacToken = hmacValidator.IssueParticipantToken(
            new EdgeTenantId(tenantId),
            new EdgeParticipantId(participantId),
            displayName: "Test Participant",
            expiresAtUtc: now.AddMinutes(10),
            assignedSites: [siteId.ToString("D")],
            studyId.ToString("D"));

        ParticipantCallerIdentity? hmacCaller = await hmacValidator.ValidateAsync(hmacToken, CancellationToken.None);
        hmacCaller.Should().NotBeNull();
        hmacCaller!.AssignedSites.Should().Contain(siteId.ToString("D"));
    }
}
