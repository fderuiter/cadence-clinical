using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// End-to-end participant BFF flows through <see cref="BeaconPortalEntryPoint"/> into a co-located
/// <see cref="SingleProductTestHost"/> Beacon host: consent capture, offline replay deduplication,
/// withdrawal, localized eConsent template/comprehension/liveness, and re-consent satisfaction.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconPortalParticipantFlowTests : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IAsyncLifetime
{
    private readonly WebApplicationFactory<BeaconPortalEntryPoint> _baseFactory;
    private SingleProductTestHost _backendHost = null!;
    private WebApplicationFactory<BeaconPortalEntryPoint> _factory = null!;

    /// <summary>
    /// Initializes a new instance of the <see cref="BeaconPortalParticipantFlowTests"/> class.
    /// </summary>
    public BeaconPortalParticipantFlowTests(WebApplicationFactory<BeaconPortalEntryPoint> factory)
    {
        _baseFactory = factory;
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _backendHost = await BeaconIntegrationHostSupport.StartInMemoryBeaconHostAsync(
            $"beacon-portal-flows-{Guid.NewGuid():N}",
            configureServices: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IBeaconBiometricLivenessEvaluator>(
                    new BeaconIntegrationHostSupport.PortalTestLivenessEvaluator()));
            });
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
    /// Verifies out-of-scope participant consent is denied, duplicate offline replay is deduplicated,
    /// mutated payload conflicts, and consent withdrawal blocks subsequent replay.
    /// </summary>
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

        await BeaconIntegrationHostSupport.PinTemplateAsync(_backendHost, tenantKey, studyKey, ct);
        BeaconIntegrationHostSupport.RegisterCredential(_factory, tenantKey, participantKey, password, "Jane Participant");

        using HttpClient client = BeaconIntegrationHostSupport.CreateParticipantClient(
            _factory, tenantKey, studyKey, participantKey, "Jane Participant");

        string comprehensionToken = await BeaconIntegrationHostSupport.ObtainComprehensionTokenAsync(
            client, tenantKey, studyKey, participantKey, ct);
        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string livenessToken = BeaconIntegrationHostSupport.IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey);

        string outOfScopeSigToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(
            client, password, consentPath, "beacon.consent.capture", ct);
        using var outOfScopeReq = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(otherParticipantKey.Value),
                "ICF-PORTAL", "v1.0", "en-US", comprehensionToken, livenessToken,
                "I consent", BeaconIntegrationHostSupport.SampleDigest)),
        };
        outOfScopeReq.Headers.Add(GatewayHeaders.SigToken, outOfScopeSigToken);
        HttpResponseMessage outOfScope = await client.SendAsync(outOfScopeReq, ct);
        outOfScope.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        string consentSigToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(
            client, password, consentPath, "beacon.consent.capture", ct);
        using var consentReq = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value), new EdgeParticipantId(participantKey.Value),
                "ICF-PORTAL", "v1.0", "en-US", comprehensionToken, livenessToken,
                "I consent", BeaconIntegrationHostSupport.SampleDigest)),
        };
        consentReq.Headers.Add(GatewayHeaders.SigToken, consentSigToken);
        HttpResponseMessage consentResponse = await client.SendAsync(consentReq, ct);
        consentResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeConsentConfirmation? confirmation = await consentResponse.Content.ReadFromJsonAsync<EdgeConsentConfirmation>(ct);
        confirmation.Should().NotBeNull();
        confirmation!.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        confirmation.AuditBlockHash.Should().NotBeNullOrWhiteSpace();

        IGxPMerkleAuditService audit = _backendHost.Services.GetRequiredService<IGxPMerkleAuditService>();
        (await audit.GetChainAsync(tenantKey, cancellationToken: ct)).Should().Contain(e =>
            e.Action == "ESIGN" && e.ActorId == participantKey.ToString());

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

        string withdrawPath = $"/api/v1/participant/studies/{studyKey}/consent/withdraw";
        string withdrawSigToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(
            client, password, withdrawPath, "beacon.consent.withdraw", ct);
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

    /// <summary>
    /// Verifies localized template fetch, comprehension alias, liveness unavailable/verified responses,
    /// and Part 11 consent capture through the Portal BFF.
    /// </summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantEdgeEconsentFlow_TemplateComprehensionLivenessAndCapture_SucceedsThroughPortalBff()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        using IServiceScope consentScope = _backendHost.Services.CreateScope();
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
                "ICF-PORTAL", "v1.0", "es-ES", "P-1.0", BeaconIntegrationHostSupport.SampleDigest, 80, false,
                DateTimeOffset.UnixEpoch, BeaconIntegrationHostSupport.DefaultAnswerKey,
                TemplateTitle: "Consentimiento Informado",
                Clauses: [new ConsentClause("c1", "Participación Voluntaria", "Usted puede retirarse en cualquier momento.")],
                ComprehensionQuestions: [new ConsentComprehensionQuestion("q1", "¿Es voluntaria su participación?", ["voluntary", "mandatory"])]),
            ct);

        BeaconIntegrationHostSupport.RegisterCredential(_factory, tenantKey, participantKey, "PortalEdgePass!99", "Elena Vance");
        using HttpClient client = BeaconIntegrationHostSupport.CreateParticipantClient(
            _factory, tenantKey, studyKey, participantKey, "Elena Vance");

        HttpResponseMessage templateResponse = await client.GetAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/template?locale=es", ct);
        templateResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantConsentTemplate? template = await templateResponse.Content.ReadFromJsonAsync<EdgeParticipantConsentTemplate>(ct);
        template.Should().NotBeNull();
        template!.Locale.Should().Be("es-ES");
        template.TemplateTitle.Should().Be("Consentimiento Informado");
        template.DocumentDigestSha256.Should().Be(BeaconIntegrationHostSupport.SampleDigest);
        template.Clauses.Should().ContainSingle();
        template.Questions.Should().ContainSingle();

        HttpResponseMessage compResponse = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/comprehension",
            new EdgeComprehensionAttemptRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeParticipantId(participantKey.Value),
                "ICF-PORTAL", "v1.0", "es-ES", BeaconIntegrationHostSupport.SampleDigest, BeaconIntegrationHostSupport.DefaultAnswerKey),
            ct);
        compResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeComprehensionAttemptOutcome? compOutcome = await compResponse.Content.ReadFromJsonAsync<EdgeComprehensionAttemptOutcome>(ct);
        compOutcome.Should().NotBeNull();
        compOutcome!.Passed.Should().BeTrue();
        compOutcome.AttestationToken.Should().NotBeNullOrWhiteSpace();

        HttpResponseMessage unavailableLiveness = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/liveness",
            new EdgeParticipantLivenessRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), [BeaconIntegrationHostSupport.ValidPngFrameBase64], "force-unavailable"),
            ct);
        unavailableLiveness.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        HttpResponseMessage livenessResponse = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/liveness",
            new EdgeParticipantLivenessRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), [BeaconIntegrationHostSupport.ValidPngFrameBase64], "blink"),
            ct);
        livenessResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantLivenessOutcome? livenessOutcome = await livenessResponse.Content.ReadFromJsonAsync<EdgeParticipantLivenessOutcome>(ct);
        livenessOutcome.Should().NotBeNull();
        livenessOutcome!.IsLive.Should().BeTrue();
        livenessOutcome.LivenessToken.Should().NotBeNullOrWhiteSpace();

        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string sigToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(
            client, "PortalEdgePass!99", consentPath, "beacon.consent.capture", ct);
        using var captureRequest = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), "ICF-PORTAL", "v1.0", "es-ES",
                compOutcome.AttestationToken!, livenessOutcome.LivenessToken!, "I agree to participate", BeaconIntegrationHostSupport.SampleDigest)),
        };
        captureRequest.Headers.Add(GatewayHeaders.SigToken, sigToken);
        HttpResponseMessage captureResponse = await client.SendAsync(captureRequest, ct);
        captureResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// Verifies participant consent capture satisfies a pending re-consent requirement and rejects placeholder digests.
    /// </summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task ParticipantConsentCapture_SatisfiesPendingReconsentRequirement_AndRejectsPlaceholderDigestAndEmptyAttestations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        using IServiceScope consentScope = _backendHost.Services.CreateScope();
        IBeaconConsentService consentService = consentScope.ServiceProvider.GetRequiredService<IBeaconConsentService>();
        GxPCallerContext staffCaller = new(
            "pi-reconsent-1",
            tenantKey,
            new HashSet<string>(["pi"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        await consentService.PinTemplateAsync(
            staffCaller,
            tenantKey,
            studyKey,
            new ConsentTemplateSummary(
                "ICF-MAIN", "v2.0", "en", "P-2.0", BeaconIntegrationHostSupport.SampleDigest, 80, true,
                DateTimeOffset.UnixEpoch, BeaconIntegrationHostSupport.DefaultAnswerKey),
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

        BeaconIntegrationHostSupport.RegisterCredential(_factory, tenantKey, participantKey, "ReconsentPass!99", "Alex Rivera");
        using HttpClient client = BeaconIntegrationHostSupport.CreateParticipantClient(
            _factory, tenantKey, studyKey, participantKey, "Alex Rivera");

        HttpResponseMessage beforeEligibility = await client.GetAsync(
            $"/api/v1/participant/studies/{studyKey}/eligibility", ct);
        beforeEligibility.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeParticipantEligibilityStatus? beforeStatus =
            await beforeEligibility.Content.ReadFromJsonAsync<EdgeParticipantEligibilityStatus>(ct);
        beforeStatus.Should().NotBeNull();
        beforeStatus!.PendingReconsentRevisions.Should().Contain("v2.0");

        string consentPath = $"/api/v1/participant/studies/{studyKey}/consent";
        string badSigToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(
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

        HttpResponseMessage compResponse = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/comprehension",
            new EdgeComprehensionAttemptRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeParticipantId(participantKey.Value),
                "ICF-MAIN", "v2.0", "en", BeaconIntegrationHostSupport.SampleDigest, BeaconIntegrationHostSupport.DefaultAnswerKey),
            ct);
        compResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EdgeComprehensionAttemptOutcome? compOutcome =
            await compResponse.Content.ReadFromJsonAsync<EdgeComprehensionAttemptOutcome>(ct);
        compOutcome!.Passed.Should().BeTrue();

        string livenessToken = BeaconIntegrationHostSupport.IssueLivenessToken(tenantKey, studyKey, siteKey, participantKey);
        string validSigToken = await BeaconIntegrationHostSupport.ObtainStepUpTokenAsync(
            client, "ReconsentPass!99", consentPath, "beacon.consent.capture", ct);
        using var validRequest = new HttpRequestMessage(HttpMethod.Post, consentPath)
        {
            Content = JsonContent.Create(new EdgeConsentSubmissionRequest(
                new EdgeTenantId(tenantKey.Value), new EdgeStudyId(studyKey.Value), new EdgeSiteId(siteKey.Value),
                new EdgeParticipantId(participantKey.Value), "ICF-MAIN", "v2.0", "en",
                compOutcome.AttestationToken!, livenessToken, "Re-consent acknowledgment", BeaconIntegrationHostSupport.SampleDigest)),
        };
        validRequest.Headers.Add(GatewayHeaders.SigToken, validSigToken);
        HttpResponseMessage validResponse = await client.SendAsync(validRequest, ct);
        validResponse.StatusCode.Should().Be(HttpStatusCode.OK);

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
}
