using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Lineage;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Rules.Evaluation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Security.Authentication;
using Cadence.Standards;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

public sealed partial class ExecutionFormProjectionPerfPostgresTests
{
    [Fact(DisplayName = "ListQueries_Across300StudyForms_PreFiltersBitemporalPagesAndCutsMemoryWellBelow89Mb")]
    public async Task ListQueriesAcross300StudyFormsPreFiltersBitemporalPagesAndCutsMemoryWellBelow89Mb()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, study, site, enrollment, version) = await SeedStudyAndActorsAsync(ct);
        var subject = new FolioEcrfScenario.Subject(tenant, study, site, enrollment);

        // Seed 300 forms with recorded values, plus 60 queries (so the study has 300 forms and multiple pages of queries).
        var formsAndObs = new List<(CollectionInstanceId FormId, ObservationId ObsId)>(300);
        for (var i = 0; i < 300; i++)
        {
            var opened = await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct);
            var saved = await _scenario.OkAsync(
                Save(
                    new Form(subject, version, opened.CollectionInstanceId),
                    Value(Systolic, Mmhg(110 + (i % 40))),
                    Value(Diastolic, Mmhg(70 + (i % 20)))),
                ct);
            formsAndObs.Add((opened.CollectionInstanceId, saved.Values.First(v => v.ItemId == Systolic).ObservationId));
        }

        await RelayOutboxAsync(tenant, ct);

        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);

        var queryIds = new List<Guid>(60);
        for (var i = 0; i < 60; i++)
        {
            var (formId, obsId) = formsAndObs[i * 5];
            var q = await SendAsync<FormQueryResponse>(
                monitor,
                HttpMethod.Post,
                $"/{formId.Value:D}/queries",
                "Batch SDV query",
                new { observation_id = obsId.Value, revision = 1, text = $"Confirm vitals #{i}" },
                HttpStatusCode.Created,
                ct);
            queryIds.Add(q.QueryId);
        }

        // Correct the first 10 queried observations to revision 2 so value_changed = true for those 10 at asOfSnapshot!
        for (var i = 0; i < 10; i++)
        {
            var (formId, _) = formsAndObs[i * 5];
            await SendAsync<FormSavedResponse>(
                crc,
                HttpMethod.Put,
                $"/{formId.Value:D}/values",
                "Corrected from chart",
                new
                {
                    values = new[]
                    {
                        new { item_id = Systolic, value = new { type = "quantity", value = 128m, unit = "mm[Hg]" }, expected_revision = 1 },
                    },
                },
                HttpStatusCode.OK,
                ct);
        }

        var asOfSnapshot = fixture.Clock.UtcNow;
        fixture.Clock.Advance(TimeSpan.FromMinutes(10));

        // Answer 5 of those 10 queries AFTER asOfSnapshot so bitemporal as_of=asOfSnapshot still sees all 10 as "open" with value_changed=true,
        // while current status=open&value_changed=true sees only 5!
        for (var i = 0; i < 5; i++)
        {
            var (formId, _) = formsAndObs[i * 5];
            await SendAsync<FormQueryResponse>(
                crc,
                HttpMethod.Post,
                $"/{formId.Value:D}/queries/{queryIds[i]:D}/answer",
                "Post-snapshot answer",
                new { text = "Updated after snapshot" },
                HttpStatusCode.OK,
                ct);
        }

        // Warm up query endpoint once before measuring allocations and SQL statements.
        _ = await SendAsync<FormQueryResponse[]>(
            monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&limit=25", null, null, HttpStatusCode.OK, ct);

        using var sql = EfSqlCounter.Start();
        var beforeLiveBytes = GC.GetTotalAllocatedBytes(precise: true);
        sql.Reset();

        var livePage = await SendAsync<FormQueryResponse[]>(
            monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&limit=25", null, null, HttpStatusCode.OK, ct);

        var liveAllocatedMb = (GC.GetTotalAllocatedBytes(precise: true) - beforeLiveBytes) / (1024.0 * 1024.0);
        var liveSqlCount = sql.Count;
        output.WriteLine($"300-form live ListQueriesAsync — SQL count: {liveSqlCount}, Allocated: {liveAllocatedMb:F2} MB");

        livePage.Should().HaveCount(25);
        liveSqlCount.Should().BeLessThan(15, "ShapeQueriesAsync uses narrow FindQueryTargetsAsync for the 25 page forms only");
        liveAllocatedMb.Should().BeLessThan(25.0, "300-form study query worklist must stay far below the 89.94 MB baseline");

        // Measure bitemporal as_of filtered + paged query across the 300-form study.
        var beforeAsOfBytes = GC.GetTotalAllocatedBytes(precise: true);
        sql.Reset();

        var encodedAsOf = Uri.EscapeDataString(asOfSnapshot.ToString("O"));
        var asOfPage = await SendAsync<FormQueryResponse[]>(
            monitor,
            HttpMethod.Get,
            $"/queries?study_id={study.Value:D}&status=open&value_changed=true&as_of={encodedAsOf}&limit=5&offset=2",
            null,
            null,
            HttpStatusCode.OK,
            ct);

        var asOfAllocatedMb = (GC.GetTotalAllocatedBytes(precise: true) - beforeAsOfBytes) / (1024.0 * 1024.0);
        var asOfSqlCount = sql.Count;
        output.WriteLine($"300-form as_of ListQueriesAsync — SQL count: {asOfSqlCount}, Allocated: {asOfAllocatedMb:F2} MB");

        asOfPage.Should().HaveCount(5, "all 10 value-changed queries were open at asOfSnapshot, so offset=2&limit=5 returns 5");
        asOfPage.Should().OnlyContain(q => q.Status == "open" && q.ValueChanged && q.CurrentRevision == 2);
        asOfSqlCount.Should().BeLessThan(18);
        asOfAllocatedMb.Should().BeLessThan(25.0);

        var currentFiltered = await SendAsync<FormQueryResponse[]>(
            monitor,
            HttpMethod.Get,
            $"/queries?study_id={study.Value:D}&status=open&value_changed=true&limit=25",
            null,
            null,
            HttpStatusCode.OK,
            ct);
        currentFiltered.Should().HaveCount(5, "5 of the 10 value-changed queries were answered after asOfSnapshot");
    }

    private async Task<(string Code, TenantId Tenant, StudyId Study, StudySiteId Site, EnrollmentId Enrollment, ProtocolVersionId Version)> SeedStudyAndActorsAsync(CancellationToken ct)
    {
        var form = await _scenario.NewFormAsync(ct);
        var tenant = form.Subject.Tenant;
        var study = form.Subject.Study;
        var site = form.Subject.StudySite;

        await using var admin = fixture.CreateAdminContext();
        var code = await admin.Tenants.AsNoTracking().Where(t => t.Id == tenant).Select(t => t.Code).SingleAsync(ct);

        foreach (var (actor, capabilities, scope) in new (Actor, string[], AuthorityScope)[]
        {
            (Actor.Person(Crc), ["collection.open", "collection.record", "execution.query.answer"], AuthorityScope.StudySite(site)),
            (Actor.Person(Monitor), ["execution.query.raise", "execution.query.manage"], AuthorityScope.Study(study)),
            (Actor.Person(UnblindedPharmacist), ["enrollment.unblind"], AuthorityScope.Study(study)),
            (Actor.ServiceAccount("execution-forms"), ["execution.form.open"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount("execution-queries"), ["observation.query", "observation.query.answer", "assertion.retract"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount(EvaluateEditChecksOnCollectionChanged.Name), ["validation_run.record", "collection.record_unasked", "execution.query.raise", "execution.query.manage"], AuthorityScope.Tenant()),
            (Actor.ServiceAccount(FormQueryEscalationHostedService.ServiceAccountName), ["execution.query.manage"], AuthorityScope.Tenant()),
        })
        {
            foreach (var cap in capabilities)
            {
                await _scenario.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), actor, cap, null, scope, _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Test grant"),
                    ct);
            }
        }

        // Create a fresh enrollment for clean form counts (since NewFormAsync opened 1 initial form on form.Subject.Enrollment).
        var cleanEnrollment = await _scenario.ScreenAsync(tenant, site, ct);
        return (code, tenant, study, site, cleanEnrollment, form.Version);
    }

    [Fact(DisplayName = "EscalationStudyPass_Across10Sites_MapsEnrollmentsInOneBatchWithZeroProtocolParsesInPostgres")]
    public async Task EscalationStudyPassAcross10SitesMapsEnrollmentsInOneBatchWithZeroProtocolParsesInPostgres()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, study, _, _, version) = await SeedStudyAndActorsAsync(ct);

        // Seed 10 distinct sites with 1 enrollment + 1 form + 1 query each, then advance the shared clock past 14-day SLA.
        var sitesAndForms = new List<(StudySiteId Site, EnrollmentId Enrollment, CollectionInstanceId Form, ObservationId Obs)>(10);
        for (var i = 0; i < 10; i++)
        {
            var extraSite = await _scenario.AddStudySiteAsync(tenant, study, ct);
            foreach (var cap in new[] { "collection.open", "collection.record", "execution.query.answer" })
            {
                await _scenario.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), Actor.Person(Crc), cap, null, AuthorityScope.StudySite(extraSite), _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Site grant"),
                    ct);
            }

            var enr = await _scenario.ScreenAsync(tenant, extraSite, ct);
            var subject = new FolioEcrfScenario.Subject(tenant, study, extraSite, enr);
            var formId = (await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct)).CollectionInstanceId;
            var obsId = (await _scenario.OkAsync(
                Save(new Form(subject, version, formId), Value(Systolic, Mmhg(125 + i))), ct)).Values.Single().ObservationId;
            sitesAndForms.Add((extraSite, enr, formId, obsId));
        }

        await RelayOutboxAsync(tenant, ct);

        var escalationClock = new Cadence.Testing.Time.FakeClock(fixture.Clock.UtcNow.AddMinutes(1));
        var escalationSpy = new DelegatingRecordsSpy(fixture.CollectionInstanceRecords);
        using var escalationHost = new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(escalationClock);
                services.AddDeclaredKernelErrorsCheck();
                services.RemoveAll<ICollectionInstanceRecords>();
                services.AddSingleton<ICollectionInstanceRecords>(escalationSpy);
                services.RemoveAll<KernelBackgroundOptions>();
                services.AddSingleton(new KernelBackgroundOptions
                {
                    RelayInterval = TimeSpan.FromHours(1),
                    ActivityInterval = TimeSpan.FromHours(1),
                });
            }));
        using var monitor = escalationHost.CreateSignedClient(new GatewayIdentity(Monitor, [], [], TenantId: code));
        foreach (var (_, _, formId, obsId) in sitesAndForms.Take(2))
        {
            await SendAsync<FormQueryResponse>(
                monitor,
                HttpMethod.Post,
                $"/{formId.Value:D}/queries",
                "Monitor SDV",
                new { observation_id = obsId.Value, revision = 1, text = "Confirm systolic value" },
                HttpStatusCode.Created,
                ct);
        }

        await RelayOutboxAsync(tenant, ct);
        escalationClock.Advance(TimeSpan.FromDays(15));

        escalationSpy.Reset();
        using var sql = EfSqlCounter.Start();
        using var parses = ProtocolDesignDocument.MeasureReads();

        var firstPass = await SendAsync<JsonElement>(
            monitor,
            HttpMethod.Post,
            $"/queries/escalate?study_id={study.Value:D}",
            "14-day SLA pass",
            null,
            HttpStatusCode.OK,
            ct);
        firstPass.GetProperty("escalated_queries").GetInt32().Should().Be(2);
        firstPass.GetProperty("digests").GetArrayLength().Should().Be(3, "1 study-wide digest + 2 site digests");
        parses.Count.Should().Be(0, "escalation pass never parses ProtocolDesignDocument JSON");
        escalationSpy.FindCalls.Should().Be(0, "escalation pass never calls full FindAsync");

        // Second pass on the same date (0 new escalations, idempotent digest replay) isolates enrollment + digest read SQL across all 10+1 sites.
        escalationSpy.Reset();
        sql.Reset();
        using var replayParses = ProtocolDesignDocument.MeasureReads();
        var secondPass = await SendAsync<JsonElement>(
            monitor,
            HttpMethod.Post,
            $"/queries/escalate?study_id={study.Value:D}",
            "14-day SLA pass",
            null,
            HttpStatusCode.OK,
            ct);
        var replaySelects = sql.SelectCount;
        output.WriteLine($"10-site escalation pass SELECT count: {replaySelects}");
        secondPass.GetProperty("escalated_queries").GetInt32().Should().Be(0);
        replayParses.Count.Should().Be(0);
        escalationSpy.FindCalls.Should().Be(0);
        replaySelects.Should().BeLessThanOrEqualTo(18, "GetStudyEnrollmentsAsync maps all 11 study sites in 1 SELECT instead of N+1 per-site GetChildrenAsync queries");
    }
}
