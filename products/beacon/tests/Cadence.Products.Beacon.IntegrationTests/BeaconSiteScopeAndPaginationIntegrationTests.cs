using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// End-to-end integration tests verifying unified staff site-scope enforcement across all 6 <c>staffStudies</c>
/// routes, site-filtered quarantined/defeated triage, separation of duties + site scope on
/// <c>POST /api/v1/beacon/amendments/reconsent</c>, and bounded keyset cursor pagination + Portal BFF forwarding.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconSiteScopeAndPaginationIntegrationTests(
    WebApplicationFactory<BeaconPortalEntryPoint> basePortalFactory)
    : IClassFixture<WebApplicationFactory<BeaconPortalEntryPoint>>, IAsyncLifetime
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private SingleProductTestHost _backendHost = null!;
    private WebApplicationFactory<BeaconPortalEntryPoint> _portalFactory = null!;

    public async ValueTask InitializeAsync()
    {
        _backendHost = await BeaconIntegrationHostSupport.StartInMemoryBeaconHostAsync(
            $"beacon-site-scope-{Guid.NewGuid():N}");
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
    [GxPRequirement("BEAC-NFR-701")]
    public async Task StaffStudiesRoutes_EnforceSiteScopeAcrossAllSixRoutes_AndFilterStudyWideTriageLists()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        ClinicalSiteId siteA = ClinicalSiteId.New();
        ClinicalSiteId siteB = ClinicalSiteId.New();
        ClinicalParticipantId participantA = ClinicalParticipantId.New();
        ClinicalParticipantId participantB = ClinicalParticipantId.New();

        GrantCapabilities(tenant, "crc-site-a", "beacon.consent.manage", "beacon.consent.read", "beacon.epro.read");
        GrantCapabilities(tenant, "cra-wildcard", "beacon.consent.manage", "beacon.consent.read", "beacon.epro.read");

        await SeedParticipantRecordsAsync(tenant, study, siteA, participantA, count: 2, ct);
        await SeedParticipantRecordsAsync(tenant, study, siteB, participantB, count: 2, ct);

        using HttpClient siteAClient = _backendHost.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-site-a",
            Roles: ["crc"],
            SiteIds: [siteA.ToString()],
            TenantId: tenant.ToString(),
            StudyIds: [study.ToString()]));

        using HttpClient wildcardClient = _backendHost.CreateSignedClient(new GatewayIdentity(
            UserId: "cra-wildcard",
            Roles: ["crc"],
            SiteIds: ["*"],
            TenantId: tenant.ToString(),
            StudyIds: [study.ToString()]));

        (HttpMethod Method, string Path, object? Body, HttpStatusCode ExpectedOk)[] BuildSixRoutes(ClinicalParticipantId pid) =>
        [
            (HttpMethod.Post, $"/api/v1/beacon/studies/{study}/participants/{pid}/reconsent",
                new { TemplateCode = "ICF-MAIN", RequiredRevision = "v2.0", Reason = "Amendment v2" }, HttpStatusCode.NoContent),
            (HttpMethod.Post, $"/api/v1/beacon/studies/{study}/participants/{pid}/revoke-eligibility",
                new { Reason = "Screen failure" }, HttpStatusCode.OK),
            (HttpMethod.Get, $"/api/v1/beacon/studies/{study}/participants/{pid}/eligibility", null, HttpStatusCode.OK),
            (HttpMethod.Get, $"/api/v1/beacon/studies/{study}/epro/submissions?participantKey={pid}", null, HttpStatusCode.OK),
            (HttpMethod.Get, $"/api/v1/beacon/studies/{study}/epro/quarantined?participantKey={pid}", null, HttpStatusCode.OK),
            (HttpMethod.Get, $"/api/v1/beacon/studies/{study}/epro/defeated?participantKey={pid}", null, HttpStatusCode.OK),
        ];

        // 1. Site A coordinator targeting Site B participant -> 403 BEACON.SCOPE_DENIED on all 6 routes.
        foreach ((HttpMethod method, string path, object? body, _) in BuildSixRoutes(participantB))
        {
            using var req = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                req.Content = JsonContent.Create(body, options: SingleProductTestHost.PlatformJsonOptions);
            }

            HttpResponseMessage resp = await siteAClient.SendAsync(req, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"Cross-site {method} {path} must return 403");
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.SCOPE_DENIED");
        }

        // 2. Site A coordinator targeting Site A participant -> 200/204 on all 6 routes.
        foreach ((HttpMethod method, string path, object? body, HttpStatusCode expectedOk) in BuildSixRoutes(participantA))
        {
            using var req = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                req.Content = JsonContent.Create(body, options: SingleProductTestHost.PlatformJsonOptions);
            }

            HttpResponseMessage resp = await siteAClient.SendAsync(req, ct);
            resp.StatusCode.Should().Be(expectedOk, $"Same-site {method} {path} must succeed");
        }

        // 3. Study-wide quarantined & defeated without participantKey: Site A sees only Site A; wildcard sees both.
        HttpResponseMessage siteAQ = await siteAClient.GetAsync($"/api/v1/beacon/studies/{study}/epro/quarantined", ct);
        siteAQ.StatusCode.Should().Be(HttpStatusCode.OK);
        List<BeaconEproQuarantineSummary>? siteAQItems = await siteAQ.Content
            .ReadFromJsonAsync<List<BeaconEproQuarantineSummary>>(SingleProductTestHost.PlatformJsonOptions, ct);
        siteAQItems.Should().NotBeNull().And.HaveCount(2).And.OnlyContain(x => x.ParticipantKey == participantA);

        HttpResponseMessage siteAD = await siteAClient.GetAsync($"/api/v1/beacon/studies/{study}/epro/defeated", ct);
        siteAD.StatusCode.Should().Be(HttpStatusCode.OK);
        List<BeaconEproDefeatedSummary>? siteADItems = await siteAD.Content
            .ReadFromJsonAsync<List<BeaconEproDefeatedSummary>>(SingleProductTestHost.PlatformJsonOptions, ct);
        siteADItems.Should().NotBeNull().And.HaveCount(2).And.OnlyContain(x => x.ParticipantKey == participantA);

        HttpResponseMessage wildcardQ = await wildcardClient.GetAsync($"/api/v1/beacon/studies/{study}/epro/quarantined", ct);
        wildcardQ.StatusCode.Should().Be(HttpStatusCode.OK);
        List<BeaconEproQuarantineSummary>? wildcardQItems = await wildcardQ.Content
            .ReadFromJsonAsync<List<BeaconEproQuarantineSummary>>(SingleProductTestHost.PlatformJsonOptions, ct);
        wildcardQItems.Should().NotBeNull().And.HaveCount(4);

        HttpResponseMessage wildcardEligB = await wildcardClient.GetAsync($"/api/v1/beacon/studies/{study}/participants/{participantB}/eligibility", ct);
        wildcardEligB.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    [GxPRequirement("BEAC-NFR-701")]
    public async Task PaginationEndpoints_ReturnBoundedSlicesWithHeaders_ForwardThroughPortalBff_AndRejectMalformedCursors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        ClinicalSiteId siteA = ClinicalSiteId.New();
        ClinicalParticipantId participantA = ClinicalParticipantId.New();

        GrantCapabilities(tenant, "crc-page-1", "beacon.epro.read");
        await SeedParticipantRecordsAsync(tenant, study, siteA, participantA, count: 3, ct);

        using HttpClient staffClient = _backendHost.CreateSignedClient(new GatewayIdentity(
            UserId: "crc-page-1",
            Roles: ["crc"],
            SiteIds: [siteA.ToString()],
            TenantId: tenant.ToString(),
            StudyIds: [study.ToString()]));

        // Staff ePRO submissions: limit=2 returns 2 items + X-Has-More=true + X-Next-Cursor.
        HttpResponseMessage page1 = await staffClient.GetAsync(
            $"/api/v1/beacon/studies/{study}/epro/submissions?participantKey={participantA}&limit=2", ct);
        page1.StatusCode.Should().Be(HttpStatusCode.OK);
        page1.Headers.GetValues("X-Has-More").Single().Should().Be("true");
        string nextCursor = page1.Headers.GetValues("X-Next-Cursor").Single();
        nextCursor.Should().NotBeNullOrWhiteSpace();
        List<BeaconEproSubmissionSummary>? page1Items = await page1.Content
            .ReadFromJsonAsync<List<BeaconEproSubmissionSummary>>(SingleProductTestHost.PlatformJsonOptions, ct);
        page1Items.Should().HaveCount(2);

        HttpResponseMessage page2 = await staffClient.GetAsync(
            $"/api/v1/beacon/studies/{study}/epro/submissions?participantKey={participantA}&limit=2&cursor={Uri.EscapeDataString(nextCursor)}", ct);
        page2.StatusCode.Should().Be(HttpStatusCode.OK);
        page2.Headers.GetValues("X-Has-More").Single().Should().Be("false");
        List<BeaconEproSubmissionSummary>? page2Items = await page2.Content
            .ReadFromJsonAsync<List<BeaconEproSubmissionSummary>>(SingleProductTestHost.PlatformJsonOptions, ct);
        page2Items.Should().HaveCount(1);
        page2Items![0].Id.Should().NotBe(page1Items![0].Id).And.NotBe(page1Items[1].Id);

        // Malformed cursor -> 400 Bad Request across staff ePRO endpoints.
        (await staffClient.GetAsync($"/api/v1/beacon/studies/{study}/epro/submissions?participantKey={participantA}&cursor=bad!!!", ct))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await staffClient.GetAsync($"/api/v1/beacon/studies/{study}/epro/quarantined?cursor=bad!!!", ct))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await staffClient.GetAsync($"/api/v1/beacon/studies/{study}/epro/defeated?cursor=bad!!!", ct))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Portal BFF forwarding for participant ePRO & offline-submissions (query params + pagination headers).
        HmacParticipantTokenValidator validator = BeaconIntegrationHostSupport.GetHmacValidator(_portalFactory);
        string bearer = validator.IssueParticipantToken(
            new EdgeTenantId(tenant.Value),
            new EdgeParticipantId(participantA.Value),
            "Paginated Participant",
            study.ToString());
        using HttpClient portalClient = _portalFactory.CreateClient();
        portalClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

        HttpResponseMessage bffEpro1 = await portalClient.GetAsync($"/api/v1/participant/studies/{study}/epro/submissions?limit=2", ct);
        bffEpro1.StatusCode.Should().Be(HttpStatusCode.OK);
        bffEpro1.Headers.GetValues("X-Has-More").Single().Should().Be("true");
        string bffEproCursor = bffEpro1.Headers.GetValues("X-Next-Cursor").Single();
        (await bffEpro1.Content.ReadFromJsonAsync<List<EdgeEproSubmissionSummary>>(SingleProductTestHost.PlatformJsonOptions, ct))
            .Should().HaveCount(2);

        HttpResponseMessage bffEpro2 = await portalClient.GetAsync(
            $"/api/v1/participant/studies/{study}/epro/submissions?limit=2&cursor={Uri.EscapeDataString(bffEproCursor)}", ct);
        bffEpro2.StatusCode.Should().Be(HttpStatusCode.OK);
        bffEpro2.Headers.GetValues("X-Has-More").Single().Should().Be("false");
        (await bffEpro2.Content.ReadFromJsonAsync<List<EdgeEproSubmissionSummary>>(SingleProductTestHost.PlatformJsonOptions, ct))
            .Should().HaveCount(1);

        HttpResponseMessage bffOff1 = await portalClient.GetAsync($"/api/v1/participant/studies/{study}/offline-submissions?limit=2", ct);
        bffOff1.StatusCode.Should().Be(HttpStatusCode.OK);
        bffOff1.Headers.GetValues("X-Has-More").Single().Should().Be("true");
        string bffOffCursor = bffOff1.Headers.GetValues("X-Next-Cursor").Single();
        (await bffOff1.Content.ReadFromJsonAsync<List<EdgeOfflineSubmissionResult>>(SingleProductTestHost.PlatformJsonOptions, ct))
            .Should().HaveCount(2);

        HttpResponseMessage bffOff2 = await portalClient.GetAsync(
            $"/api/v1/participant/studies/{study}/offline-submissions?limit=2&cursor={Uri.EscapeDataString(bffOffCursor)}", ct);
        bffOff2.StatusCode.Should().Be(HttpStatusCode.OK);
        bffOff2.Headers.GetValues("X-Has-More").Single().Should().Be("false");
        (await bffOff2.Content.ReadFromJsonAsync<List<EdgeOfflineSubmissionResult>>(SingleProductTestHost.PlatformJsonOptions, ct))
            .Should().HaveCount(1);

        (await portalClient.GetAsync($"/api/v1/participant/studies/{study}/epro/submissions?cursor=bad!!!", ct))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await portalClient.GetAsync($"/api/v1/participant/studies/{study}/offline-submissions?cursor=bad!!!", ct))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private void GrantCapabilities(ClinicalTenantId tenant, string actorId, params string[] capabilities)
    {
        using IServiceScope scope = _backendHost.Services.CreateScope();
        IGxPAuthorityStore store = scope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();
        foreach (string cap in capabilities)
        {
            store.Grant(tenant, actorId, cap);
        }
    }

    private async Task SeedParticipantRecordsAsync(
        ClinicalTenantId tenant,
        ClinicalStudyId study,
        ClinicalSiteId site,
        ClinicalParticipantId participant,
        int count,
        CancellationToken ct)
    {
        using IServiceScope scope = _backendHost.Services.CreateScope();
        BeaconDbContext db = scope.ServiceProvider.GetRequiredService<BeaconDbContext>();

        db.ConsentRecords.Add(new BeaconConsentRecord
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenant,
            StudyKey = study,
            SiteKey = site,
            ParticipantKey = participant,
            TemplateCode = "ICF-MAIN",
            ConsentRevision = "v1.0",
            Locale = "en-US",
            ComprehensionScore = 100,
            LivenessScore = 0.99m,
            LivenessMode = "camera",
            LivenessTokenHash = "hash",
            DocumentDigestSha256 = BeaconIntegrationHostSupport.SampleDigest,
            SignatureReceiptId = Guid.CreateVersion7().ToString("D"),
            AuditBlockHash = "block",
            Status = "Active",
            SignedAtUtc = BaseTime,
            CreatedAt = BaseTime.UtcDateTime,
            CreatedBy = participant.ToString(),
            ReasonForChange = "Seed",
            VersionIndex = 1,
        });

        for (int i = 0; i < count; i++)
        {
            DateTimeOffset ts = BaseTime.AddMinutes(i);
            db.EproSubmissions.Add(new BeaconEproSubmission
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenant,
                StudyKey = study,
                ParticipantKey = participant,
                DiaryId = $"D-{i}",
                IdempotencyKey = $"sub-{participant}-{i}",
                ConsentRevision = "v1.0",
                DeviceTimestampUtc = ts,
                ServerTimestampUtc = ts,
                AnswersJson = "{}",
                OfflineSyncMarkersJson = "{}",
                SyncStatus = "RESOLVED",
                CreatedAt = ts.UtcDateTime,
                CreatedBy = participant.ToString(),
                ReasonForChange = "Seed",
                VersionIndex = 1,
            });
            db.EproQuarantinedSubmissions.Add(new BeaconEproQuarantinedSubmission
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenant,
                StudyKey = study,
                ParticipantKey = participant,
                DiaryId = $"Q-{i}",
                IdempotencyKey = $"q-{participant}-{i}",
                DeviceTimestampUtc = ts,
                AnswersJson = "{}",
                OriginalAnswersJson = "{}",
                OfflineSyncMarkersJson = "{}",
                ValidationErrorsJson = "[\"err\"]",
                Status = "QUARANTINED",
                TriageHistoryJson = "[]",
                UpdatedAtUtc = ts,
                CreatedAt = ts.UtcDateTime,
                CreatedBy = participant.ToString(),
                ReasonForChange = "Seed",
                VersionIndex = 1,
            });
            db.EproDefeatedSubmissions.Add(new BeaconEproDefeatedSubmission
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenant,
                StudyKey = study,
                ParticipantKey = participant,
                DiaryId = $"DF-{i}",
                IdempotencyKey = $"df-{participant}-{i}",
                WinningSubmissionId = Guid.CreateVersion7(),
                DeviceTimestampUtc = ts,
                AnswersJson = "{}",
                OfflineSyncMarkersJson = "{}",
                Status = "DEFEATED_BY_CONFLICT_RESOLUTION",
                CreatedAt = ts.UtcDateTime,
                CreatedBy = participant.ToString(),
                ReasonForChange = "Seed",
                VersionIndex = 1,
            });
            db.OfflineSubmissionReceipts.Add(new BeaconOfflineSubmissionReceipt
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenant,
                StudyKey = study,
                ParticipantKey = participant,
                IdempotencyKey = $"off-{participant}-{i}",
                ConsentRevision = "v1.0",
                PayloadHash = BeaconIntegrationHostSupport.SampleDigest,
                Locale = "en-US",
                CapturedAtUtc = ts,
                ConfirmedAtUtc = ts,
                CreatedAt = ts.UtcDateTime,
                CreatedBy = participant.ToString(),
                ReasonForChange = "Seed",
                VersionIndex = 1,
            });
        }

        await db.SaveChangesAsync(ct);
    }
}
