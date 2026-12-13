using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 integration tests for unambiguous clinical time (<c>CORE-NFR-713</c>, <c>PLAT-NFR-708</c>):
/// companion offset/IANA columns on Site, StudySite, Enrollment, EnrollmentStatusPeriod, Observation, and
/// ObservationRevision; site-local schedule date resolution precedence without <c>time_zone</c> query parameter;
/// and offset-preserving multi-format exports (CSV, Dataset-JSON, ODM v1.3.2 XML with <c>cadence:ObservedAt</c>,
/// and Casebook JSON/HTML/PDF) through the real kernel host.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelUnambiguousTimePostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private const string DataManager = "dm@unambiguous-time.test";
    private static readonly XNamespace OdmNs = "http://www.cdisc.org/ns/odm/v1.3";
    private static readonly XNamespace CadenceNs = "https://cadence.clinical/ns/kernel-export/v1";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose()
    {
        _host?.Dispose();
        if (fixture.ConnectionString is not null)
        {
            fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
        }
    }

    [Fact]
    public async Task CompanionOffsetAndTimeZoneColumns_RoundTripAcrossKernelPersistenceAndMultiFormatExports()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = TenantId.New();
        var tenantCode = $"T-TIME-{suffix}";
        await OkAsync(new ProvisionTenant(tenant, tenantCode, $"Time Tenant {suffix}", $"t-{suffix}", "Seed tenant"), ct);

        var sponsorId = OrganizationId.New();
        var instId = OrganizationId.New();
        var studyId = StudyId.New();
        var siteId = SiteId.New();
        var studySiteId = StudySiteId.New();
        var participantId = ParticipantId.New();
        var enrollmentId = EnrollmentId.New();
        var conceptId = ConceptId.New();
        var obsId = ObservationId.New();

        await OkAsync(new RegisterOrganization(tenant, sponsorId, $"SP-{suffix}", "Time Sponsor", OrganizationKind.Sponsor, $"sp-{suffix}", "Seed sponsor"), ct);
        await OkAsync(new RegisterOrganization(tenant, instId, $"IN-{suffix}", "Time Hospital", OrganizationKind.SiteInstitution, $"in-{suffix}", "Seed institution"), ct);
        await OkAsync(new RegisterStudy(tenant, studyId, sponsorId, $"ST-{suffix}", "Unambiguous Time Study", "Phase 2", $"st-{suffix}", "Seed study"), ct);

        // Invalid timezone on RegisterSite must be rejected by command handler.
        var badSiteReceipt = await fixture.Sender.SendAsync(
            new RegisterSite(tenant, siteId, instId, "SITE-BAD", "Bad TZ Site", "US", $"bad-site-{suffix}", "Invalid TZ test", TimeZone: "Mars/Phobos"),
            cancellationToken: ct);
        badSiteReceipt.IsSuccess.Should().BeFalse();
        badSiteReceipt.Error!.Code.Should().Be(StudyErrors.TimeZoneInvalid.Code);

        // Valid IANA timezone on RegisterSite & LinkSiteToStudy.
        await OkAsync(new RegisterSite(tenant, siteId, instId, "SITE-NY", "NYC Site", "US", $"site-{suffix}", "Register NYC clinical site", TimeZone: "America/New_York"), ct);
        await OkAsync(new LinkSiteToStudy(tenant, studySiteId, studyId, siteId, $"ss-{suffix}", "Link NYC site to study", TimeZone: "America/New_York"), ct);

        // Screen participant at 2026-06-15T22:30:00-04:00 (2026-06-16T02:30:00Z).
        var screenedAt = new DateTimeOffset(2026, 6, 15, 22, 30, 0, TimeSpan.FromHours(-4));
        fixture.Clock.Set(screenedAt.ToUniversalTime());
        await OkAsync(new RegisterParticipant(tenant, participantId, $"p-{suffix}", "Seed participant"), ct);
        await OkAsync(
            new ScreenParticipant(tenant, enrollmentId, participantId, studySiteId, SubjectCode.From($"SUBJ-{suffix}"), screenedAt, $"scr-{suffix}", "Screen subject", TimeZone: "America/New_York"),
            ct);

        var enrollment = await fixture.Enrollments.FindAsync(tenant, enrollmentId, ct);
        enrollment.Should().NotBeNull();
        enrollment!.StatusSinceOffsetMinutes.Should().Be(-240);
        enrollment.StatusSinceTimeZone.Should().Be("America/New_York");

        // Define concept and record observation with -04:00 offset & America/New_York timezone.
        var concept = await OkAsync(
            new DefineConcept(tenant, conceptId, ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Systolic BP", "Systolic blood pressure", $"def-{suffix}", "Seed concept"),
            ct);

        var observedAt = new DateTimeOffset(2026, 6, 16, 9, 15, 0, TimeSpan.FromHours(-4));
        var recordedAt = new DateTimeOffset(2026, 6, 16, 13, 30, 0, TimeSpan.Zero);
        fixture.Clock.Set(recordedAt);
        var obsState = await OkAsync(
            new RecordObservation(
                tenant,
                obsId,
                enrollmentId,
                concept,
                new QuantityValue(126m, "mm[Hg]"),
                observedAt,
                $"rec-{suffix}",
                "Initial vitals capture",
                ObservedAtTimeZone: "America/New_York"),
            ct);

        // Correct observation 30 minutes later to verify multi-revision ODM output.
        var correctedAt = new DateTimeOffset(2026, 6, 16, 14, 0, 0, TimeSpan.Zero);
        fixture.Clock.Set(correctedAt);
        await OkAsync(
            new CorrectObservation(
                tenant,
                obsId,
                enrollmentId,
                new QuantityValue(124m, "mm[Hg]"),
                obsState.Version,
                $"cor-{suffix}",
                "Verified against sphygmomanometer log"),
            ct);

        // Verify persisted PostgreSQL companion columns directly under RLS.
        await using (var db = fixture.CreateContext(tenant))
        {
            var persistedSite = await db.Sites.AsNoTracking().SingleAsync(s => s.Id == siteId, ct);
            persistedSite.TimeZone.Should().Be("America/New_York");

            var persistedStudySite = await db.StudySites.AsNoTracking().SingleAsync(s => s.Id == studySiteId, ct);
            persistedStudySite.TimeZone.Should().Be("America/New_York");

            var persistedObs = await db.Observations.AsNoTracking().Include(o => o.Revisions).SingleAsync(o => o.Id == obsId, ct);
            persistedObs.ObservedAtOffsetMinutes.Should().Be(-240);
            persistedObs.ObservedAtTimeZone.Should().Be("America/New_York");
            persistedObs.Revisions.Should().HaveCount(2);
            persistedObs.Revisions.OrderBy(r => r.Number).Select(r => r.RecordedAtOffsetMinutes).Should().Equal((short?)0, (short?)0);
        }

        // Issue export grants and exercise the real Kernel HTTP host for CSV, Dataset-JSON, ODM XML, and Casebook JSON/HTML/PDF.
        foreach (var cap in new[] { "study.export", "enrollment.export", "observation.verify" })
        {
            await OkAsync(
                new IssueGrant(tenant, GrantId.New(), Actor.Person(DataManager), cap, null, AuthorityScope.Study(studyId), correctedAt.ToUniversalTime(), null, false, $"gr-{cap}-{suffix}", "Issue study export test grant"),
                ct);
        }

        fixture.Clock.Set(correctedAt.ToUniversalTime().AddMinutes(5));
        using var dm = Client(tenantCode, DataManager);
        var studyRef = NodeRef.For(studyId).ToString();
        var enrollmentRef = NodeRef.For(enrollmentId).ToString();

        // 1. CSV export preserves -04:00 observed_at and UTC recorded_at offsets.
        var csv = await GetTextAsync(dm, $"studies/{studyRef}/exports?format=csv&lock_filter=all", ct);
        csv.Should().Contain("2026-06-16T09:15:00.0000000-04:00");
        csv.Should().Contain("2026-06-16T14:00:00.0000000+00:00");

        // 2. Dataset-JSON export preserves -04:00 observed_at and UTC recorded_at offsets.
        var dsJson = await GetTextAsync(dm, $"studies/{studyRef}/exports?format=dataset_json&lock_filter=all", ct);
        using (var dsDoc = JsonDocument.Parse(dsJson))
        {
            var row = dsDoc.RootElement.GetProperty("itemGroupData").GetProperty("IG.unscheduled").GetProperty("rows")[0];
            row[12].GetString().Should().Be("2026-06-16T09:15:00.0000000-04:00");
            row[22].GetString().Should().Be("2026-06-16T14:00:00.0000000+00:00");
        }

        // 3. ODM v1.3.2 XML emits cadence:ObservedAt + cadence:ObservedAtTimeZone alongside AuditRecord/DateTimeStamp and Revision/@RecordedAt.
        var odmXml = await GetTextAsync(dm, $"studies/{studyRef}/exports?format=odm_xml&lock_filter=all", ct);
        var odmDoc = XDocument.Parse(odmXml);
        var itemData = odmDoc.Descendants(OdmNs + "ItemData").Single();
        itemData.Attribute(CadenceNs + "ObservedAt")?.Value.Should().Be("2026-06-16T09:15:00.0000000-04:00");
        itemData.Attribute(CadenceNs + "ObservedAtTimeZone")?.Value.Should().Be("America/New_York");
        itemData.Descendants(OdmNs + "DateTimeStamp").Single().Value.Should().Be("2026-06-16T14:00:00.0000000+00:00");
        var revRecordedAts = itemData.Descendants(CadenceNs + "Revision").Select(e => e.Attribute("RecordedAt")?.Value).ToList();
        revRecordedAts.Should().Equal("2026-06-16T13:30:00.0000000+00:00", "2026-06-16T14:00:00.0000000+00:00");

        // 4. Casebook JSON, HTML, and PDF all preserve source offsets & site/observation timezone metadata.
        var cbJson = await GetTextAsync(dm, $"enrollments/{enrollmentRef}/casebook?format=json", ct);
        using (var cbDoc = JsonDocument.Parse(cbJson))
        {
            cbDoc.RootElement.GetProperty("site_time_zone").GetString().Should().Be("America/New_York");
            var firstObs = cbDoc.RootElement.GetProperty("observations")[0];
            firstObs.GetProperty("observed_at").GetString().Should().StartWith("2026-06-16T09:15:00").And.EndWith("-04:00");
            firstObs.GetProperty("observed_at_time_zone").GetString().Should().Be("America/New_York");
            firstObs.GetProperty("revisions")[1].GetProperty("recorded_at").GetString().Should().StartWith("2026-06-16T14:00:00").And.EndWith("+00:00");
        }

        var cbHtml = await GetTextAsync(dm, $"enrollments/{enrollmentRef}/casebook?format=html", ct);
        cbHtml.Should().Contain("SITE-NY (America/New_York)");
        cbHtml.Should().Contain("2026-06-16T09:15:00.0000000-04:00");
        cbHtml.Should().Contain("2026-06-16T14:00:00.0000000+00:00");

        using var pdfRes = await dm.GetAsync(new Uri($"/api/v1/kernel/enrollments/{enrollmentRef}/casebook?format=pdf", UriKind.Relative), ct);
        pdfRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var cbPdf = Encoding.Latin1.GetString(await pdfRes.Content.ReadAsByteArrayAsync(ct));
        cbPdf.Should().StartWith("%PDF-1.7");
        cbPdf.Should().Contain("America/New_York");
        cbPdf.Should().Contain("2026-06-16T09:15:00.0000000-04:00");
    }

    [Fact]
    public async Task EnrollmentSchedule_ResolvesSiteLocalDatesWithoutTimeZoneQueryParam_FollowingStrictPrecedence()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = TenantId.New();
        var tenantCode = $"T-SCH-{suffix}";
        await OkAsync(new ProvisionTenant(tenant, tenantCode, $"Schedule Tenant {suffix}", $"ts-{suffix}", "Seed tenant"), ct);

        var sponsorId = OrganizationId.New();
        var instId = OrganizationId.New();
        var studyId = StudyId.New();
        var tokyoSiteId = SiteId.New();
        var tokyoStudySiteId = StudySiteId.New();
        var offsetOnlySiteId = SiteId.New();
        var offsetOnlyStudySiteId = StudySiteId.New();

        await OkAsync(new RegisterOrganization(tenant, sponsorId, $"SP-{suffix}", "Schedule Sponsor", OrganizationKind.Sponsor, $"sp-{suffix}", "Seed sponsor"), ct);
        await OkAsync(new RegisterOrganization(tenant, instId, $"IN-{suffix}", "Schedule Hospital", OrganizationKind.SiteInstitution, $"in-{suffix}", "Seed institution"), ct);
        await OkAsync(new RegisterStudy(tenant, studyId, sponsorId, $"ST-{suffix}", "Schedule TZ Study", "Phase 3", $"st-{suffix}", "Seed study"), ct);

        // Site 1: persisted IANA timezone Asia/Tokyo (+09:00).
        await OkAsync(new RegisterSite(tenant, tokyoSiteId, instId, "SITE-TYO", "Tokyo Site", "JP", $"tyo-{suffix}", "Seed Tokyo site", TimeZone: "Asia/Tokyo"), ct);
        await OkAsync(new LinkSiteToStudy(tenant, tokyoStudySiteId, studyId, tokyoSiteId, $"ltyo-{suffix}", "Link Tokyo site"), ct);

        // Site 2: no persisted IANA timezone, relies on preserved StatusSinceOffsetMinutes (-07:00).
        await OkAsync(new RegisterSite(tenant, offsetOnlySiteId, instId, "SITE-NOZ", "No-Zone Site", "US", $"noz-{suffix}", "Seed no-zone site"), ct);
        await OkAsync(new LinkSiteToStudy(tenant, offsetOnlyStudySiteId, studyId, offsetOnlySiteId, $"lnoz-{suffix}", "Link no-zone site"), ct);

        // Same UTC instant: 2026-06-15T20:00:00Z -> 2026-06-16 05:00 in Asia/Tokyo (+09:00), 2026-06-15 13:00 in -07:00!
        var anchorUtc = new DateTimeOffset(2026, 6, 15, 20, 0, 0, TimeSpan.Zero);
        fixture.Clock.Set(anchorUtc);

        var p1 = ParticipantId.New();
        var e1 = EnrollmentId.New();
        await OkAsync(new RegisterParticipant(tenant, p1, $"rp1-{suffix}", "Register Tokyo participant"), ct);
        await OkAsync(new ScreenParticipant(tenant, e1, p1, tokyoStudySiteId, SubjectCode.From($"TYO-{suffix}"), anchorUtc, $"se1-{suffix}", "Screen Tokyo participant"), ct);

        var p2 = ParticipantId.New();
        var e2 = EnrollmentId.New();
        await OkAsync(new RegisterParticipant(tenant, p2, $"rp2-{suffix}", "Register offset-only participant"), ct);
        var anchorMinus7 = anchorUtc.ToOffset(TimeSpan.FromHours(-7));
        await OkAsync(new ScreenParticipant(tenant, e2, p2, offsetOnlyStudySiteId, SubjectCode.From($"NOZ-{suffix}"), anchorMinus7, $"se2-{suffix}", "Screen offset-only participant"), ct);

        // Grant read access over the study.
        await OkAsync(
            new IssueGrant(tenant, GrantId.New(), Actor.Person(DataManager), "study.export", null, AuthorityScope.Study(studyId), anchorUtc, null, false, $"gr-{suffix}", "Issue schedule read grant"),
            ct);

        // Advance clock to 2026-06-20T22:00:00Z (2026-06-21 in Asia/Tokyo, 2026-06-20 in -07:00 and America/Los_Angeles).
        fixture.Clock.Set(new DateTimeOffset(2026, 6, 20, 22, 0, 0, TimeSpan.Zero));

        using var dm = Client(tenantCode, DataManager);

        // 1. Without time_zone query param, Tokyo enrollment resolves from persisted Site.TimeZone ("Asia/Tokyo").
        var tyo = await dm.GetFromJsonAsync<KernelEnrollmentScheduleResponse>(
            new Uri($"/api/v1/kernel/enrollments/{NodeRef.For(e1)}/schedule", UriKind.Relative), Json, ct);
        tyo.Should().NotBeNull();
        tyo!.ReferenceDate.Should().Be(new DateOnly(2026, 6, 16));
        tyo.AsOfDate.Should().Be(new DateOnly(2026, 6, 21));

        // 2. Explicit time_zone query param overrides persisted Site.TimeZone ("America/Los_Angeles" -> June 15 / June 20).
        var overridden = await dm.GetFromJsonAsync<KernelEnrollmentScheduleResponse>(
            new Uri($"/api/v1/kernel/enrollments/{NodeRef.For(e1)}/schedule?time_zone=America/Los_Angeles", UriKind.Relative), Json, ct);
        overridden.Should().NotBeNull();
        overridden!.ReferenceDate.Should().Be(new DateOnly(2026, 6, 15));
        overridden.AsOfDate.Should().Be(new DateOnly(2026, 6, 20));

        // 3. Site without persisted IANA timezone falls back to preserved StatusSinceOffsetMinutes (-07:00 -> June 15 / June 20).
        var noz = await dm.GetFromJsonAsync<KernelEnrollmentScheduleResponse>(
            new Uri($"/api/v1/kernel/enrollments/{NodeRef.For(e2)}/schedule", UriKind.Relative), Json, ct);
        noz.Should().NotBeNull();
        noz!.ReferenceDate.Should().Be(new DateOnly(2026, 6, 15));
        noz.AsOfDate.Should().Be(new DateOnly(2026, 6, 20));
    }

    private async Task<T> OkAsync<T>(ICommand<T> command, CancellationToken ct)
    {
        var result = await fixture.Sender.SendAsync(command, cancellationToken: ct);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        return result.Value!;
    }

    private static async Task<string> GetTextAsync(HttpClient client, string relativePath, CancellationToken ct)
    {
        using var response = await client.GetAsync(new Uri($"/api/v1/kernel/{relativePath}", UriKind.Relative), ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return body;
    }

    private HttpClient Client(string tenantCode, string userId)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureTestServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IClock>(fixture.Clock));
                services.Replace(ServiceDescriptor.Singleton(TestSecurityContext.TestLockCertificateSigner));
                services.Replace(ServiceDescriptor.Singleton<ILockCertificateSigner>(TestSecurityContext.TestLockCertificateSigner));
            }));
        return _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
    }
}
