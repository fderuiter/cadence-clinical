using System;
using System.Collections.Generic;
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
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Kernel.Time;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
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

using Xunit;

namespace Cadence.IntegrationTests.Beacon;

/// <summary>
/// End-to-end integration tests for participant-edge direct online ePRO signing (<c>X-Sig-Token</c>
/// enforcement, replay prevention, internal fail-closed check, Merkle audit linkage, and offline
/// PIN-signed batch replay preservation).
/// </summary>
public sealed class BeaconEproParticipantSigningTests : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IDisposable
{
    private const string SampleDigest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret

    private static readonly IReadOnlyDictionary<string, string> DefaultAnswerKey = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["q1"] = "voluntary",
        ["q2"] = "withdraw-anytime",
    };

    private readonly List<GxPAuditEntryInput> _capturedAuditInputs = [];
    private readonly WebApplicationFactory<Cadence.Platform.Host.Program> _platformFactory;
    private readonly WebApplicationFactory<BeaconPortalEntryPoint> _factory;

    public BeaconEproParticipantSigningTests(WebApplicationFactory<BeaconPortalEntryPoint> factory)
    {
        _platformFactory = CreatePlatformHostFactory(_capturedAuditInputs);
        _factory = factory.WithWebHostBuilder(builder => builder
            .UseTestBeaconPortalKeys()
            .ConfigureTestServices(services =>
            {
                services.AddHttpClient<BeaconInternalParticipantClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => _platformFactory.Server.CreateHandler());
            }));
    }

    public void Dispose()
    {
        _factory.Dispose();
        _platformFactory.Dispose();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task DirectOnlineEproSubmission_EnforcesSingleUseSigToken_LinksMerkleAudit_AndPreservesOfflineBatchReplay()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();
        const string password = "EproStepUp!Password99"; // pragma: allowlist secret
        const string displayName = "Maya Participant";

        await SeedActiveParticipantConsentAsync(tenantKey, studyKey, siteKey, participantKey, displayName, ct);

        var verifier = (InMemoryParticipantCredentialVerifier)_factory.Services.GetRequiredService<IParticipantCredentialVerifier>();
        verifier.RegisterCredential(new EdgeTenantId(tenantKey.Value), new EdgeParticipantId(participantKey.Value), password, displayName);

        HmacParticipantTokenValidator validator =
            ((CompositeParticipantTokenValidator)_factory.Services.GetRequiredService<IParticipantTokenValidator>())
            .HmacValidator!;
        string bearerToken = validator.IssueParticipantToken(
            new EdgeTenantId(tenantKey.Value),
            new EdgeParticipantId(participantKey.Value),
            displayName,
            studyKey.ToString());
        using HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        string eproPath = $"/api/v1/participant/studies/{studyKey}/epro/submissions";
        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";

        EdgeEproSubmissionRequest BuildEproBody(string idempotencyKey) => new(
            new EdgeParticipantId(participantKey.Value),
            "DIARY-PAIN-01",
            idempotencyKey,
            "v1.0",
            SystemClock.Instance.UtcNow.AddMinutes(-1),
            "{\"pain_score\":4}");

        // 1. Missing X-Sig-Token -> 401 REAUTHENTICATION_REQUIRED.
        HttpResponseMessage missingToken = await client.PostAsJsonAsync(eproPath, BuildEproBody("idem-missing"), ct);
        missingToken.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await missingToken.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");

        // 2. X-Sig-Token bound to a different path / semantic action -> 401 REAUTHENTICATION_REQUIRED.
        string wrongScopeToken = await ObtainStepUpTokenAsync(client, password, consentPath, "beacon.consent.capture", ct);
        using (var wrongScopeReq = new HttpRequestMessage(HttpMethod.Post, eproPath) { Content = JsonContent.Create(BuildEproBody("idem-wrong-scope")) })
        {
            wrongScopeReq.Headers.Add(GatewayHeaders.SigToken, wrongScopeToken);
            HttpResponseMessage wrongScopeResp = await client.SendAsync(wrongScopeReq, ct);
            wrongScopeResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await wrongScopeResp.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");
        }

        // 3. Valid X-Sig-Token bound to exact eproPath + "beacon.epro.submit" -> 201 Created + Merkle audit linkage.
        string validToken = await ObtainStepUpTokenAsync(client, password, eproPath, "beacon.epro.submit", ct);
        using (var validReq = new HttpRequestMessage(HttpMethod.Post, eproPath) { Content = JsonContent.Create(BuildEproBody("idem-valid-01")) })
        {
            validReq.Headers.Add(GatewayHeaders.SigToken, validToken);
            HttpResponseMessage validResp = await client.SendAsync(validReq, ct);
            validResp.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        GxPAuditEntryInput acceptedAudit = _capturedAuditInputs.Should()
            .ContainSingle(e => e.Action == "EPRO_SUBMISSION_ACCEPTED" && e.TenantId == tenantKey)
            .Subject;
        acceptedAudit.PayloadJson.Should().Contain("\"verified_sig_token_id\":");
        acceptedAudit.PayloadJson.Should().NotContain("\"verified_sig_token_id\":null");
        acceptedAudit.PayloadJson.Should().Contain(displayName);

        // 4. Replaying the consumed X-Sig-Token -> 401 REAUTHENTICATION_REQUIRED.
        using (var replayReq = new HttpRequestMessage(HttpMethod.Post, eproPath) { Content = JsonContent.Create(BuildEproBody("idem-replay-02")) })
        {
            replayReq.Headers.Add(GatewayHeaders.SigToken, validToken);
            HttpResponseMessage replayResp = await client.SendAsync(replayReq, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await replayResp.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");
        }

        // 5. Direct internal backend call signed with HMAC edge key but missing X-Verified-Sig-Token-Id -> 401 REAUTHENTICATION_REQUIRED.
        string internalPath = $"/internal/v1/beacon/participant/studies/{studyKey}/epro/submissions";
        string rawBody = JsonSerializer.Serialize(BuildEproBody("idem-internal-no-sig"));
        byte[] bodyBytes = Encoding.UTF8.GetBytes(rawBody);
        long nowUnix = SystemClock.Instance.UtcNow.ToUnixTimeSeconds();
        string encodedDisplayName = BeaconInternalEdgeProtocol.EncodeDisplayName(displayName);
        string studiesHeader = studyKey.ToString();
        string edgeSig = BeaconInternalEdgeProtocol.ComputeSignature(
            Encoding.UTF8.GetBytes(TestSecurityContext.BeaconEdgeInternalKey),
            "POST",
            internalPath,
            nowUnix,
            tenantKey.ToString(),
            participantKey.ToString(),
            studiesHeader,
            encodedDisplayName,
            verifiedSigTokenId: null,
            bodySha256Hex: BeaconInternalEdgeProtocol.ComputeBodySha256Hex(bodyBytes));

        using HttpClient internalClient = _platformFactory.CreateClient();
        using (var internalReq = new HttpRequestMessage(HttpMethod.Post, internalPath)
        {
            Content = new StringContent(rawBody, Encoding.UTF8, "application/json"),
        })
        {
            internalReq.Headers.Add(BeaconInternalEdgeProtocol.TenantIdHeader, tenantKey.ToString());
            internalReq.Headers.Add(BeaconInternalEdgeProtocol.SubjectHeader, participantKey.ToString());
            internalReq.Headers.Add(BeaconInternalEdgeProtocol.StudiesHeader, studiesHeader);
            internalReq.Headers.Add(BeaconInternalEdgeProtocol.DisplayNameHeader, encodedDisplayName);
            internalReq.Headers.Add(BeaconInternalEdgeProtocol.TimestampHeader, nowUnix.ToString(System.Globalization.CultureInfo.InvariantCulture));
            internalReq.Headers.Add(BeaconInternalEdgeProtocol.SignatureHeader, edgeSig);
            HttpResponseMessage internalResp = await internalClient.SendAsync(internalReq, ct);
            internalResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await internalResp.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");
        }

        // 6. Offline PIN-signed batch replay remains accepted on /offline-submissions without X-Sig-Token.
        var offlineEnvelope = new EdgeOfflineSubmissionEnvelope(
            "idem-offline-batch-01",
            "v1.0",
            new EdgeParticipantId(participantKey.Value),
            SystemClock.Instance.UtcNow.AddMinutes(-10),
            "sha256:offline-ecoa-1",
            "en-US");
        HttpResponseMessage offlineResp = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/offline-submissions", offlineEnvelope, ct);
        offlineResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // 7. Raw JSON payload with plain string participantKey (Subject Portal wire format) succeeds end-to-end.
        string rawStringToken = await ObtainStepUpTokenAsync(client, password, eproPath, "beacon.epro.submit", ct);
        string rawStringPayload = JsonSerializer.Serialize(new
        {
            participantKey = participantKey.Value.ToString("D"),
            diaryId = "DIARY-PAIN-01",
            idempotencyKey = "idem-raw-string-pk-01",
            consentRevision = "v1.0",
            deviceTimestampUtc = SystemClock.Instance.UtcNow.AddSeconds(-30),
            answersJson = "{\"pain_score\":3}",
        });
        using (var rawStringReq = new HttpRequestMessage(HttpMethod.Post, eproPath)
        {
            Content = new StringContent(rawStringPayload, Encoding.UTF8, "application/json"),
        })
        {
            rawStringReq.Headers.Add(GatewayHeaders.SigToken, rawStringToken);
            HttpResponseMessage rawStringResp = await client.SendAsync(rawStringReq, ct);
            rawStringResp.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // 8. Raw JSON payload with legacy {"value":"<guid>"} participantKey remains backwards-compatible.
        string legacyObjectToken = await ObtainStepUpTokenAsync(client, password, eproPath, "beacon.epro.submit", ct);
        string legacyObjectPayload = JsonSerializer.Serialize(new
        {
            participantKey = new { value = participantKey.Value.ToString("D") },
            diaryId = "DIARY-PAIN-01",
            idempotencyKey = "idem-legacy-obj-pk-01",
            consentRevision = "v1.0",
            deviceTimestampUtc = SystemClock.Instance.UtcNow.AddSeconds(-20),
            answersJson = "{\"pain_score\":2}",
        });
        using (var legacyObjectReq = new HttpRequestMessage(HttpMethod.Post, eproPath)
        {
            Content = new StringContent(legacyObjectPayload, Encoding.UTF8, "application/json"),
        })
        {
            legacyObjectReq.Headers.Add(GatewayHeaders.SigToken, legacyObjectToken);
            HttpResponseMessage legacyObjectResp = await client.SendAsync(legacyObjectReq, ct);
            legacyObjectResp.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // 9. Raw JSON offline-submissions envelope with plain string participantKey succeeds without X-Sig-Token.
        string rawOfflinePayload = JsonSerializer.Serialize(new
        {
            idempotencyKey = "idem-offline-raw-string-01",
            consentRevision = "v1.0",
            participantKey = participantKey.Value.ToString("D"),
            capturedAtUtc = SystemClock.Instance.UtcNow.AddMinutes(-5),
            payloadHash = "sha256:offline-ecoa-raw-1",
            locale = "en-US",
        });
        using var rawOfflineReq = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/participant/studies/{studyKey}/offline-submissions")
        {
            Content = new StringContent(rawOfflinePayload, Encoding.UTF8, "application/json"),
        };
        HttpResponseMessage rawOfflineResp = await client.SendAsync(rawOfflineReq, ct);
        rawOfflineResp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private async Task SeedActiveParticipantConsentAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        ClinicalParticipantId participantKey,
        string displayName,
        CancellationToken ct)
    {
        using IServiceScope scope = _platformFactory.Services.CreateScope();
        IBeaconConsentService consentService = scope.ServiceProvider.GetRequiredService<IBeaconConsentService>();

        var staffCaller = new GxPCallerContext(
            "pi-epro-seed",
            tenantKey,
            new HashSet<string>(["pi"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        var participantCaller = new GxPCallerContext(
            participantKey.ToString(),
            tenantKey,
            new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyKey.ToString()], StringComparer.OrdinalIgnoreCase),
            IsParticipant: true,
            ParticipantSubject: participantKey.ToString(),
            DisplayName: displayName);

        await consentService.PinTemplateAsync(
            staffCaller,
            tenantKey,
            studyKey,
            new ConsentTemplateSummary("ICF-EPRO", "v1.0", "en-US", "P-1.0", SampleDigest, 80, false, DateTimeOffset.UnixEpoch, DefaultAnswerKey),
            ct);

        ParticipantComprehensionAttemptOutcome comp = await consentService.SubmitComprehensionAttemptAsync(
            participantCaller,
            new ParticipantComprehensionAttemptRequest(tenantKey, studyKey, participantKey, "ICF-EPRO", "v1.0", "en-US", SampleDigest, DefaultAnswerKey),
            ct);
        comp.Passed.Should().BeTrue();

        string liveness = BiometricLivenessTokenService.IssueToken(
            subjectPseudonym: participantKey.ToString(),
            antiSpoofScore: 0.98m,
            isLive: true,
            mode: BiometricLivenessTokenService.CameraMode,
            secret: TestSecurityContext.BiometricLivenessKeyBytes,
            now: SystemClock.Instance.UtcNow,
            tenantId: tenantKey.ToString(),
            issuerId: participantKey.ToString(),
            studyId: studyKey.ToString(),
            siteId: siteKey.ToString());

        ParticipantConsentCaptureOutcome consent = await consentService.SubmitConsentAsync(
            participantCaller,
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-EPRO", "v1.0", "en-US", comp.AttestationToken!, liveness, "Signed electronically", SampleDigest),
            ct);
        consent.Succeeded.Should().BeTrue();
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
        return body!.SigToken;
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreatePlatformHostFactory(
        List<GxPAuditEntryInput> capturedAuditInputs) =>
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
                string auditDbName = $"beacon-epro-signing-{Guid.NewGuid():N}";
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
                services.RemoveAll<IGxPMerkleAuditService<BeaconDbContext>>();
                services.AddScoped<IGxPMerkleAuditService<BeaconDbContext>>(sp =>
                {
                    var inner = new PostgresGxPMerkleAuditService<BeaconDbContext>(
                        sp.GetRequiredService<IServiceScopeFactory>());
                    return new CapturingAuditService(inner, capturedAuditInputs);
                });
            });
        });

    private sealed class CapturingAuditService(
        IGxPMerkleAuditService<BeaconDbContext> inner,
        List<GxPAuditEntryInput> captured) : IGxPMerkleAuditService<BeaconDbContext>
    {
        public Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default)
        {
            captured.Add(input);
            return inner.AppendAsync(input, cancellationToken);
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
}
