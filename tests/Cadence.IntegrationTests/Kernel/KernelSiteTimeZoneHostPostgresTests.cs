using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Folio.Ecrf;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

using static Cadence.IntegrationTests.Kernel.KernelCollectionScenario;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL tests that a site's IANA time zone (<c>CORE-NFR-713</c>) reaches the kernel through the real host's HTTP
/// endpoints rather than commands sent below the API: site registration and study linking carry the zone, an existing
/// site or study site gets one through <c>PUT …/time-zone</c> with a reason for change and an event, the enrollment
/// schedule resolves its dates in that zone, and an eCRF form opened and saved through <c>/api/v1/execution/forms</c>
/// records the study site's zone with the form time and with every value it captures.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelSiteTimeZoneHostPostgresTests(ExecutionFormModulePostgresFixture fixture)
    : IClassFixture<ExecutionFormModulePostgresFixture>, IDisposable
{
    private const string Admin = "admin@site-time-zone.test";
    private const string Crc = "crc@site-time-zone.test";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    private readonly KernelCollectionScenario _scenario = new(fixture);
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    [Fact]
    public async Task SiteZoneSetThroughHttp_PersistsAuditsAndDrivesScheduleDates()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        fixture.Clock.Set(new DateTimeOffset(2026, 6, 10, 12, 0, 0, TimeSpan.Zero));

        var (tenant, code, study) = await NewTenantStudyAsync("T-TZS", ct);
        var institution = OrganizationId.New();
        await _scenario.Protocol.OkAsync(
            new RegisterOrganization(tenant, institution, $"INST-{Suffix()}", "Lakeside Hospital", OrganizationKind.SiteInstitution, KernelProtocolScenario.Key(), "Seed institution"),
            ct);
        await GrantAsync(tenant, Admin, ct,
            ("site.register", AuthorityScope.Tenant()),
            ("site.set_time_zone", AuthorityScope.Tenant()),
            ("participant.register", AuthorityScope.Tenant()),
            ("study_site.link", AuthorityScope.Study(study)),
            ("study_site.set_time_zone", AuthorityScope.Study(study)),
            ("participant.screen", AuthorityScope.Study(study)),
            ("study.export", AuthorityScope.Study(study)));

        using var admin = Client(code, Admin);
        var siteCode = $"SITE-{Suffix()}";

        // An unknown zone is refused before anything is registered.
        await ExpectProblemAsync(admin, HttpMethod.Post, "/api/v1/kernel/sites", "Register the Boston site", new
        {
            site_code = siteCode,
            name = "Boston site",
            country = "US",
            institution_ref = NodeRef.For(institution).ToString(),
            time_zone = "Mars/Phobos",
        }, HttpStatusCode.UnprocessableEntity, StudyErrors.TimeZoneInvalid.Code, ct);

        var site = await SendAsync<KernelSiteSummaryResponse>(admin, HttpMethod.Post, "/api/v1/kernel/sites", "Register the Boston site", new
        {
            site_code = siteCode,
            name = "Boston site",
            country = "US",
            institution_ref = NodeRef.For(institution).ToString(),
            time_zone = "America/New_York",
        }, HttpStatusCode.Created, ct);
        site.TimeZone.Should().Be("America/New_York");
        var siteId = SiteId.FromGuid(NodeRef.Parse(site.Ref).Id);

        var studySite = await SendAsync<KernelStudySiteSummaryResponse>(
            admin, HttpMethod.Post, $"/api/v1/kernel/studies/{NodeRef.For(study)}/sites", "Select the Boston site", new { site_ref = site.Ref },
            HttpStatusCode.Created, ct);
        studySite.TimeZone.Should().Be("America/New_York", "a study site without its own zone keeps its site's");
        var studySiteId = StudySiteId.FromGuid(studySite.StudySiteId);

        await using (var db = fixture.CreateContext(tenant))
        {
            (await db.Sites.AsNoTracking().SingleAsync(s => s.Id == siteId, ct)).TimeZone.Should().Be("America/New_York");
            (await db.StudySites.AsNoTracking().SingleAsync(s => s.Id == studySiteId, ct)).TimeZone.Should().BeNull();
        }

        // Screened at 2026-06-16T02:30Z, which is still June 15 in New York and already June 16 in Tokyo.
        var screenedAt = new DateTimeOffset(2026, 6, 16, 2, 30, 0, TimeSpan.Zero);
        fixture.Clock.Set(screenedAt);
        var enrollment = await SendAsync<KernelEnrollmentStateResponse>(admin, HttpMethod.Post, "/api/v1/kernel/enrollments/screen", "Screening visit", new
        {
            study_code = await StudyCodeAsync(tenant, study, ct),
            site_code = site.Code,
            subject_code = $"S-{Suffix()}"[..10].ToUpperInvariant(),
            screened_at = screenedAt.ToOffset(TimeSpan.FromHours(-4)),
            time_zone = "America/New_York",
        }, HttpStatusCode.Created, ct);

        await using (var db = fixture.CreateContext(tenant))
        {
            var stored = await db.Enrollments.AsNoTracking().SingleAsync(e => e.Id == EnrollmentId.FromGuid(enrollment.EnrollmentId), ct);
            stored.StatusSinceTimeZone.Should().Be("America/New_York");
            stored.StatusSinceOffsetMinutes.Should().Be(-240);
        }

        fixture.Clock.Set(new DateTimeOffset(2026, 6, 20, 22, 0, 0, TimeSpan.Zero));
        var schedulePath = $"/api/v1/kernel/enrollments/{NodeRef.For(EnrollmentId.FromGuid(enrollment.EnrollmentId))}/schedule";
        var newYork = await admin.GetFromJsonAsync<KernelEnrollmentScheduleResponse>(new Uri(schedulePath, UriKind.Relative), Json, ct);
        newYork!.ReferenceDate.Should().Be(new DateOnly(2026, 6, 15));
        newYork.AsOfDate.Should().Be(new DateOnly(2026, 6, 20));

        // A zone change needs a reason for change.
        await ExpectProblemAsync(admin, HttpMethod.Put, $"/api/v1/kernel/study-sites/{NodeRef.For(studySiteId)}/time-zone", null,
            new { time_zone = "Asia/Tokyo" }, HttpStatusCode.UnprocessableEntity, KernelErrors.ReasonForChangeRequired.Code, ct);
        await ExpectProblemAsync(admin, HttpMethod.Put, $"/api/v1/kernel/study-sites/{NodeRef.For(studySiteId)}/time-zone", "Study runs from the Tokyo office",
            new { time_zone = "Asia/Nowhere" }, HttpStatusCode.UnprocessableEntity, StudyErrors.TimeZoneInvalid.Code, ct);

        var tokyo = await SendAsync<KernelStudySiteTimeZoneResponse>(
            admin, HttpMethod.Put, $"/api/v1/kernel/study-sites/{NodeRef.For(studySiteId)}/time-zone", "Study runs from the Tokyo office",
            new { time_zone = "Asia/Tokyo" }, HttpStatusCode.OK, ct);
        tokyo.TimeZone.Should().Be("Asia/Tokyo");
        tokyo.EffectiveTimeZone.Should().Be("Asia/Tokyo");
        tokyo.Changed.Should().BeTrue();

        var again = await SendAsync<KernelStudySiteTimeZoneResponse>(
            admin, HttpMethod.Put, $"/api/v1/kernel/study-sites/{NodeRef.For(studySiteId)}/time-zone", "Study runs from the Tokyo office",
            new { time_zone = "Asia/Tokyo" }, HttpStatusCode.OK, ct);
        again.Changed.Should().BeFalse("setting the zone the study site already keeps changes nothing");

        var tokyoSchedule = await admin.GetFromJsonAsync<KernelEnrollmentScheduleResponse>(new Uri(schedulePath, UriKind.Relative), Json, ct);
        tokyoSchedule!.ReferenceDate.Should().Be(new DateOnly(2026, 6, 16), "the study site's own zone wins over its site's");
        tokyoSchedule.AsOfDate.Should().Be(new DateOnly(2026, 6, 21));

        // The site's own zone changes underneath, but the study site keeps its override until it is cleared. Each change
        // is a minute apart, so the events' recorded times give their order.
        fixture.Clock.Set(fixture.Clock.UtcNow.AddMinutes(1));
        var paris = await SendAsync<KernelSiteTimeZoneResponse>(
            admin, HttpMethod.Put, $"/api/v1/kernel/sites/{NodeRef.For(siteId)}/time-zone", "Site moved to the Paris campus",
            new { time_zone = "Europe/Paris" }, HttpStatusCode.OK, ct);
        paris.TimeZone.Should().Be("Europe/Paris");
        paris.Changed.Should().BeTrue();

        fixture.Clock.Set(fixture.Clock.UtcNow.AddMinutes(1));
        var cleared = await SendAsync<KernelStudySiteTimeZoneResponse>(
            admin, HttpMethod.Put, $"/api/v1/kernel/study-sites/{NodeRef.For(studySiteId)}/time-zone", "Study follows the site again",
            new { time_zone = (string?)null }, HttpStatusCode.OK, ct);
        cleared.TimeZone.Should().BeNull();
        cleared.EffectiveTimeZone.Should().Be("Europe/Paris");

        await using (var db = fixture.CreateContext(tenant))
        {
            (await db.Sites.AsNoTracking().SingleAsync(s => s.Id == siteId, ct)).TimeZone.Should().Be("Europe/Paris");
            (await db.StudySites.AsNoTracking().SingleAsync(s => s.Id == studySiteId, ct)).TimeZone.Should().BeNull();
            var events = await db.DomainEvents.AsNoTracking()
                .Where(e => e.TenantId == tenant && (e.Type == nameof(SiteTimeZoneChanged) || e.Type == nameof(StudySiteTimeZoneChanged)))
                .OrderBy(e => e.Recorded).Select(e => new { e.Type, e.ActorId }).ToListAsync(ct);
            events.Select(e => e.Type).Should().Equal(nameof(StudySiteTimeZoneChanged), nameof(SiteTimeZoneChanged), nameof(StudySiteTimeZoneChanged));
            events.Should().OnlyContain(e => e.ActorId.Contains(Admin));
        }
    }

    [Fact]
    public async Task EcrfFormOpenedAndSavedThroughHttp_RecordsTheStudySiteZoneWithFormTimeAndValues()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        fixture.Clock.Set(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero));

        var (tenant, code, study) = await NewTenantStudyAsync("T-TZF", ct);
        await _scenario.EffectiveVersionAsync(tenant, study, ct, requireDiastolic: false);

        // A site registered before zones existed: it has none until an administrator sets one through the API.
        var studySite = await _scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        var enrollment = await _scenario.Observations.ScreenAsync(tenant, studySite, ct);
        SiteId siteId;
        await using (var db = fixture.CreateContext(tenant))
        {
            siteId = await db.StudySites.AsNoTracking().Where(s => s.Id == studySite).Select(s => s.SiteId).SingleAsync(ct);
        }

        await GrantAsync(tenant, Admin, ct, ("site.set_time_zone", AuthorityScope.Tenant()));
        await GrantAsync(tenant, Crc, ct,
            ("collection.open", AuthorityScope.StudySite(studySite)),
            ("collection.record", AuthorityScope.StudySite(studySite)));

        using var admin = Client(code, Admin);
        using var crc = Client(code, Crc);

        await SendAsync<KernelSiteTimeZoneResponse>(
            admin, HttpMethod.Put, $"/api/v1/kernel/sites/{NodeRef.For(siteId)}/time-zone", "Site is in New York",
            new { time_zone = "America/New_York" }, HttpStatusCode.OK, ct);

        // A UTC form time is kept as the same instant, expressed at the site's offset with the site's zone.
        var collectedAt = new DateTimeOffset(2026, 7, 1, 14, 0, 0, TimeSpan.Zero);
        fixture.Clock.Set(collectedAt.AddHours(1));
        var form = await SendAsync<FormStateResponse>(crc, HttpMethod.Post, FormEndpoints.RoutePrefix, "Week 12 visit performed", new
        {
            enrollment_id = enrollment.Value,
            collection_spec_id = SpecId,
            planned_activity_id = VisitId,
            collected_at = collectedAt,
        }, HttpStatusCode.Created, ct);

        // A non-UTC time at another offset than the site's, with no zone of its own, is refused rather than guessed at.
        await ExpectProblemAsync(crc, HttpMethod.Post, FormEndpoints.RoutePrefix, "Week 12 visit performed", new
        {
            enrollment_id = enrollment.Value,
            collection_spec_id = SpecId,
            planned_activity_id = VisitId,
            collected_at = collectedAt.ToOffset(TimeSpan.FromHours(2)),
        }, HttpStatusCode.UnprocessableEntity, CollectionErrors.CollectedAtInvalid.Code, ct);

        // A time sent with its own zone keeps that zone.
        var parisForm = await SendAsync<FormStateResponse>(crc, HttpMethod.Post, FormEndpoints.RoutePrefix, "Visit performed at the Paris satellite", new
        {
            enrollment_id = enrollment.Value,
            collection_spec_id = SpecId,
            planned_activity_id = VisitId,
            collected_at = collectedAt.ToOffset(TimeSpan.FromHours(2)),
            collected_time_zone = "Europe/Paris",
        }, HttpStatusCode.Created, ct);

        // A page whose stated observation time disagrees with the form's zone is refused whole.
        var diastolicAt = new DateTimeOffset(2026, 7, 1, 13, 30, 0, TimeSpan.Zero);
        await ExpectProblemAsync(crc, HttpMethod.Put, $"{FormEndpoints.RoutePrefix}/{form.FormId:D}/values", SaveReason, new
        {
            values = new object[]
            {
                new { item_id = Systolic, value = new { type = "quantity", value = 120m, unit = "mm[Hg]" }, expected_revision = 0 },
                new { item_id = Diastolic, value = new { type = "quantity", value = 80m, unit = "mm[Hg]" }, expected_revision = 0, observed_at = diastolicAt.ToOffset(TimeSpan.FromHours(5)) },
            },
        }, HttpStatusCode.UnprocessableEntity, ObservationErrors.ObservedAtInvalid.Code, ct);

        await SendAsync<JsonElement>(crc, HttpMethod.Put, $"{FormEndpoints.RoutePrefix}/{form.FormId:D}/values", SaveReason, new
        {
            values = new object[]
            {
                new { item_id = Systolic, value = new { type = "quantity", value = 120m, unit = "mm[Hg]" }, expected_revision = 0 },
                new { item_id = Diastolic, value = new { type = "quantity", value = 80m, unit = "mm[Hg]" }, expected_revision = 0, observed_at = diastolicAt },
            },
        }, HttpStatusCode.OK, ct);

        // A value sent with its own zone keeps it (the per-value zone from #6558); one with no time takes the form's.
        var karachiAt = new DateTimeOffset(2026, 7, 1, 17, 15, 0, TimeSpan.FromHours(5));
        await SendAsync<JsonElement>(crc, HttpMethod.Put, $"{FormEndpoints.RoutePrefix}/{parisForm.FormId:D}/values", SaveReason, new
        {
            values = new object[]
            {
                new { item_id = Systolic, value = new { type = "quantity", value = 118m, unit = "mm[Hg]" }, expected_revision = 0, observed_at = karachiAt, observed_time_zone = "Asia/Karachi" },
                new { item_id = Diastolic, value = new { type = "quantity", value = 78m, unit = "mm[Hg]" }, expected_revision = 0 },
            },
        }, HttpStatusCode.OK, ct);

        await using (var db = fixture.CreateContext(tenant))
        {
            var instances = await db.CollectionInstances.AsNoTracking().Where(i => i.EnrollmentId == enrollment).ToListAsync(ct);
            var newYorkForm = instances.Single(i => i.Id == CollectionInstanceId.FromGuid(form.FormId));
            newYorkForm.CollectedAt.Should().Be(collectedAt);
            newYorkForm.CollectedAtTimeZone.Should().Be("America/New_York");
            newYorkForm.CollectedAtOffsetMinutes.Should().Be(-240);

            var parisInstance = instances.Single(i => i.Id == CollectionInstanceId.FromGuid(parisForm.FormId));
            parisInstance.CollectedAtTimeZone.Should().Be("Europe/Paris");
            parisInstance.CollectedAtOffsetMinutes.Should().Be(120);

            var observations = await db.Observations.AsNoTracking().Where(o => o.EnrollmentId == enrollment).ToListAsync(ct);
            observations.Should().HaveCount(4, "the refused page saved nothing");
            var newYorkValues = observations.Where(o => o.ObservedAtTimeZone == "America/New_York").ToList();
            newYorkValues.Should().HaveCount(2).And.OnlyContain(o => o.ObservedAtOffsetMinutes == -240);
            newYorkValues.Select(o => o.ObservedAt).Should().BeEquivalentTo([collectedAt, diastolicAt]);

            var karachi = observations.Single(o => o.ObservedAtTimeZone == "Asia/Karachi");
            karachi.ObservedAt.Should().Be(karachiAt);
            karachi.ObservedAtOffsetMinutes.Should().Be(300);
            var parisValue = observations.Single(o => o.ObservedAtTimeZone == "Europe/Paris");
            parisValue.ObservedAt.Should().Be(collectedAt);
            parisValue.ObservedAtOffsetMinutes.Should().Be(120);
        }

        // Forms are now recorded here, so the site's calendar is fixed: moving it would shift their site-local dates.
        await ExpectProblemAsync(admin, HttpMethod.Put, $"/api/v1/kernel/sites/{NodeRef.For(siteId)}/time-zone", "Site moved to Chicago",
            new { time_zone = "America/Chicago" }, HttpStatusCode.Conflict, StudyErrors.TimeZoneFixedByRecordedVisits.Code, ct);
        await using (var db = fixture.CreateContext(tenant))
        {
            (await db.Sites.AsNoTracking().SingleAsync(s => s.Id == siteId, ct)).TimeZone.Should().Be("America/New_York");
        }
    }

    [Fact]
    public async Task ZoneChangeAfterARecordedVisit_IsRefusedWhileOneBeforeAnyVisitStillWorks()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        fixture.Clock.Set(new DateTimeOffset(2026, 8, 3, 12, 0, 0, TimeSpan.Zero));

        var (tenant, code, study) = await NewTenantStudyAsync("T-TZV", ct);
        var visited = await _scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        var quiet = await _scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        var enrollment = await _scenario.Observations.ScreenAsync(tenant, visited, ct);
        await _scenario.Observations.ScreenAsync(tenant, quiet, ct);
        SiteId visitedSite;
        await using (var db = fixture.CreateContext(tenant))
        {
            visitedSite = await db.StudySites.AsNoTracking().Where(s => s.Id == visited).Select(s => s.SiteId).SingleAsync(ct);
        }

        await GrantAsync(tenant, Admin, ct,
            ("site.set_time_zone", AuthorityScope.Tenant()),
            ("study_site.set_time_zone", AuthorityScope.Study(study)));
        using var admin = Client(code, Admin);
        var siteZone = $"/api/v1/kernel/sites/{NodeRef.For(visitedSite)}/time-zone";
        var visitedZone = $"/api/v1/kernel/study-sites/{NodeRef.For(visited)}/time-zone";

        // Screening alone records no visit, so the zone can still be set and corrected.
        (await SendAsync<KernelSiteTimeZoneResponse>(admin, HttpMethod.Put, siteZone, "Site is in Chicago",
            new { time_zone = "America/Chicago" }, HttpStatusCode.OK, ct)).Changed.Should().BeTrue();

        // A visit recorded straight through the observation path, with no eCRF form, fixes the calendar too.
        await _scenario.Observations.RecordAsync(tenant, enrollment, KernelObservationScenario.Mmhg(121), ct);
        fixture.Clock.Set(fixture.Clock.UtcNow.AddMinutes(1));

        await ExpectProblemAsync(admin, HttpMethod.Put, siteZone, "Site moved to Denver",
            new { time_zone = "America/Denver" }, HttpStatusCode.Conflict, StudyErrors.TimeZoneFixedByRecordedVisits.Code, ct);
        await ExpectProblemAsync(admin, HttpMethod.Put, siteZone, "Clear the site's zone",
            new { time_zone = (string?)null }, HttpStatusCode.Conflict, StudyErrors.TimeZoneFixedByRecordedVisits.Code, ct);
        await ExpectProblemAsync(admin, HttpMethod.Put, visitedZone, "Study runs from Tokyo",
            new { time_zone = "Asia/Tokyo" }, HttpStatusCode.Conflict, StudyErrors.TimeZoneFixedByRecordedVisits.Code, ct);
        (await SendAsync<KernelSiteTimeZoneResponse>(admin, HttpMethod.Put, siteZone, "Site is in Chicago",
            new { time_zone = "America/Chicago" }, HttpStatusCode.OK, ct)).Changed.Should().BeFalse("restating the zone moves nothing");

        // A study site with no recorded visit can still take its own zone.
        var quietState = await SendAsync<KernelStudySiteTimeZoneResponse>(admin, HttpMethod.Put,
            $"/api/v1/kernel/study-sites/{NodeRef.For(quiet)}/time-zone", "Study runs from Tokyo",
            new { time_zone = "Asia/Tokyo" }, HttpStatusCode.OK, ct);
        quietState.EffectiveTimeZone.Should().Be("Asia/Tokyo");

        await using (var db = fixture.CreateContext(tenant))
        {
            (await db.Sites.AsNoTracking().SingleAsync(s => s.Id == visitedSite, ct)).TimeZone.Should().Be("America/Chicago");
            (await db.StudySites.AsNoTracking().SingleAsync(s => s.Id == visited, ct)).TimeZone.Should().BeNull();
            (await db.StudySites.AsNoTracking().SingleAsync(s => s.Id == quiet, ct)).TimeZone.Should().Be("Asia/Tokyo");
        }
    }

    private async Task<(TenantId Tenant, string Code, StudyId Study)> NewTenantStudyAsync(string prefix, CancellationToken ct)
    {
        var code = $"{prefix}-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.Protocol.OkAsync(
            new ProvisionTenant(tenant, code, "Site time zone host tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        var (_, study) = await _scenario.Protocol.NewStudyAsync(tenant, ct);
        return (tenant, code, study);
    }

    private async Task GrantAsync(TenantId tenant, string person, CancellationToken ct, params (string Capability, AuthorityScope Scope)[] grants)
    {
        foreach (var (capability, scope) in grants)
        {
            await _scenario.Protocol.OkAsync(
                new IssueGrant(tenant, GrantId.New(), Actor.Person(person), capability, null, scope, fixture.Clock.UtcNow, null, false,
                    KernelProtocolScenario.Key(), "Appointed to role"),
                ct);
        }
    }

    private async Task<string> StudyCodeAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(tenant);
        return await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.StudyCode).SingleAsync(ct);
    }

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8];

    private HttpClient Client(string tenantCode, string userId)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureTestServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IClock>(fixture.Clock));
                services.AddDeclaredKernelErrorsCheck();
            }));
        return _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
    }

    private static async Task<T> SendAsync<T>(
        HttpClient client, HttpMethod method, string path, string? reason, object? body, HttpStatusCode expected, CancellationToken ct)
    {
        using var response = await client.SendAsync(Request(method, path, reason, body), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(expected, text);
        return JsonSerializer.Deserialize<T>(text, Json)!;
    }

    private static async Task ExpectProblemAsync(
        HttpClient client, HttpMethod method, string path, string? reason, object? body, HttpStatusCode expected, string code, CancellationToken ct)
    {
        using var response = await client.SendAsync(Request(method, path, reason, body), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(expected, text);
        using var problem = JsonDocument.Parse(text);
        problem.RootElement.GetProperty("code").GetString().Should().Be(code, text);
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string? reason, object? body)
    {
        var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Add("Idempotency-Key", KernelProtocolScenario.Key());
        if (reason is not null)
        {
            request.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode(reason));
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }
}
