using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.IntegrationTests.Beacon;

public sealed class BeaconPortalPerimeterTests : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>
{
    private const string SampleDigest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret

    private readonly WebApplicationFactory<BeaconPortalEntryPoint> _factory;

    public BeaconPortalPerimeterTests(WebApplicationFactory<BeaconPortalEntryPoint> factory)
    {
        _factory = factory;
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void BeaconPortalAssembly_HasZeroReferencesToStaffOrAllocateAssemblies()
    {
        string[] referenced = typeof(BeaconPortalEntryPoint).Assembly
            .GetReferencedAssemblies()
            .Select(static a => a.Name ?? string.Empty)
            .ToArray();

        string[] forbiddenPrefixes =
        [
            "Cadence.Platform.Host",
            "Cadence.Products.Allocate",
            "Cadence.Products.Atlas",
            "Cadence.Products.Blueprint",
            "Cadence.Products.Assure",
            "Cadence.Products.Vigil",
            "Cadence.Products.Lens",
            "Cadence.Workspace",
        ];

        foreach (string forbidden in forbiddenPrefixes)
        {
            referenced.Should().NotContain(
                name => name.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase),
                "Cadence.Beacon.Portal must remain physically isolated from staff and blinding assemblies");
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
    [KernelRule("K-SCOPE-1")]
    public async Task StaffAndBlindingRoutes_ArePhysicallyBlockedEvenWithValidParticipantToken(string staffRoute)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = _factory.CreateClient();
        var validator = (HmacParticipantTokenValidator)_factory.Services.GetRequiredService<IParticipantTokenValidator>();
        string token = validator.IssueParticipantToken(ClinicalTenantId.New(), ClinicalParticipantId.New());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response = await client.GetAsync(staffRoute, ct);

        response.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task ParticipantRoutes_RejectMissingAndNonParticipantStaffTokens()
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

        IBeaconConsentService consentService = _factory.Services.GetRequiredService<IBeaconConsentService>();
        var staffCaller = new GxPCallerContext(
            "crc-portal-test",
            tenantKey,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-01"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        await consentService.PinTemplateAsync(
            staffCaller,
            tenantKey,
            studyKey,
            new ConsentTemplateSummary("ICF-PORTAL", "v1.0", "en-US", "P-1.0", SampleDigest, 80, false, DateTimeOffset.UnixEpoch),
            ct);

        var validator = (HmacParticipantTokenValidator)_factory.Services.GetRequiredService<IParticipantTokenValidator>();
        string token = validator.IssueParticipantToken(tenantKey, participantKey);

        using HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Out-of-scope participant consent submission is rejected with 403.
        HttpResponseMessage outOfScope = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent",
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, otherParticipantKey,
                "ICF-PORTAL", "v1.0", "en-US", 95, "live-portal-wrong", 0.97m,
                "Other Person", "I consent", SampleDigest),
            ct);
        outOfScope.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Valid participant consent capture succeeds.
        HttpResponseMessage consentResponse = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent",
            new ParticipantConsentSubmissionRequest(
                tenantKey, studyKey, siteKey, participantKey,
                "ICF-PORTAL", "v1.0", "en-US", 95, "live-portal-ok", 0.97m,
                "Jane Participant", "I consent", SampleDigest),
            ct);
        consentResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        // Duplicate offline replay returns 201 then 200 with the exact same ReceiptId.
        var envelope = new OfflineSubmissionEnvelope(
            "idem-portal-001",
            "v1.0",
            participantKey,
            new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            "sha256:portal-ecoa-1",
            "en-US");

        HttpResponseMessage firstReplay = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/offline-submissions", envelope, ct);
        firstReplay.StatusCode.Should().Be(HttpStatusCode.Created);
        OfflineSubmissionResult? firstBody = await firstReplay.Content.ReadFromJsonAsync<OfflineSubmissionResult>(ct);

        HttpResponseMessage secondReplay = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/offline-submissions", envelope, ct);
        secondReplay.StatusCode.Should().Be(HttpStatusCode.OK);
        OfflineSubmissionResult? secondBody = await secondReplay.Content.ReadFromJsonAsync<OfflineSubmissionResult>(ct);

        secondBody.Should().NotBeNull();
        secondBody!.WasDuplicateReplay.Should().BeTrue();
        secondBody.ReceiptId.Should().Be(firstBody!.ReceiptId);

        using HttpResponseMessage changedReplay = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/offline-submissions",
            envelope with { CapturedAtUtc = envelope.CapturedAtUtc.AddSeconds(1) }, ct);
        changedReplay.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Withdraw consent and verify subsequent replayed offline submission is denied with 403 while historical evidence stays intact.
        HttpResponseMessage withdrawResponse = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/consent/withdraw",
            new { Reason = "Participant opted out" },
            ct);
        withdrawResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        ParticipantEligibilityStatus? withdrawn = await withdrawResponse.Content.ReadFromJsonAsync<ParticipantEligibilityStatus>(ct);
        withdrawn!.IsWithdrawn.Should().BeTrue();
        withdrawn.PriorSignedEvidenceCount.Should().Be(1);

        HttpResponseMessage postWithdrawReplay = await client.PostAsJsonAsync(
            $"/api/v1/participant/studies/{studyKey}/offline-submissions",
            envelope,
            ct);
        postWithdrawReplay.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
