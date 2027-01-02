using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Clinical;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Clinical;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.References;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 + Kernel HTTP Host integration tests proving encounter subject alignment
/// (<c>K.Observation.EncounterSubjectMismatch</c>), cross-enrollment parent group isolation
/// (<c>K.Observation.GroupParentEnrollmentMismatch</c>), and unbounded SQL-backed encounter paging beyond 500 rows.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelObservationHierarchyGuardrailPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private const string Crc = "crc@obs-guardrail.test";
    private const string Stranger = "stranger@obs-guardrail.test";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    private readonly KernelProtocolScenario _scenario = new(fixture);
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    [Fact(DisplayName = "EncounterSubjectMismatch_RefusesSingleAndGroupCommands_WithoutPersistingRows")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task EncounterSubjectMismatchRefusesSingleAndGroupCommandsWithoutPersistingRows()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var world = await SeedTwoEnrollmentsAsync(ct);
        using var crc = Client(world.Code, Crc);

        var occurredAt = Tick().AddHours(-2);
        var encounterB = ClinicalEncounter.Record(
            EncounterId.New(),
            world.Tenant,
            world.ParticipantB,
            "VITALS_CHECK",
            occurredAt,
            Tick()).Value!;
        await fixture.SeedAsync(encounterB);

        var encounterBRef = NodeRef.For(encounterB.Id).ToString();
        var enrollmentARef = NodeRef.For(world.EnrollmentA).ToString();

        // 1. Single RecordObservation with participant B's encounter against participant A's enrollment -> 422 and 0 rows.
        var singleObsId = ObservationId.New();
        (await ProblemAsync(
            crc,
            "observations",
            "Attempt single observation with mismatched encounter subject",
            new
            {
                observation_id = singleObsId.Value,
                enrollment_ref = enrollmentARef,
                concept = $"{ConceptId.New()}@1",
                value = Systolic(126),
                observed_at = occurredAt.AddMinutes(5),
                encounter_ref = encounterBRef,
            },
            ct)).Should().Be(((HttpStatusCode)422, ObservationErrors.EncounterSubjectMismatch.Code));

        // 2. Group RecordObservationGroup with participant B's encounter against participant A's enrollment -> 422 and 0 rows.
        var groupObsId = ObservationId.New();
        var memberObsId = ObservationId.New();
        (await ProblemAsync(
            crc,
            "observations/groups",
            "Attempt group observation with mismatched encounter subject",
            new
            {
                group_observation_id = groupObsId.Value,
                enrollment_ref = enrollmentARef,
                concept = $"{ConceptId.New()}@1",
                observed_at = occurredAt.AddMinutes(5),
                encounter_ref = encounterBRef,
                members = new object[]
                {
                    new
                    {
                        observation_id = memberObsId.Value,
                        concept = $"{ConceptId.New()}@1",
                        value = Systolic(126),
                    },
                },
            },
            ct)).Should().Be(((HttpStatusCode)422, ObservationErrors.EncounterSubjectMismatch.Code));

        await using var db = fixture.CreateContext(world.Tenant);
        (await db.Observations.AsNoTracking()
            .AnyAsync(o => o.Id == singleObsId || o.Id == groupObsId || o.Id == memberObsId, ct))
            .Should().BeFalse("mismatched encounter subject must refuse and persist zero rows");
    }

    [Fact(DisplayName = "CrossEnrollmentParentGroup_RefusesSingleAndGroupMemberOverride_WithoutPersistingRows")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task CrossEnrollmentParentGroupRefusesSingleAndGroupMemberOverrideWithoutPersistingRows()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var world = await SeedTwoEnrollmentsAsync(ct);
        using var crc = Client(world.Code, Crc);

        var observedAt = Tick().AddHours(-1);
        var groupBId = ObservationId.New();
        await SendAsync<KernelObservationGroupStateResponse>(
            crc,
            HttpMethod.Post,
            "observations/groups",
            "Recorded group for enrollment B",
            new
            {
                group_observation_id = groupBId.Value,
                enrollment_ref = NodeRef.For(world.EnrollmentB).ToString(),
                concept = $"{ConceptId.New()}@1",
                observed_at = observedAt,
                members = new object[]
                {
                    new
                    {
                        observation_id = ObservationId.New().Value,
                        concept = $"{ConceptId.New()}@1",
                        value = Systolic(118),
                    },
                },
            },
            HttpStatusCode.Created,
            ct);

        var groupBRef = NodeRef.For(groupBId).ToString();
        var enrollmentARef = NodeRef.For(world.EnrollmentA).ToString();

        // 1. RecordObservation under enrollment A with parent_group_ref pointing to enrollment B's group -> 422 and 0 rows.
        var singleObsId = ObservationId.New();
        (await ProblemAsync(
            crc,
            "observations",
            "Attempt single observation under another enrollment's group",
            new
            {
                observation_id = singleObsId.Value,
                enrollment_ref = enrollmentARef,
                concept = $"{ConceptId.New()}@1",
                value = Systolic(122),
                observed_at = observedAt.AddMinutes(1),
                parent_group_ref = groupBRef,
            },
            ct)).Should().Be(((HttpStatusCode)422, ObservationErrors.GroupParentEnrollmentMismatch.Code));

        // 2. RecordObservationGroup under enrollment A with a member parent_group_ref override pointing to enrollment B's group -> 422 and 0 rows.
        var groupAId = ObservationId.New();
        var memberAId = ObservationId.New();
        (await ProblemAsync(
            crc,
            "observations/groups",
            "Attempt group with member override under another enrollment's group",
            new
            {
                group_observation_id = groupAId.Value,
                enrollment_ref = enrollmentARef,
                concept = $"{ConceptId.New()}@1",
                observed_at = observedAt.AddMinutes(2),
                members = new object[]
                {
                    new
                    {
                        observation_id = memberAId.Value,
                        concept = $"{ConceptId.New()}@1",
                        value = Systolic(124),
                        parent_group_ref = groupBRef,
                    },
                },
            },
            ct)).Should().Be(((HttpStatusCode)422, ObservationErrors.GroupParentEnrollmentMismatch.Code));

        await using var db = fixture.CreateContext(world.Tenant);
        (await db.Observations.AsNoTracking()
            .AnyAsync(o => o.Id == singleObsId || o.Id == groupAId || o.Id == memberAId, ct))
            .Should().BeFalse("cross-enrollment parent group attempts must refuse and persist zero rows");
    }

    [Fact(DisplayName = "EncounterObservationsPaging_SeedsOver500Rows_AndPagesToEndAccurately")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task EncounterObservationsPagingSeedsOver500RowsAndPagesToEndAccurately()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var world = await SeedTwoEnrollmentsAsync(ct);
        using var crc = Client(world.Code, Crc);
        using var stranger = Client(world.Code, Stranger);

        const int totalSeeded = 505;
        var baseTime = Tick().AddHours(-12);
        var encounter = ClinicalEncounter.Record(
            EncounterId.New(),
            world.Tenant,
            world.ParticipantA,
            "DEVICE_CONTINUOUS",
            baseTime,
            Tick()).Value!;
        await fixture.SeedAsync(encounter);

        var concept = new ConceptRef(ConceptId.New(), 1);
        var seededObservations = new object[totalSeeded];
        for (int i = 0; i < totalSeeded; i++)
        {
            seededObservations[i] = Observation.Record(
                ObservationId.New(),
                world.Tenant,
                world.EnrollmentA,
                world.ParticipantA,
                world.Study,
                concept,
                new QuantityValue(100m + (i % 50), "mm[Hg]"),
                baseTime.AddSeconds(i),
                "Device telemetry reading",
                Crc,
                baseTime.AddSeconds(i),
                encounterId: encounter.Id).Value!;
        }

        await fixture.SeedAsync(seededObservations);

        var encounterRef = NodeRef.For(encounter.Id).ToString();
        var collectedRefs = new HashSet<string>(StringComparer.Ordinal);
        int skip = 0;
        const int pageSize = 200;

        while (true)
        {
            var page = await SendAsync<KernelEncounterObservationsResponse>(
                crc,
                HttpMethod.Get,
                $"encounters/{encounterRef}/observations?skip={skip}&take={pageSize}",
                null,
                null,
                HttpStatusCode.OK,
                ct);
            page.TotalCount.Should().Be(totalSeeded);
            if (page.Items.Count == 0)
            {
                break;
            }

            foreach (var item in page.Items)
            {
                item.Ref.Should().NotBeNull();
                collectedRefs.Add(item.Ref!).Should().BeTrue("pages must not duplicate observations");
            }

            skip += page.Items.Count;
        }

        collectedRefs.Should().HaveCount(totalSeeded);

        // Unauthorized caller fails closed with 404 even when skip is past the end of the encounter.
        using var deniedPastEnd = await stranger.GetAsync(
            new Uri($"/api/v1/kernel/encounters/{encounterRef}/observations?skip=600&take=50", UriKind.Relative), ct);
        deniedPastEnd.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static object Systolic(decimal value) => new { type = "quantity", value, unit = "mm[Hg]" };

    private async Task<(string Code, TenantId Tenant, StudyId Study, EnrollmentId EnrollmentA, ParticipantId ParticipantA, EnrollmentId EnrollmentB, ParticipantId ParticipantB)> SeedTwoEnrollmentsAsync(CancellationToken ct)
    {
        var code = $"T-GRD-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(new ProvisionTenant(tenant, code, "Observation guardrail tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        StudySiteId studySite;
        await using (var db = fixture.CreateContext(tenant))
        {
            var sponsor = await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.SponsorId).SingleAsync(ct);
            var suffix = Guid.NewGuid().ToString("N")[..10];
            var site = new Site(SiteId.New(), tenant, sponsor, $"SITE-{suffix}", "Guardrail Hospital", "US", KernelPostgresFixture.ActorId, "Seeded for test");
            var link = new StudySite(StudySiteId.New(), tenant, study, site.Id, "Selected", KernelPostgresFixture.ActorId, "Seeded for test");
            await fixture.SeedAsync(site, link);
            studySite = link.Id;
        }

        var participantA = await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), KernelProtocolScenario.Key(), "Participant A consented"), ct);
        SubjectCode.TryFrom("GRD-001", out var subjectA);
        var enrollmentA = await _scenario.OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participantA, studySite, subjectA, Tick(), KernelProtocolScenario.Key(), "Screening A"), ct);

        var participantB = await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), KernelProtocolScenario.Key(), "Participant B consented"), ct);
        SubjectCode.TryFrom("GRD-002", out var subjectB);
        var enrollmentB = await _scenario.OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participantB, studySite, subjectB, Tick(), KernelProtocolScenario.Key(), "Screening B"), ct);

        foreach (var capability in new[] { "observation.record", "observation.correct" })
        {
            await _scenario.OkAsync(
                new IssueGrant(tenant, GrantId.New(), Actor.Person(Crc), capability, null, AuthorityScope.StudySite(studySite), Tick(), null, false,
                    KernelProtocolScenario.Key(), "Appointed CRC"),
                ct);
        }

        Tick();
        return (code, tenant, study, enrollmentA.EnrollmentId, participantA, enrollmentB.EnrollmentId, participantB);
    }

    private HttpClient Client(string tenantCode, string userId)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureTestServices(services => services.AddDeclaredKernelErrorsCheck()));
        return _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
    }

    private static async Task<T> SendAsync<T>(
        HttpClient client, HttpMethod method, string path, string? reason, object? body, HttpStatusCode? expected, CancellationToken ct)
    {
        using var response = await client.SendAsync(Request(method, path, reason, body), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(expected ?? HttpStatusCode.OK, text);
        return JsonSerializer.Deserialize<T>(text, Json)!;
    }

    private static async Task<(HttpStatusCode Status, string? Code)> ProblemAsync(
        HttpClient client, string path, string? reason, object body, CancellationToken ct)
    {
        using var response = await client.SendAsync(Request(HttpMethod.Post, path, reason, body), ct);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return (response.StatusCode, problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null);
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string? reason, object? body)
    {
        var request = new HttpRequestMessage(method, new Uri($"/api/v1/kernel/{path}", UriKind.Relative));
        request.Headers.Add(KernelObservationEndpoints.IdempotencyKeyHeader, KernelProtocolScenario.Key());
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

    private DateTimeOffset Tick() => fixture.Clock.Advance(TimeSpan.FromSeconds(1));
}
