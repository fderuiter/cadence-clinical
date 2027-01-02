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
using Cadence.Kernel.Time;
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
/// Live PostgreSQL 18 + Kernel HTTP Host integration tests proving <c>WORK-FEAT-755</c> (recursive observation groups
/// and atomic cycle rejection), <c>WORK-FEAT-756</c> (persisted <see cref="ClinicalEncounter"/> under forced Tenant RLS,
/// authoritative subject derivation with audit reconciliation, and encounter-linked observation retrieval), and
/// <c>WORK-FEAT-758</c> (version-anchored predecessor-only revision history and fail-closed authorization).
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelObservationHierarchyHostPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private const string Crc = "crc@obs-hierarchy.test";
    private const string Monitor = "cra@obs-hierarchy.test";
    private const string Stranger = "stranger@obs-hierarchy.test";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    private readonly KernelProtocolScenario _scenario = new(fixture);
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    [Fact(DisplayName = "WorkFeat755_ObservationGroup_CreatesNestedHierarchy_RejectsCyclesAtomically_AndEnforcesRecordCapability")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task WorkFeat755ObservationGroupCreatesNestedHierarchyRejectsCyclesAtomicallyAndEnforcesRecordCapability()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, enrollment, _) = await SeedAsync(ct);
        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);

        var observedAt = new DateTimeOffset(2025, 12, 31, 18, 30, 0, TimeSpan.FromHours(-5));
        var panelId = ObservationId.New();
        var bpSubGroupId = ObservationId.New();
        var systolicId = ObservationId.New();
        var diastolicId = ObservationId.New();

        // 1. Authorized coordinator creates a valueless parent panel containing a nested sub-group and typed scalar members.
        var created = await SendAsync<KernelObservationGroupStateResponse>(
            crc,
            HttpMethod.Post,
            "observations/groups",
            "Recorded vital signs panel",
            new
            {
                group_observation_id = panelId.Value,
                enrollment_ref = NodeRef.For(enrollment).ToString(),
                concept = $"{ConceptId.New()}@1",
                observed_at = observedAt,
                observed_time_zone = "America/New_York",
                members = new object[]
                {
                    new
                    {
                        observation_id = bpSubGroupId.Value,
                        concept = $"{ConceptId.New()}@1",
                        is_group = true,
                        members = new object[]
                        {
                            new
                            {
                                observation_id = systolicId.Value,
                                concept = $"{ConceptId.New()}@1",
                                value = Systolic(124),
                            },
                            new
                            {
                                observation_id = diastolicId.Value,
                                concept = $"{ConceptId.New()}@1",
                                value = Systolic(78),
                            },
                        },
                    },
                },
            },
            HttpStatusCode.Created,
            ct);

        created.Group.IsGroup.Should().BeTrue();
        created.Group.Value.Should().Be(new MissingValue(NullFlavor.NotApplicable));
        created.Members.Should().HaveCount(3);
        created.Members.Single(m => NodeRef.Parse(m.Ref).Id == bpSubGroupId.Value).IsGroup.Should().BeTrue();
        created.Members.Single(m => NodeRef.Parse(m.Ref).Id == systolicId.Value).ParentGroupRef
            .Should().Be(NodeRef.For(bpSubGroupId).ToString());

        // GET /observations/{panelRef}/members returns the full recursive hierarchy with depths 1 and 2.
        var panelRef = NodeRef.For(panelId).ToString();
        var members = await SendAsync<KernelObservationGroupMembersResponse>(
            crc,
            HttpMethod.Get,
            $"observations/{panelRef}/members",
            null,
            null,
            HttpStatusCode.OK,
            ct);
        members.GroupRef.Should().Be(panelRef);
        members.Members.Should().HaveCount(3);
        members.Members.Single(m => m.Ref == NodeRef.For(bpSubGroupId).ToString()).Depth.Should().Be(1);
        members.Members.Single(m => m.Ref == NodeRef.For(systolicId).ToString()).Depth.Should().Be(2);
        members.Members.Single(m => m.Ref == NodeRef.For(diastolicId).ToString()).Depth.Should().Be(2);

        // 2. Boundary: cycle in submitted payload (member references itself as parent) is rejected with 422 and commits 0 rows.
        var cyclicGroupId = ObservationId.New();
        var cyclicMemberId = ObservationId.New();
        (await ProblemAsync(
            crc,
            "observations/groups",
            "Attempt cyclic observation group",
            new
            {
                group_observation_id = cyclicGroupId.Value,
                enrollment_ref = NodeRef.For(enrollment).ToString(),
                concept = $"{ConceptId.New()}@1",
                observed_at = observedAt,
                members = new object[]
                {
                    new
                    {
                        observation_id = cyclicMemberId.Value,
                        concept = $"{ConceptId.New()}@1",
                        value = Systolic(110),
                        parent_group_ref = NodeRef.For(cyclicMemberId).ToString(),
                    },
                },
            },
            ct)).Should().Be(((HttpStatusCode)422, ObservationErrors.GroupCycleDetected.Code));

        // 2b. Boundary: persisted-ancestor cycle (attempting to create a group with group_observation_id == panelId under its descendant bpSubGroupId).
        (await ProblemAsync(
            crc,
            "observations/groups",
            "Attempt persisted ancestor cycle",
            new
            {
                group_observation_id = panelId.Value,
                enrollment_ref = NodeRef.For(enrollment).ToString(),
                concept = $"{ConceptId.New()}@1",
                observed_at = observedAt,
                parent_group_ref = NodeRef.For(bpSubGroupId).ToString(),
                members = new object[]
                {
                    new
                    {
                        observation_id = ObservationId.New().Value,
                        concept = $"{ConceptId.New()}@1",
                        value = Systolic(115),
                    },
                },
            },
            ct)).Should().Be(((HttpStatusCode)422, ObservationErrors.GroupCycleDetected.Code));

        await using (var db = fixture.CreateContext(tenant))
        {
            (await db.Observations.AsNoTracking().AnyAsync(o => o.Id == cyclicGroupId || o.Id == cyclicMemberId, ct))
                .Should().BeFalse("rejected cyclic group must not persist any rows");
        }

        // 3. Missing grant: monitor lacks observation.record -> 403 and no group persisted.
        var deniedGroupId = ObservationId.New();
        (await ProblemAsync(
            monitor,
            "observations/groups",
            "Monitor attempted group creation",
            new
            {
                group_observation_id = deniedGroupId.Value,
                enrollment_ref = NodeRef.For(enrollment).ToString(),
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
            ct)).Should().Be((HttpStatusCode.Forbidden, KernelErrors.AuthorizationDenied.Code));

        await using (var db = fixture.CreateContext(tenant))
        {
            (await db.Observations.AsNoTracking().AnyAsync(o => o.Id == deniedGroupId, ct)).Should().BeFalse();
        }
    }

    [Fact(DisplayName = "WorkFeat756_PersistedEncounter_EnforcesRls_ReconcilesConflictingSubject_AndListsObservationsFailClosed")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task WorkFeat756PersistedEncounterEnforcesRlsReconcilesConflictingSubjectAndListsObservationsFailClosed()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, enrollment, participant) = await SeedAsync(ct);
        var (_, otherTenant, _, _) = await SeedAsync(ct);
        using var crc = Client(code, Crc);
        using var stranger = Client(code, Stranger);

        var occurredAt = Tick().AddHours(-2);
        var visit = ClinicalVisit.Create(
            VisitId.New(),
            tenant,
            participant,
            occurredAt.AddHours(-1),
            occurredAt.AddHours(2)).Value!;
        var encounter = ClinicalEncounter.Record(
            EncounterId.New(),
            tenant,
            participant,
            "VITALS_CHECK",
            occurredAt,
            Tick(),
            visit).Value!;
        encounter.AddParticipation(ParticipationId.New(), Crc, "ATTENDING");
        await fixture.SeedAsync(visit, encounter);

        // 1. Forced Tenant RLS check: another tenant's DbContext cannot read the persisted visit or encounter.
        await using (var otherDb = fixture.CreateContext(otherTenant))
        {
            (await otherDb.ClinicalVisits.AsNoTracking().AnyAsync(v => v.Id == visit.Id, ct)).Should().BeFalse();
            (await otherDb.ClinicalEncounters.AsNoTracking().AnyAsync(e => e.Id == encounter.Id, ct)).Should().BeFalse();
        }

        // 2. Boundary: submitted conflicting participant_ref is overridden by authoritative ClinicalEncounter.ParticipantId and reconciled in audit trail.
        var conflictingParticipant = ParticipantId.New();
        var encounterRef = NodeRef.For(encounter.Id).ToString();
        var recorded = await SendAsync<KernelObservationStateResponse>(
            crc,
            HttpMethod.Post,
            "observations",
            "Captured vitals during encounter",
            new
            {
                enrollment_ref = NodeRef.For(enrollment).ToString(),
                concept = $"{ConceptId.New()}@1",
                value = Systolic(132),
                observed_at = occurredAt.AddMinutes(10),
                encounter_ref = encounterRef,
                participant_ref = NodeRef.For(conflictingParticipant).ToString(),
            },
            HttpStatusCode.Created,
            ct);

        recorded.EncounterRef.Should().Be(encounterRef);
        recorded.ParticipantRef.Should().Be(NodeRef.For(participant).ToString());
        recorded.ParticipantRef.Should().NotBe(NodeRef.For(conflictingParticipant).ToString());

        var obsRef = NodeRef.Parse(recorded.Ref).Unversioned();
        var read = await SendAsync<KernelObservationResponse>(
            crc,
            HttpMethod.Get,
            $"observations/{obsRef}",
            null,
            null,
            HttpStatusCode.OK,
            ct);
        read.EncounterRef.Should().Be(encounterRef);
        read.Encounter.Should().NotBeNull();
        read.Encounter!.EncounterType.Should().Be("VITALS_CHECK");
        read.Encounter.ParticipantRef.Should().Be(NodeRef.For(participant).ToString());
        read.Revisions.Should().ContainSingle().Which.ReasonForChange
            .Should().Contain("Encounter subject reconciled to authoritative encounter patient");
        read.Audit.Should().Contain(a => a.Action == "Created" && a.ActorId == Crc);

        // 3. Authorized encounter-linked observation retrieval returns the linked observation.
        var encounterObs = await SendAsync<KernelEncounterObservationsResponse>(
            crc,
            HttpMethod.Get,
            $"encounters/{encounterRef}/observations",
            null,
            null,
            HttpStatusCode.OK,
            ct);
        encounterObs.Encounter.EncounterRef.Should().Be(encounterRef);
        encounterObs.TotalCount.Should().Be(1);
        encounterObs.Items.Should().ContainSingle().Which.Ref.Should().Be(obsRef.ToString());

        // 4. Unauthorized caller fails closed with 404 (zero count or existence disclosure).
        using var denied = await stranger.GetAsync(
            new Uri($"/api/v1/kernel/encounters/{encounterRef}/observations", UriKind.Relative), ct);
        denied.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "WorkFeat758_VersionAnchoredHistory_ReturnsPredecessorsOnly_AndFailsClosedForUnauthorized")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task WorkFeat758VersionAnchoredHistoryReturnsPredecessorsOnlyAndFailsClosedForUnauthorized()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, _, enrollment, _) = await SeedAsync(ct);
        using var crc = Client(code, Crc);
        using var stranger = Client(code, Stranger);

        var recorded = await SendAsync<KernelObservationStateResponse>(
            crc,
            HttpMethod.Post,
            "observations",
            "Initial reading",
            new
            {
                enrollment_ref = NodeRef.For(enrollment).ToString(),
                concept = $"{ConceptId.New()}@1",
                value = Systolic(182),
                observed_at = Tick().AddHours(-1),
            },
            HttpStatusCode.Created,
            ct);
        var obsRef = NodeRef.Parse(recorded.Ref).Unversioned();

        await SendAsync<KernelObservationStateResponse>(
            crc,
            HttpMethod.Post,
            $"observations/{obsRef}/corrections",
            "First correction from source chart",
            new { enrollment_ref = NodeRef.For(enrollment).ToString(), value = Systolic(140), expected_version = 1 },
            HttpStatusCode.OK,
            ct);

        await SendAsync<KernelObservationStateResponse>(
            crc,
            HttpMethod.Post,
            $"observations/{obsRef}/corrections",
            "Second correction after calibration check",
            new { enrollment_ref = NodeRef.For(enrollment).ToString(), value = Systolic(126), expected_version = 2 },
            HttpStatusCode.OK,
            ct);

        // 1. Anchored at @3: returns revisions [1, 2, 3] with predecessor metadata.
        var historyAt3 = await SendAsync<KernelObservationHistoryResponse>(
            crc,
            HttpMethod.Get,
            $"observations/{obsRef}@3/history",
            null,
            null,
            HttpStatusCode.OK,
            ct);
        historyAt3.AsOfRevision.Should().Be(3);
        historyAt3.CurrentVersion.Should().Be(3);
        historyAt3.Revisions.Select(r => (r.Number, r.PredecessorRevisionNumber))
            .Should().Equal((1, (int?)null), (2, 1), (3, 2));

        // 2. Boundary: anchored at @2 returns ONLY [1, 2] (excludes rev 3) on both /history and GET /observations/{ref}@2.
        var historyAt2 = await SendAsync<KernelObservationHistoryResponse>(
            crc,
            HttpMethod.Get,
            $"observations/{obsRef}@2/history",
            null,
            null,
            HttpStatusCode.OK,
            ct);
        historyAt2.AsOfRevision.Should().Be(2);
        historyAt2.Revisions.Select(r => r.Number).Should().Equal(1, 2);
        historyAt2.Revisions[^1].Value.Should().Be(new QuantityValue(140m, "mm[Hg]"));

        var obsAt2 = await SendAsync<KernelObservationResponse>(
            crc,
            HttpMethod.Get,
            $"observations/{obsRef}@2",
            null,
            null,
            HttpStatusCode.OK,
            ct);
        obsAt2.AsOfRevision.Should().Be(2);
        obsAt2.Value.Should().Be(new QuantityValue(140m, "mm[Hg]"));
        obsAt2.Revisions.Select(r => r.Number).Should().Equal(1, 2);

        // 2b. Non-existent future anchor @99 returns 404.
        using (var future = await crc.GetAsync(
            new Uri($"/api/v1/kernel/observations/{obsRef}@99/history", UriKind.Relative), ct))
        {
            future.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        // 3. Unauthorized caller fails closed with 404 on both version-anchored observation and history endpoints.
        using (var deniedHistory = await stranger.GetAsync(
            new Uri($"/api/v1/kernel/observations/{obsRef}@2/history", UriKind.Relative), ct))
        {
            deniedHistory.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        using var deniedObs = await stranger.GetAsync(
            new Uri($"/api/v1/kernel/observations/{obsRef}@2", UriKind.Relative), ct);
        deniedObs.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static object Systolic(decimal value) => new { type = "quantity", value, unit = "mm[Hg]" };

    private async Task<(string Code, TenantId Tenant, EnrollmentId Enrollment, ParticipantId Participant)> SeedAsync(CancellationToken ct)
    {
        var code = $"T-HIE-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(new ProvisionTenant(tenant, code, "Observation hierarchy tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        StudySiteId studySite;
        await using (var db = fixture.CreateContext(tenant))
        {
            var sponsor = await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.SponsorId).SingleAsync(ct);
            var suffix = Guid.NewGuid().ToString("N")[..10];
            var site = new Site(SiteId.New(), tenant, sponsor, $"SITE-{suffix}", "Hierarchy Hospital", "US", KernelPostgresFixture.ActorId, "Seeded for test");
            var link = new StudySite(StudySiteId.New(), tenant, study, site.Id, "Selected", KernelPostgresFixture.ActorId, "Seeded for test");
            await fixture.SeedAsync(site, link);
            studySite = link.Id;
        }

        var participant = await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), KernelProtocolScenario.Key(), "Participant consented"), ct);
        SubjectCode.TryFrom("HIE-001", out var subject);
        var enrollment = await _scenario.OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participant, studySite, subject, Tick(), KernelProtocolScenario.Key(), "Screening visit"), ct);

        foreach (var capability in new[] { "observation.record", "observation.correct" })
        {
            await _scenario.OkAsync(
                new IssueGrant(tenant, GrantId.New(), Actor.Person(Crc), capability, null, AuthorityScope.StudySite(studySite), Tick(), null, false,
                    KernelProtocolScenario.Key(), "Appointed CRC"),
                ct);
        }

        foreach (var capability in new[] { "observation.verify", "observation.query" })
        {
            await _scenario.OkAsync(
                new IssueGrant(tenant, GrantId.New(), Actor.Person(Monitor), capability, null, AuthorityScope.StudySite(studySite), Tick(), null, false,
                    KernelProtocolScenario.Key(), "Appointed monitor"),
                ct);
        }

        Tick();
        return (code, tenant, enrollment.EnrollmentId, participant);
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
