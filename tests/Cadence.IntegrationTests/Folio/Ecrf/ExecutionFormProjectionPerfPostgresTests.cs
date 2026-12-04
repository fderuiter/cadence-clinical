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

using Cadence.IntegrationTests.Execution;
using Cadence.IntegrationTests.Kernel;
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

using static Cadence.IntegrationTests.Kernel.KernelCollectionScenario;

namespace Cadence.IntegrationTests.Folio.Ecrf;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ExecutionFormMemoryQuotaCollection
{
    public const string Name = "ExecutionFormMemoryQuota";

    private ExecutionFormMemoryQuotaCollection()
    {
    }
}

/// <summary>
/// PostgreSQL 18 integration and performance regression tests verifying narrow projections on
/// <see cref="ICollectionInstanceRecords"/>, summary query assertion ID merging across 30 forms, pre-filtered bitemporal
/// query paging and bounded memory across 300 study forms, deduplicated mutation round-trips, RLS, blinding, and lineage.
/// </summary>
[Collection(ExecutionFormMemoryQuotaCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ExecutionFormProjectionPerfPostgresTests(
    ExecutionFormModulePostgresFixture fixture,
    ITestOutputHelper output)
    : IClassFixture<ExecutionFormModulePostgresFixture>, IDisposable
{
    private const string Crc = "crc@form-perf.test";
    private const string Monitor = "cra@form-perf.test";
    private const string UnblindedPharmacist = "pharmacist@form-perf.test";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    private readonly KernelCollectionScenario _scenario = new(fixture);
    private DelegatingRecordsSpy? _recordsSpy;
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    [Fact(DisplayName = "NarrowProjections_MatchFullRecords_PreserveBlindingAndLocks_AndCutSqlInPostgres")]
    public async Task NarrowProjectionsMatchFullRecordsPreserveBlindingAndLocksAndCutSqlInPostgres()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, study) = await _scenario.Protocol.NewStudyAsync(ct);

        var sbpConcept = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Systolic BP", "Systolic BP.", KernelProtocolScenario.Key(), "Define concept"),
            ct);
        var armConcept = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Randomization Arm", "Blinded treatment arm.", KernelProtocolScenario.Key(), "Define concept"),
            ct);

        var design = ProtocolDesignSamples.MinimalDesign() with
        {
            Epochs = [new Epoch("ep.treatment", "Treatment", 1)],
            PlannedActivities =
            [
                new PlannedActivity(VisitId, "Week 12 visit", "ep.treatment", [ActivityLocation.Site], [SpecId, "cs.dispense"], new ActivityTiming(84, 3, 3)),
            ],
            CollectionSpecs =
            [
                new CollectionSpec(SpecId, "Vital signs", [new CollectionItem(Systolic, sbpConcept, "mm[Hg]", Required: true)]),
                new CollectionSpec("cs.dispense", "Randomization Arm Dispense", [new CollectionItem("item.arm", armConcept, ValueKind: ObservationValueKind.Text, Required: true)]),
            ],
        };

        var version = ProtocolVersionId.New();
        (await _scenario.Protocol.CreateDraftAsync(tenant, study, version, ct, ProtocolDesignDocument.Write(design))).IsSuccess.Should().BeTrue();
        var inReview = await _scenario.Protocol.OkAsync(new SubmitProtocolVersionForReview(tenant, version, KernelProtocolScenario.Key(), "Ready for review"), ct);
        var sig = await _scenario.Protocol.OkAsync(_scenario.Protocol.AttestCommand(tenant, AttestationMeaning.Approved, KernelProtocolScenario.Target(inReview)), ct);
        await _scenario.Protocol.OkAsync(new ApproveProtocolVersion(tenant, version, sig, KernelProtocolScenario.Key(), "Approved protocol"), ct);
        var eff = EffectivityId.New();
        await _scenario.Protocol.OkAsync(new DeclareEffectivity(tenant, eff, version, EffectivityScope.Study(), _scenario.Tick(), KernelProtocolScenario.Key(), "Study-wide"), ct);
        var ethicsBytes = Encoding.UTF8.GetBytes($"ethics-{Guid.CreateVersion7():N}");
        var ethics = ArtifactVersionId.New();
        await _scenario.Protocol.OkAsync(
            new RegisterArtifact(
                tenant,
                ArtifactId.New(),
                ethics,
                ArtifactKind.EthicsApproval,
                study,
                "Ethics approval letter",
                new ArtifactContent(ContentHash.OfBytes(ethicsBytes), ethicsBytes.Length, "application/pdf", "blob://evidence/ethics"),
                KernelProtocolScenario.Key(),
                "Filed approval"),
            ct);
        await _scenario.Protocol.OkAsync(new ChangeEffectivityStatus(tenant, eff, EffectivityStatus.Effective, _scenario.Tick(), [ethics], KernelProtocolScenario.Key(), "Made effective"), ct);

        var site = await _scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        var subject = new KernelObservationScenario.Subject(tenant, study, site, await _scenario.Observations.ScreenAsync(tenant, site, ct));
        var vitalsId = (await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick(), SpecId), ct)).CollectionInstanceId;
        var dispenseId = (await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick(), "cs.dispense"), ct)).CollectionInstanceId;

        var sbpObs = (await _scenario.Protocol.OkAsync(
            Save(new Form(subject, version, vitalsId), Value(Systolic, Mmhg(126))), ct)).Values.Single().ObservationId;
        var armObs = (await _scenario.Protocol.OkAsync(
            Save(new Form(subject, version, dispenseId), new CollectedValue("item.arm", new TextValue("Treatment Arm A"), 0)), ct)).Values.Single().ObservationId;

        // Place and keep a Frozen lock on enrollment to verify ScopedAssertions.ReadLocksAsync.
        var frozen = await _scenario.Protocol.OkAsync(
            await _scenario.Observations.LockAsync(tenant, study, NodeRef.For(subject.Enrollment), ct, LockKind.Frozen), ct);

        var records = fixture.CollectionInstanceRecords;

        using var sql = EfSqlCounter.Start();

        sql.Reset();
        var header = await records.FindHeaderAsync(tenant, vitalsId, ct);
        var headerQueries = sql.Count;
        headerQueries.Should().Be(1, "FindHeaderAsync executes a single scalar SELECT");

        sql.Reset();
        var scopeState = await records.FindScopeStateAsync(tenant, vitalsId, ct);
        var scopeQueries = sql.Count;
        scopeQueries.Should().BeLessThanOrEqualTo(3, "FindScopeStateAsync reads header, member values, and covering lock assertions only");

        sql.Reset();
        var full = (await records.FindAsync(tenant, vitalsId, ct))!;
        var fullQueries = sql.Count;
        output.WriteLine($"SQL counts — FindHeaderAsync: {headerQueries}, FindScopeStateAsync: {scopeQueries}, FindAsync: {fullQueries}");
        headerQueries.Should().BeLessThan(fullQueries);
        scopeQueries.Should().BeLessThan(fullQueries);

        header.Should().BeEquivalentTo(CollectionInstanceHeader.From(full));
        scopeState!.Locks.Should().ContainSingle(l => l.LockId == frozen.LockId && l.Kind == LockKind.Frozen);
        scopeState.Values.Should().ContainSingle(v => v.ObservationId == sbpObs && v.Revision == 1);

        var blindedTargets = await records.FindQueryTargetsAsync(
            tenant,
            [vitalsId, dispenseId],
            new HashSet<EnrollmentId>(),
            ct);
        blindedTargets[vitalsId].IsQueryBlinded(Systolic, sbpObs).Should().BeFalse();
        blindedTargets[vitalsId].ObservationRevisions.Should().ContainKey(sbpObs);
        blindedTargets[dispenseId].IsQueryBlinded("item.arm", armObs).Should().BeTrue();
        blindedTargets[dispenseId].ObservationRevisions.Should().NotContainKey(armObs);

        var unblindedTargets = await records.FindQueryTargetsAsync(
            tenant,
            [vitalsId, dispenseId],
            new HashSet<EnrollmentId> { subject.Enrollment },
            ct);
        unblindedTargets[dispenseId].IsQueryBlinded("item.arm", armObs).Should().BeFalse();
        unblindedTargets[dispenseId].ObservationRevisions.Should().ContainKey(armObs);

        var ruleInputs = await records.ListRuleInputsForEnrollmentAsync(tenant, subject.Enrollment, ct);
        ruleInputs.Should().HaveCount(2);
        ruleInputs.Single(r => r.CollectionInstanceId == vitalsId).Values.Should().ContainSingle(v => v.ObservationId == sbpObs);

        await _scenario.Observations.OkReleaseAsync(tenant, study, frozen.LockId, ct);
        (await records.FindScopeStateAsync(tenant, vitalsId, ct))!.Locks.Should().BeEmpty();
    }

    [Fact(DisplayName = "ListForEnrollment_Across30Forms_MergesQueriesAndCutsSqlBelow28")]
    public async Task ListForEnrollmentAcross30FormsMergesQueriesAndCutsSqlBelow28()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, study, site, enrollment, version) = await SeedStudyAndActorsAsync(ct);
        var subject = new KernelObservationScenario.Subject(tenant, study, site, enrollment);

        var formIds = new List<CollectionInstanceId>(30);
        var firstObs = ObservationId.Empty;
        var secondObs = ObservationId.Empty;
        for (var i = 0; i < 30; i++)
        {
            var opened = await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct);
            formIds.Add(opened.CollectionInstanceId);
            var saved = await _scenario.Protocol.OkAsync(
                Save(
                    new Form(subject, version, opened.CollectionInstanceId),
                    Value(Systolic, Mmhg(115 + (i % 20))),
                    Value(Diastolic, Mmhg(75 + (i % 10)))),
                ct);
            if (i == 0)
            {
                firstObs = saved.Values.First(v => v.ItemId == Systolic).ObservationId;
            }
            else if (i == 1)
            {
                secondObs = saved.Values.First(v => v.ItemId == Systolic).ObservationId;
            }
        }

        // Add a standalone kernel query on form 0 (not owned by Execution) + an Execution query on form 0 + an answered Execution query on form 1.
        await _scenario.Protocol.OkAsync(
            new RaiseQuery(tenant, AssertionId.New(), enrollment, firstObs, "Standalone kernel query", KernelProtocolScenario.Key(), "Kernel check", Revision: 1),
            ct);
        await RelayOutboxAsync(tenant, ct);

        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);

        await SendAsync<FormQueryResponse>(
            monitor, HttpMethod.Post, $"/{formIds[0].Value:D}/queries", "Monitor SDV",
            new { observation_id = firstObs.Value, revision = 1, text = "Confirm systolic value" },
            HttpStatusCode.Created, ct);

        var form1Query = await SendAsync<FormQueryResponse>(
            monitor, HttpMethod.Post, $"/{formIds[1].Value:D}/queries", "Monitor SDV",
            new { observation_id = secondObs.Value, revision = 1, text = "Confirm second form systolic" },
            HttpStatusCode.Created, ct);
        await SendAsync<FormQueryResponse>(
            crc, HttpMethod.Post, $"/{formIds[1].Value:D}/queries/{form1Query.QueryId:D}/answer", "Site answer",
            new { text = "Verified on chart" },
            HttpStatusCode.OK, ct);
        await RelayOutboxAsync(tenant, ct);

        // Warm up host pipeline once, then measure exact SQL count for 30-form ListForEnrollmentAsync.
        _ = await SendAsync<FormSummaryResponse[]>(monitor, HttpMethod.Get, $"?enrollment_id={enrollment.Value:D}", null, null, HttpStatusCode.OK, ct);

        using var sql = EfSqlCounter.Start();
        var summaries = await SendAsync<FormSummaryResponse[]>(
            monitor, HttpMethod.Get, $"?enrollment_id={enrollment.Value:D}", null, null, HttpStatusCode.OK, ct);
        var listSqlCount = sql.Count;
        output.WriteLine($"30-form ListForEnrollmentAsync SQL count: {listSqlCount} (SELECTs: {sql.SelectCount})");

        summaries.Should().HaveCount(30);
        var summary0 = summaries.Single(s => s.FormId == formIds[0].Value);
        summary0.OpenQueryCount.Should().Be(2, "1 standalone kernel query + 1 execution open query");
        summary0.AnsweredQueryCount.Should().Be(0);
        summary0.Complete.Should().BeFalse();

        var summary1 = summaries.Single(s => s.FormId == formIds[1].Value);
        summary1.OpenQueryCount.Should().Be(0);
        summary1.AnsweredQueryCount.Should().Be(1, "answered execution query deduplicates against underlying kernel Queried + QueryAnswered assertions");
        summary1.Complete.Should().BeFalse();

        summaries.Count(s => s.Complete).Should().Be(28);
        listSqlCount.Should().BeLessThanOrEqualTo(18, "ListForEnrollmentAsync across 30 forms must stay well below the 28-query baseline");
        _recordsSpy!.ListRecordsForEnrollmentCalls.Should().Be(0, "ListRecordsForEnrollmentAsync was eliminated from FormEndpoints.ListForEnrollmentAsync");
        _recordsSpy.FindCalls.Should().Be(0);
    }

    [Fact(DisplayName = "Mutations_SaveRaiseAnswerClose_CutSqlRoundTripsAndPreserveLineageAndContentHash")]
    public async Task MutationsSaveRaiseAnswerCloseCutSqlRoundTripsAndPreserveLineageAndContentHash()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, study, site, enrollment, _) = await SeedStudyAndActorsAsync(ct);
        var subject = new KernelObservationScenario.Subject(tenant, study, site, enrollment);
        var formId = (await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct)).CollectionInstanceId;
        await RelayOutboxAsync(tenant, ct);

        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);

        // Warm up host pipeline.
        _ = await SendAsync<FormResponse>(crc, HttpMethod.Get, $"/{formId.Value:D}", null, null, HttpStatusCode.OK, ct);

        using var sql = EfSqlCounter.Start();

        // 1. SaveAsync (replaces pre-command 12-query FindAsync with 1-query FindHeaderAsync)
        sql.Reset();
        _recordsSpy!.Reset();
        var saved = await SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"/{formId.Value:D}/values",
            SaveReason,
            new
            {
                values = new[]
                {
                    new { item_id = Systolic, value = new { type = "quantity", value = 122m, unit = "mm[Hg]" }, expected_revision = 0 },
                    new { item_id = Diastolic, value = new { type = "quantity", value = 78m, unit = "mm[Hg]" }, expected_revision = 0 },
                },
            },
            HttpStatusCode.OK,
            ct);
        var saveSqlCount = sql.Count;
        var saveSelectCount = sql.SelectCount;
        _recordsSpy.FindHeaderCalls.Should().Be(1, "SaveAsync checks form enrollment via 1-query FindHeaderAsync before RecordCollectedValues");
        _recordsSpy.FindCalls.Should().Be(1, "SaveAsync hydrates full CollectionInstanceRecord only once after saving");
        saved.Form!.ContentHash.Should().NotBeNullOrWhiteSpace();
        var sbpObs = saved.Values.Single(v => v.ItemId == Systolic).ObservationId;

        // 2. RaiseAsync (eliminates all full FindAsync hydrations — was 3x FindAsync / 60 SQL commands)
        sql.Reset();
        _recordsSpy.Reset();
        var raised = await SendAsync<FormQueryResponse>(
            monitor,
            HttpMethod.Post,
            $"/{formId.Value:D}/queries",
            "Source data verification",
            new { observation_id = sbpObs, revision = 1, text = "Verify systolic BP" },
            HttpStatusCode.Created,
            ct);
        var raiseSqlCount = sql.Count;
        var raiseSelectCount = sql.SelectCount;
        _recordsSpy.FindCalls.Should().Be(0, "RaiseAsync uses FindHeaderAsync + FindScopeStateAsync + FindQueryTargetsAsync with zero FindAsync calls");
        _recordsSpy.FindHeaderCalls.Should().Be(1);
        _recordsSpy.FindScopeStateCalls.Should().Be(1);
        raiseSelectCount.Should().BeLessThanOrEqualTo(34, "RaiseAsync eliminates triple 12-query FindAsync hydrations (down from 60)");
        raiseSqlCount.Should().BeLessThanOrEqualTo(42);

        // 3. Answer & Close StepAsync (eliminates all full FindAsync hydrations — was 3x FindAsync / 46 SQL commands)
        sql.Reset();
        _recordsSpy.Reset();
        var answered = await SendAsync<FormQueryResponse>(
            crc,
            HttpMethod.Post,
            $"/{formId.Value:D}/queries/{raised.QueryId:D}/answer",
            "Chart check",
            new { text = "Verified 122 mmHg on source" },
            HttpStatusCode.OK,
            ct);
        var answerSqlCount = sql.Count;
        var answerSelectCount = sql.SelectCount;
        answered.Status.Should().Be("answered");
        _recordsSpy.FindCalls.Should().Be(0, "StepAsync uses scalar EnrollmentId lookup + FindHeaderAsync + FindScopeStateAsync + FindQueryTargetsAsync with zero FindAsync calls");
        _recordsSpy.FindScopeStateCalls.Should().Be(1);
        answerSelectCount.Should().BeLessThanOrEqualTo(34, "StepAsync eliminates triple 12-query FindAsync hydrations (down from 46)");
        answerSqlCount.Should().BeLessThanOrEqualTo(40);

        sql.Reset();
        _recordsSpy.Reset();
        var closed = await SendAsync<FormQueryResponse>(
            monitor,
            HttpMethod.Post,
            $"/{formId.Value:D}/queries/{raised.QueryId:D}/close",
            "Closed after verification",
            null,
            HttpStatusCode.OK,
            ct);
        var closeSqlCount = sql.Count;
        var closeSelectCount = sql.SelectCount;
        output.WriteLine(
            $"Mutation SQL counts — SaveAsync: {saveSqlCount} (SELECTs: {saveSelectCount}), RaiseAsync: {raiseSqlCount} (SELECTs: {raiseSelectCount}), Answer: {answerSqlCount} (SELECTs: {answerSelectCount}), Close: {closeSqlCount} (SELECTs: {closeSelectCount})");
        closed.Status.Should().Be("closed");
        _recordsSpy.FindCalls.Should().Be(0);
        _recordsSpy.FindScopeStateCalls.Should().Be(1);
        closeSelectCount.Should().BeLessThanOrEqualTo(34);
        closeSqlCount.Should().BeLessThanOrEqualTo(40);

        await RelayOutboxAsync(tenant, ct);

        // Verify Part 11 ContentHash stability and K-LIN-1 zero lineage orphans.
        var reloadedForm = await SendAsync<FormResponse>(monitor, HttpMethod.Get, $"/{formId.Value:D}", null, null, HttpStatusCode.OK, ct);
        reloadedForm.Complete.Should().BeTrue();
        reloadedForm.ContentHash.Should().Be(saved.Form.ContentHash);

        var orphans = await fixture.LineageOrphanCheck.FindOrphansAsync(tenant, 100, ct);
        orphans.Should().BeEmpty("all K-LIN-1 lineage links must remain intact");
    }

    [Fact(DisplayName = "ListQueries_Across300StudyForms_PreFiltersBitemporalPagesAndCutsMemoryWellBelow89Mb")]
    public async Task ListQueriesAcross300StudyFormsPreFiltersBitemporalPagesAndCutsMemoryWellBelow89Mb()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, study, site, enrollment, version) = await SeedStudyAndActorsAsync(ct);
        var subject = new KernelObservationScenario.Subject(tenant, study, site, enrollment);

        // Seed 300 forms with recorded values, plus 60 queries (so the study has 300 forms and multiple pages of queries).
        var formsAndObs = new List<(CollectionInstanceId FormId, ObservationId ObsId)>(300);
        for (var i = 0; i < 300; i++)
        {
            var opened = await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct);
            var saved = await _scenario.Protocol.OkAsync(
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
                await _scenario.Protocol.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), actor, cap, null, scope, _scenario.Tick(), null, false, KernelProtocolScenario.Key(), "Test grant"),
                    ct);
            }
        }

        // Create a fresh enrollment for clean form counts (since NewFormAsync opened 1 initial form on form.Subject.Enrollment).
        var cleanEnrollment = await _scenario.Observations.ScreenAsync(tenant, site, ct);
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
            var extraSite = await _scenario.Observations.AddStudySiteAsync(tenant, study, ct);
            foreach (var cap in new[] { "collection.open", "collection.record", "execution.query.answer" })
            {
                await _scenario.Protocol.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), Actor.Person(Crc), cap, null, AuthorityScope.StudySite(extraSite), _scenario.Tick(), null, false, KernelProtocolScenario.Key(), "Site grant"),
                    ct);
            }

            var enr = await _scenario.Observations.ScreenAsync(tenant, extraSite, ct);
            var subject = new KernelObservationScenario.Subject(tenant, study, extraSite, enr);
            var formId = (await _scenario.Protocol.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct)).CollectionInstanceId;
            var obsId = (await _scenario.Protocol.OkAsync(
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

    [Fact(DisplayName = "BatchHydrationAndRulePackPreview_ScaleLinearlyAcross500To5000FormsInPostgres")]
    public async Task BatchHydrationAndRulePackPreviewScaleLinearlyAcross500To5000FormsInPostgres()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, study) = await _scenario.Protocol.NewStudyAsync(ct);

        await using var adminForCode = fixture.CreateAdminContext();
        var tenantCode = await adminForCode.Tenants.AsNoTracking().Where(t => t.Id == tenant).Select(t => t.Code).SingleAsync(ct);

        var sbpConcept = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Systolic BP", "Systolic BP.", KernelProtocolScenario.Key(), "Define concept"),
            ct);
        var dbpConcept = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Diastolic BP", "Diastolic BP.", KernelProtocolScenario.Key(), "Define concept"),
            ct);
        var hrConcept = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Heart Rate", "Heart Rate.", KernelProtocolScenario.Key(), "Define concept"),
            ct);
        var armConcept = await _scenario.Protocol.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Randomization Arm", "Blinded treatment arm.", KernelProtocolScenario.Key(), "Define concept"),
            ct);

        var activities = new List<PlannedActivity>(20);
        for (var v = 0; v < 20; v++)
        {
            string epochId;
            if (v == 0)
            {
                epochId = "ep.screening";
            }
            else if (v < 16)
            {
                epochId = "ep.treatment";
            }
            else
            {
                epochId = "ep.followup";
            }

            int day;
            if (v == 0)
            {
                day = 0;
            }
            else if (v == 1)
            {
                day = -7;
            }
            else
            {
                day = v * 7;
            }

            activities.Add(new PlannedActivity(
                $"visit.{v:D2}",
                $"Visit {v:D2}",
                epochId,
                [ActivityLocation.Site],
                [SpecId, "cs.dispense"],
                new ActivityTiming(day, 2, 3)));
        }

        var design = ProtocolDesignSamples.MinimalDesign() with
        {
            Epochs =
            [
                new Epoch("ep.screening", "Screening", 1),
                new Epoch("ep.treatment", "Treatment", 2),
                new Epoch("ep.followup", "Follow-up", 3),
            ],
            PlannedActivities = activities,
            CollectionSpecs =
            [
                new CollectionSpec(
                    SpecId,
                    "Vital signs",
                    [
                        new CollectionItem(Systolic, sbpConcept, "mm[Hg]", Required: true),
                        new CollectionItem(Diastolic, dbpConcept, "mm[Hg]", Required: true),
                        new CollectionItem("item.hr", hrConcept, "/min", Required: false),
                    ]),
                new CollectionSpec(
                    "cs.dispense",
                    "Randomization Arm Dispense",
                    [
                        new CollectionItem("item.arm", armConcept, ValueKind: ObservationValueKind.Text, Required: true),
                    ]),
            ],
        };

        var version = ProtocolVersionId.New();
        (await _scenario.Protocol.CreateDraftAsync(tenant, study, version, ct, ProtocolDesignDocument.Write(design))).IsSuccess.Should().BeTrue();
        var inReview = await _scenario.Protocol.OkAsync(new SubmitProtocolVersionForReview(tenant, version, KernelProtocolScenario.Key(), "Ready for review"), ct);
        var sig = await _scenario.Protocol.OkAsync(_scenario.Protocol.AttestCommand(tenant, AttestationMeaning.Approved, KernelProtocolScenario.Target(inReview)), ct);
        await _scenario.Protocol.OkAsync(new ApproveProtocolVersion(tenant, version, sig, KernelProtocolScenario.Key(), "Approved protocol"), ct);
        var eff = EffectivityId.New();
        await _scenario.Protocol.OkAsync(new DeclareEffectivity(tenant, eff, version, EffectivityScope.Study(), _scenario.Tick(), KernelProtocolScenario.Key(), "Study-wide"), ct);
        var ethicsBytes = Encoding.UTF8.GetBytes($"ethics-{Guid.CreateVersion7():N}");
        var ethics = ArtifactVersionId.New();
        await _scenario.Protocol.OkAsync(
            new RegisterArtifact(
                tenant,
                ArtifactId.New(),
                ethics,
                ArtifactKind.EthicsApproval,
                study,
                "Ethics approval letter",
                new ArtifactContent(ContentHash.OfBytes(ethicsBytes), ethicsBytes.Length, "application/pdf", "blob://evidence/ethics"),
                KernelProtocolScenario.Key(),
                "Filed approval"),
            ct);
        await _scenario.Protocol.OkAsync(new ChangeEffectivityStatus(tenant, eff, EffectivityStatus.Effective, _scenario.Tick(), [ethics], KernelProtocolScenario.Key(), "Made effective"), ct);

        // Pin a collection-stage Error rule pack and create a draft candidate rule pack for PreviewStudyRulePackAsync.
        var collectionPack = new RulePack(
            RuleAuthority.Sponsor,
            "Vitals Collection Edit Checks",
            [
                new Rule(
                    "VITAL-SYS-LT-DIA",
                    Version: 1,
                    RuleAuthority.Sponsor,
                    new SourceCitation("Protocol Edit Check Plan", "§4.1", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, SpecId),
                    ValidationSeverity.Error,
                    new ComparisonExpression(ComparisonOperator.Less, new VariableExpression(Systolic), new VariableExpression(Diastolic)),
                    "Systolic BP is below diastolic BP.",
                    "Confirm vital signs against source chart.",
                    EffectivePeriod.Always),
                new Rule(
                    "BLIND-ARM-CHECK",
                    Version: 1,
                    RuleAuthority.Sponsor,
                    new SourceCitation("Protocol Edit Check Plan", "§4.2", null),
                    new RuleApplicability(ValidationStage.Collection, null, null, null, "cs.dispense"),
                    ValidationSeverity.Warning,
                    new ComparisonExpression(ComparisonOperator.Equal, new VariableExpression("item.arm"), new LiteralExpression(RuleValue.FromText("Arm A"))),
                    "Treatment arm check.",
                    "Verify kit assignment.",
                    EffectivePeriod.Always),
            ]);

        var sdtmig = await _scenario.Protocol.OkAsync(
            new RegisterStandardVersion(
                tenant,
                StandardVersionId.New(),
                StandardSeeds.LoadAll().Single(s => s.Package.StandardCode == "SDTMIG").Package,
                null,
                KernelProtocolScenario.Key(),
                "Register SDTMIG"),
            ct);
        var sdtmigHash = (await fixture.Standards.FindStandardVersionAsync(tenant, sdtmig, ct))!.ContentHash;
        var stdApproval = await _scenario.Protocol.OkAsync(
            _scenario.Protocol.AttestCommand(tenant, AttestationMeaning.Approved, new AttestationTarget(NodeKinds.StandardVersion, sdtmig.Value, sdtmigHash)),
            ct);
        await _scenario.Protocol.OkAsync(new ApproveStandardVersion(tenant, sdtmig, stdApproval, KernelProtocolScenario.Key(), "Approve SDTMIG"), ct);

        var pinnedPackId = LibraryItemId.New();
        var pinnedDraft = await _scenario.Protocol.OkAsync(
            new DraftLibraryItem(tenant, pinnedPackId, LibraryItemKind.RulePack, "vitals-edit-checks", collectionPack.Title, RulePackJson.ToJson(collectionPack), [], KernelProtocolScenario.Key(), "Draft pinned pack"),
            ct);
        var packApproval = await _scenario.Protocol.OkAsync(
            _scenario.Protocol.AttestCommand(tenant, AttestationMeaning.Approved, new AttestationTarget(NodeKinds.LibraryItem, pinnedDraft.Id.Value, pinnedDraft.ContentHash)),
            ct);
        await _scenario.Protocol.OkAsync(new ApproveLibraryItem(tenant, pinnedDraft.Id, packApproval, KernelProtocolScenario.Key(), "Approve pinned pack"), ct);
        await _scenario.Protocol.OkAsync(
            new DeclareStudyStandards(tenant, study, StudyStandardsProfileId.New(), [sdtmig], [], [pinnedDraft.Id], KernelProtocolScenario.Key(), "Pin edit checks"),
            ct);

        var previewPackId = LibraryItemId.New();
        await _scenario.Protocol.OkAsync(
            new DraftLibraryItem(tenant, previewPackId, LibraryItemKind.RulePack, "vitals-preview-checks", "Candidate Vitals Pack", RulePackJson.ToJson(collectionPack), [], KernelProtocolScenario.Key(), "Draft preview pack"),
            ct);

        var siteA = await _scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        var siteB = await _scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        foreach (var (actor, capabilities, scope) in new (Actor, string[], AuthorityScope)[]
        {
            (Actor.Person(Monitor), ["execution.query.raise", "execution.query.manage"], AuthorityScope.Study(study)),
            (Actor.Person(UnblindedPharmacist), ["enrollment.unblind"], AuthorityScope.Study(study)),
            (Actor.ServiceAccount("validation-bench"), ["validation_run.record"], AuthorityScope.Tenant()),
        })
        {
            foreach (var cap in capabilities)
            {
                await _scenario.Protocol.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), actor, cap, null, scope, _scenario.Tick(), null, false, KernelProtocolScenario.Key(), "Bench grant"),
                    ct);
            }
        }

        var enrollmentIds = new List<EnrollmentId>(20);
        for (var e = 0; e < 20; e++)
        {
            enrollmentIds.Add(await _scenario.Observations.ScreenAsync(tenant, e < 10 ? siteA : siteB, ct));
        }

        List<Enrollment> enrollments;
        await using (var readDb = fixture.CreateAdminContext())
        {
            enrollments = await readDb.Enrollments.AsNoTracking()
                .Where(e => enrollmentIds.Contains(e.Id))
                .ToListAsync(ct);
        }

        var enrollmentMap = enrollmentIds.Select(id => enrollments.Single(e => e.Id == id)).ToArray();

        // Add site-level and enrollment-level Frozen locks so ScopedAssertions.Locks() covers multi-level lock hierarchy.
        await _scenario.Protocol.OkAsync(
            await _scenario.Observations.LockAsync(tenant, study, NodeRef.For(siteB), ct, LockKind.Frozen),
            ct);
        await _scenario.Protocol.OkAsync(
            await _scenario.Observations.LockAsync(tenant, study, NodeRef.For(enrollmentIds[1]), ct, LockKind.Frozen),
            ct);

        using var monitor = Client(tenantCode, Monitor);
        var validationService = new CollectionValidationService(
            fixture.RulePacks,
            fixture.Standards,
            fixture.RuleEvaluator,
            fixture.CollectionInstanceRecords,
            fixture.Findings,
            fixture.Sender,
            fixture.Clock);
        var seededCount = 0;
        var baseInstant = fixture.Clock.UtcNow;
        var lockHash = ContentHash.Compute("{\"scope\":\"lock\"}");

        async Task SeedFormsUpToAsync(int targetTotal)
        {
            var seededAny = false;
            while (seededCount < targetTotal)
            {
                var chunkEnd = Math.Min(targetTotal, seededCount + 500);
                await using var seedDb = fixture.CreateAdminContext();
                seedDb.ChangeTracker.AutoDetectChangesEnabled = false;
                using var permit = seedDb.PermitPipelineWrites();

                var formsBatch = new List<CollectionInstance>(chunkEnd - seededCount);
                var obsBatch = new List<Observation>((chunkEnd - seededCount) * 3);
                var assertionsBatch = new List<Assertion>(chunkEnd - seededCount);
                var attestationsBatch = new List<Attestation>(32);

                for (var idx = seededCount; idx < chunkEnd; idx++)
                {
                    // Route 20% of all forms onto enrollment 0 so ListForEnrollmentAsync scales across 100 / 400 / 1,000 forms.
                    var enrollment = idx % 5 == 0 ? enrollmentMap[0] : enrollmentMap[1 + (idx % (enrollmentMap.Length - 1))];
                    var isDispense = idx % 10 == 9;
                    var specToOpen = isDispense ? "cs.dispense" : SpecId;
                    var activityId = $"visit.{idx % 20:D2}";
                    var collectedAt = baseInstant.AddSeconds(idx);
                    var openedAt = collectedAt.AddSeconds(1);

                    var form = CollectionInstance.Open(
                        CollectionInstanceId.New(),
                        enrollment,
                        version,
                        specToOpen,
                        activityId,
                        collectedAt,
                        Crc,
                        openedAt);

                    if (isDispense)
                    {
                        ObservationValue armValue = idx % 20 == 19
                            ? new MissingValue(NullFlavor.Masked)
                            : new TextValue("Arm A");
                        var armObs = Observation.Record(
                            ObservationId.New(),
                            tenant,
                            enrollment.Id,
                            enrollment.ParticipantId,
                            study,
                            armConcept,
                            armValue,
                            collectedAt,
                            "Dispensed",
                            Crc,
                            openedAt).Value!;
                        form.Join("item.arm", armObs.Id, openedAt);
                        form.Saved(openedAt);
                        obsBatch.Add(armObs);
                    }
                    else
                    {
                        // Every 10th vitals form violates SBP >= DBP (92 < 104) to populate active Error findings.
                        var invalidBp = idx % 10 == 0;
                        var sbpVal = invalidBp ? 92m : 118m + (idx % 25);
                        var dbpVal = invalidBp ? 104m : 74m + (idx % 15);

                        var sbpObs = Observation.Record(
                            ObservationId.New(),
                            tenant,
                            enrollment.Id,
                            enrollment.ParticipantId,
                            study,
                            sbpConcept,
                            Mmhg(sbpVal),
                            collectedAt,
                            "Vitals recorded",
                            Crc,
                            openedAt).Value!;
                        var dbpObs = Observation.Record(
                            ObservationId.New(),
                            tenant,
                            enrollment.Id,
                            enrollment.ParticipantId,
                            study,
                            dbpConcept,
                            Mmhg(dbpVal),
                            collectedAt,
                            "Vitals recorded",
                            Crc,
                            openedAt).Value!;
                        var hrObs = Observation.Record(
                            ObservationId.New(),
                            tenant,
                            enrollment.Id,
                            enrollment.ParticipantId,
                            study,
                            hrConcept,
                            new QuantityValue(62m + (idx % 20), "/min"),
                            collectedAt,
                            "Vitals recorded",
                            Crc,
                            openedAt).Value!;

                        form.Join(Systolic, sbpObs.Id, openedAt);
                        form.Join(Diastolic, dbpObs.Id, openedAt);
                        form.Join("item.hr", hrObs.Id, openedAt);
                        form.Saved(openedAt);
                        obsBatch.Add(sbpObs);
                        obsBatch.Add(dbpObs);
                        obsBatch.Add(hrObs);

                        if (idx % 2 == 0)
                        {
                            assertionsBatch.Add(Assertion.Verify(AssertionId.New(), sbpObs, 1, Monitor, openedAt.AddMilliseconds(10)));
                        }

                        if (idx % 4 == 0)
                        {
                            var q = Assertion.Query(AssertionId.New(), dbpObs, "Confirm diastolic BP", Monitor, openedAt.AddMilliseconds(20), 1).Value!;
                            assertionsBatch.Add(q);
                            if (idx % 8 == 0)
                            {
                                var ans = Assertion.Answer(AssertionId.New(), q, "Confirmed on source", Crc, openedAt.AddMilliseconds(30), 1).Value!;
                                assertionsBatch.Add(ans);
                            }

                            if (idx % 16 == 0)
                            {
                                assertionsBatch.Add(Assertion.Retract(AssertionId.New(), q, null, Monitor, openedAt.AddMilliseconds(40)));
                            }
                        }

                        if (idx % 25 == 0)
                        {
                            var lockAtt = Attestation.Sign(
                                AttestationId.New(),
                                tenant,
                                Actor.Person(Monitor),
                                AttestationMeaning.Approved,
                                new AttestationTarget(NodeKinds.CollectionInstance, form.Id.Value, lockHash),
                                openedAt,
                                "pwd+otp",
                                openedAt.AddMilliseconds(50),
                                "Freeze form").Value!;
                            attestationsBatch.Add(lockAtt);
                            assertionsBatch.Add(Assertion.Lock(
                                AssertionId.New(),
                                tenant,
                                LockKind.Frozen,
                                study,
                                enrollment.Id,
                                NodeRef.For(form.Id),
                                lockAtt.Id,
                                Monitor,
                                openedAt.AddMilliseconds(55)));
                        }
                    }

                    formsBatch.Add(form);
                }

                seedDb.Observations.AddRange(obsBatch);
                seedDb.CollectionInstances.AddRange(formsBatch);
                if (attestationsBatch.Count > 0)
                {
                    seedDb.Attestations.AddRange(attestationsBatch);
                }

                if (assertionsBatch.Count > 0)
                {
                    seedDb.Assertions.AddRange(assertionsBatch);
                }

                await seedDb.SaveChangesAsync(ct);
                seededCount = chunkEnd;
                seededAny = true;
            }

            if (seededAny)
            {
                await using var adminConn = new NpgsqlConnection(fixture.AdminConnectionString);
                await adminConn.OpenAsync(ct);
                await using var analyzeCmd = new NpgsqlCommand(
                    "ANALYZE kernel.observations, kernel.observation_revisions, kernel.collection_instances, kernel.collection_instance_members, kernel.attestations, kernel.assertions, kernel.validation_findings, kernel.validation_detections, kernel.enrollments, kernel.study_sites, kernel.studies, kernel.sites, kernel.concepts, kernel.protocol_versions;",
                    adminConn)
                { CommandTimeout = 0 };
                await analyzeCmd.ExecuteNonQueryAsync(ct);
            }
        }

        // Warm up JIT and pipeline once before timed tiers.
        await SeedFormsUpToAsync(500);
        _ = await fixture.CollectionInstanceRecords.ListForEnrollmentAsync(tenant, enrollmentIds[0], ct);
        using (var warmupPreviewReq = new HttpRequestMessage(
                   HttpMethod.Post,
                   new Uri($"/api/v1/kernel/studies/study:{study.Value:D}/rule-packs/library_item:{previewPackId.Value:D}/preview", UriKind.Relative)))
        {
            using var warmupResp = await monitor.SendAsync(warmupPreviewReq, ct);
            warmupResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        foreach (var tier in new[] { 500, 2_000, 5_000 })
        {
            await SeedFormsUpToAsync(tier);
            fixture.Clock.Advance(TimeSpan.FromHours(2));

            // 1. ValidateStudyCollectionsAsync (post-save outbox edit-check path; also populates active Error findings for tier).
            var swValidate = Stopwatch.StartNew();
            var valResult = await validationService.ValidateStudyCollectionsAsync(
                tenant,
                study,
                DateOnly.FromDateTime(fixture.Clock.UtcNow.UtcDateTime),
                fixture.Clock.UtcNow,
                $"bench-val-{tier}",
                "Benchmark collection validation",
                cancellationToken: ct);
            swValidate.Stop();
            valResult.IsSuccess.Should().BeTrue(valResult.Error?.Message);

            await using (var adminConn = new NpgsqlConnection(fixture.AdminConnectionString))
            {
                await adminConn.OpenAsync(ct);
                await using var analyzeFindingsCmd = new NpgsqlCommand(
                    "ANALYZE kernel.validation_findings, kernel.validation_detections;",
                    adminConn)
                { CommandTimeout = 0 };
                await analyzeFindingsCmd.ExecuteNonQueryAsync(ct);
            }

            // 2. ListForStudyAsync (Study Home work-queue hydration path).
            var beforeStudyBytes = GC.GetTotalAllocatedBytes(precise: true);
            var swStudy = Stopwatch.StartNew();
            var studyRecords = await fixture.CollectionInstanceRecords.ListForStudyAsync(tenant, study, ct);
            swStudy.Stop();
            var studyAllocMb = (GC.GetTotalAllocatedBytes(precise: true) - beforeStudyBytes) / (1024.0 * 1024.0);
            studyRecords.Should().HaveCount(tier);

            // 3. ListForEnrollmentAsync (Participant casebook summary path: 100 / 400 / 1,000 forms).
            var beforeEnrBytes = GC.GetTotalAllocatedBytes(precise: true);
            var swEnrollment = Stopwatch.StartNew();
            var enrollmentSummaries = await fixture.CollectionInstanceRecords.ListForEnrollmentAsync(tenant, enrollmentIds[0], ct);
            swEnrollment.Stop();
            var enrAllocMb = (GC.GetTotalAllocatedBytes(precise: true) - beforeEnrBytes) / (1024.0 * 1024.0);
            enrollmentSummaries.Should().HaveCount(tier / 5);

            // 4. PreviewStudyRulePackAsync HTTP endpoint (blinded caller).
            _recordsSpy!.Reset();
            var swPreview = Stopwatch.StartNew();
            using var previewReq = new HttpRequestMessage(
                HttpMethod.Post,
                new Uri($"/api/v1/kernel/studies/study:{study.Value:D}/rule-packs/library_item:{previewPackId.Value:D}/preview", UriKind.Relative));
            using var previewResp = await monitor.SendAsync(previewReq, ct);
            var previewBody = await previewResp.Content.ReadAsStringAsync(ct);
            swPreview.Stop();
            previewResp.StatusCode.Should().Be(HttpStatusCode.OK, previewBody);
            var previewCalls = _recordsSpy.ListForStudyCalls;

            output.WriteLine(
                $"TIER {tier,5} forms | ListForStudyAsync: {swStudy.Elapsed.TotalMilliseconds,8:F1} ms ({studyAllocMb,6:F1} MB) | " +
                $"ListForEnrollmentAsync ({tier / 5} forms): {swEnrollment.Elapsed.TotalMilliseconds,7:F1} ms ({enrAllocMb,5:F1} MB) | " +
                $"ValidateStudyCollectionsAsync: {swValidate.Elapsed.TotalMilliseconds,8:F1} ms | " +
                $"PreviewStudyRulePackAsync: {swPreview.Elapsed.TotalMilliseconds,8:F1} ms (ListForStudyCalls={previewCalls})");

            previewCalls.Should().Be(1, "PreviewStudyRulePackAsync must call ListForStudyAsync at most once per HTTP request");
            swStudy.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15), $"ListForStudyAsync at {tier} forms must stay well below the 30 s gateway timeout");
            swEnrollment.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10), $"ListForEnrollmentAsync at {tier / 5} forms must stay well below the 30 s gateway timeout");
            swValidate.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(25), $"ValidateStudyCollectionsAsync at {tier} forms must stay well below the 30 s gateway timeout");
            swPreview.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15), $"PreviewStudyRulePackAsync at {tier} forms must stay well below the 30 s gateway timeout");

            if (tier == 5_000)
            {
                // Verify exact end-to-end projection parity between single-form FindAsync and batch ListForStudyAsync / ListForEnrollmentAsync
                // across representative forms (locks, open/answered/retracted queries, error findings, blinded/masked items, and visit timing).
                var sampleIndices = new[] { 0, 4, 8, 9, 16, 19, 25 };
                var summaryById = enrollmentSummaries.ToDictionary(s => s.CollectionInstanceId);
                foreach (var sampleIdx in sampleIndices)
                {
                    var batchRecord = studyRecords[sampleIdx];
                    var singleRecord = await fixture.CollectionInstanceRecords.FindAsync(tenant, batchRecord.CollectionInstanceId, ct);
                    singleRecord.Should().NotBeNull();
                    batchRecord.Complete.Should().Be(singleRecord!.Complete);
                    batchRecord.OpenQueryCount.Should().Be(singleRecord.OpenQueryCount);
                    batchRecord.AnsweredQueryCount.Should().Be(singleRecord.AnsweredQueryCount);
                    batchRecord.OpenErrorFindingCount.Should().Be(singleRecord.OpenErrorFindingCount);
                    batchRecord.ReadinessBlockers.Should().Equal(singleRecord.ReadinessBlockers);
                    batchRecord.Locks.Should().Equal(singleRecord.Locks);
                    batchRecord.Assertions.Should().Equal(singleRecord.Assertions);
                    batchRecord.BlindedItemIds.Should().BeEquivalentTo(singleRecord.BlindedItemIds);
                    batchRecord.BlindedObservationIds.Should().BeEquivalentTo(singleRecord.BlindedObservationIds);
                    batchRecord.VisitTimingAssessment.Should().Be(singleRecord.VisitTimingAssessment);

                    if (summaryById.TryGetValue(batchRecord.CollectionInstanceId, out var summary))
                    {
                        summary.Complete.Should().Be(singleRecord.Complete);
                        summary.OpenQueryCount.Should().Be(singleRecord.OpenQueryCount);
                        summary.AnsweredQueryCount.Should().Be(singleRecord.AnsweredQueryCount);
                        summary.OpenErrorFindingCount.Should().Be(singleRecord.OpenErrorFindingCount);
                        summary.LockCount.Should().Be(singleRecord.Locks.Count);
                        summary.VisitTimingAssessment.Should().Be(singleRecord.VisitTimingAssessment);
                    }
                }
            }
        }
    }

    private HttpClient Client(string tenantCode, string userId)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(fixture.Clock);
                services.AddDeclaredKernelErrorsCheck();
                services.RemoveAll<ICollectionInstanceRecords>();
                _recordsSpy = new DelegatingRecordsSpy(fixture.CollectionInstanceRecords);
                services.AddSingleton<ICollectionInstanceRecords>(_recordsSpy);
                services.RemoveAll<KernelBackgroundOptions>();
                services.AddSingleton(new KernelBackgroundOptions
                {
                    RelayInterval = TimeSpan.FromHours(1),
                    ActivityInterval = TimeSpan.FromHours(1),
                });
            }));
        var client = _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
        client.Timeout = TimeSpan.FromMinutes(5);
        return client;
    }

    private async Task RelayOutboxAsync(TenantId tenant, CancellationToken ct)
    {
        for (var pass = 0; pass < 40; pass++)
        {
            await fixture.OutboxRelay.RelayBatchAsync(10_000, ct);
            await using var db = fixture.CreateAdminContext();
            var remaining = await db.OutboxMessages.AnyAsync(m => m.TenantId == tenant && m.DispatchedAt == null, ct);
            if (!remaining)
            {
                break;
            }

            await Task.Delay(20, ct);
        }
    }

    private static async Task<T> SendAsync<T>(
        HttpClient client, HttpMethod method, string path, string? reason, object? body, HttpStatusCode expected, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri($"{FormEndpoints.RoutePrefix}{path}", UriKind.Relative));
        request.Headers.Add(FormEndpoints.IdempotencyKeyHeader, KernelProtocolScenario.Key());
        if (reason is not null)
        {
            request.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode(reason));
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await client.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(expected, text);
        return JsonSerializer.Deserialize<T>(text, Json)!;
    }

    /// <summary>
    /// Counts EF Core relational SQL commands executed during the active measurement window via <see cref="DiagnosticListener"/>.
    /// </summary>
    internal sealed class EfSqlCounter : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private static readonly AsyncLocal<EfSqlCounter?> Current = new();
        private readonly ConcurrentQueue<string> _commands = new();
        private readonly IDisposable _subscription;
        private readonly List<IDisposable> _innerSubscriptions = [];
        private int _connectionsOpened;
        private volatile bool _disposed;

        private EfSqlCounter()
        {
            Current.Value = this;
            _subscription = DiagnosticListener.AllListeners.Subscribe(this);
        }

        public int Count => _commands.Count;

        public int ConnectionsOpened => Volatile.Read(ref _connectionsOpened);

        public IReadOnlyCollection<string> Commands => _commands;

        public int SelectCount => _commands.Count(c =>
            c.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
            && !c.Contains("set_config(", StringComparison.OrdinalIgnoreCase));

        public static EfSqlCounter Start() => new();

        public void Reset()
        {
            _commands.Clear();
            Interlocked.Exchange(ref _connectionsOpened, 0);
        }

        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == DbLoggerCategory.Name)
            {
                lock (_innerSubscriptions)
                {
                    _innerSubscriptions.Add(value.Subscribe(this));
                }
            }
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (_disposed || !ReferenceEquals(Current.Value, this))
            {
                return;
            }

            if (value.Key == RelationalEventId.CommandExecuted.Name
                && value.Value is CommandExecutedEventData data)
            {
                _commands.Enqueue(data.Command.CommandText);
            }
            else if (value.Key == RelationalEventId.ConnectionOpened.Name)
            {
                Interlocked.Increment(ref _connectionsOpened);
            }
        }

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }

        public void Dispose()
        {
            _disposed = true;
            if (ReferenceEquals(Current.Value, this))
            {
                Current.Value = null;
            }

            _subscription.Dispose();
            lock (_innerSubscriptions)
            {
                foreach (var sub in _innerSubscriptions)
                {
                    sub.Dispose();
                }

                _innerSubscriptions.Clear();
            }
        }
    }

    internal sealed class DelegatingRecordsSpy(ICollectionInstanceRecords inner) : ICollectionInstanceRecords
    {
        private int _findCalls;
        private int _findHeaderCalls;
        private int _findScopeStateCalls;
        private int _listRecordsCalls;
        private int _listForStudyCalls;

        public int FindCalls => Volatile.Read(ref _findCalls);
        public int FindHeaderCalls => Volatile.Read(ref _findHeaderCalls);
        public int FindScopeStateCalls => Volatile.Read(ref _findScopeStateCalls);
        public int ListRecordsForEnrollmentCalls => Volatile.Read(ref _listRecordsCalls);
        public int ListForStudyCalls => Volatile.Read(ref _listForStudyCalls);

        public void Reset()
        {
            Interlocked.Exchange(ref _findCalls, 0);
            Interlocked.Exchange(ref _findHeaderCalls, 0);
            Interlocked.Exchange(ref _findScopeStateCalls, 0);
            Interlocked.Exchange(ref _listRecordsCalls, 0);
            Interlocked.Exchange(ref _listForStudyCalls, 0);
        }

        public Task<CollectionInstanceRecord?> FindAsync(TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _findCalls);
            return inner.FindAsync(tenant, instance, cancellationToken);
        }

        public Task<CollectionInstanceRecord?> FindAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            Cadence.Kernel.Protocol.Design.ProtocolDesign? governingDesign,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _findCalls);
            return inner.FindAsync(tenant, instance, governingDesign, cancellationToken);
        }

        public Task<CollectionInstanceRecord?> FindForReaderAsync(TenantId tenant, CollectionInstanceId instance, bool unblinded, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _findCalls);
            return inner.FindForReaderAsync(tenant, instance, unblinded, cancellationToken);
        }

        public Task<CollectionInstanceRecord?> FindForReaderAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            Func<EnrollmentId, CancellationToken, ValueTask<bool>> canUnblindAsync,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _findCalls);
            return inner.FindForReaderAsync(tenant, instance, canUnblindAsync, cancellationToken);
        }

        public Task<CollectionInstanceRecord?> FindForReaderAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            Cadence.Kernel.Protocol.Design.ProtocolDesign? governingDesign,
            Func<EnrollmentId, CancellationToken, ValueTask<bool>> canUnblindAsync,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _findCalls);
            return inner.FindForReaderAsync(tenant, instance, governingDesign, canUnblindAsync, cancellationToken);
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceRecord>> FindManyAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            CancellationToken cancellationToken) =>
            inner.FindManyAsync(tenant, instances, cancellationToken);

        public Task<CollectionInstanceHeader?> FindHeaderAsync(TenantId tenant, CollectionInstanceId instance, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _findHeaderCalls);
            return inner.FindHeaderAsync(tenant, instance, cancellationToken);
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceHeader>> FindHeadersAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            CancellationToken cancellationToken = default) =>
            inner.FindHeadersAsync(tenant, instances, cancellationToken);

        public Task<CollectionQueryTarget?> FindQueryTargetAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            ObservationId? observation = null,
            string? itemId = null,
            bool checkLocks = true,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _findScopeStateCalls);
            return inner.FindQueryTargetAsync(tenant, instance, observation, itemId, checkLocks, cancellationToken);
        }

        public Task<IReadOnlyDictionary<CollectionInstanceId, CollectionInstanceQueryTarget>> FindQueryTargetsAsync(
            TenantId tenant,
            IReadOnlyCollection<CollectionInstanceId> instances,
            IReadOnlySet<EnrollmentId> unblindedEnrollments,
            CancellationToken cancellationToken = default) =>
            inner.FindQueryTargetsAsync(tenant, instances, unblindedEnrollments, cancellationToken);

        public Task<FormAttestationView?> FindAttestationAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            AttestationId attestation,
            CancellationToken cancellationToken = default) =>
            inner.FindAttestationAsync(tenant, instance, attestation, cancellationToken);

        public Task<FormAttestationView?> FindAttestationForReaderAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            AttestationId attestation,
            bool unblinded,
            ProtocolDesign? governingDesign = null,
            CancellationToken cancellationToken = default) =>
            inner.FindAttestationForReaderAsync(tenant, instance, attestation, unblinded, governingDesign, cancellationToken);

        public Task<CollectionInstanceScopeState?> FindScopeStateAsync(
            TenantId tenant,
            CollectionInstanceId instance,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _findScopeStateCalls);
            return inner.FindScopeStateAsync(tenant, instance, cancellationToken);
        }

        public Task<IReadOnlyList<CollectionRuleInput>> ListRuleInputsForEnrollmentAsync(
            TenantId tenant,
            EnrollmentId enrollment,
            CancellationToken cancellationToken = default) =>
            inner.ListRuleInputsForEnrollmentAsync(tenant, enrollment, cancellationToken);

        public Task<IReadOnlyList<CollectionInstanceSummary>> ListForEnrollmentAsync(
            TenantId tenant,
            EnrollmentId enrollment,
            CancellationToken cancellationToken) =>
            inner.ListForEnrollmentAsync(tenant, enrollment, cancellationToken);

        public Task<IReadOnlyList<CollectionInstanceRecord>> ListRecordsForEnrollmentAsync(
            TenantId tenant,
            EnrollmentId enrollment,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _listRecordsCalls);
            return inner.ListRecordsForEnrollmentAsync(tenant, enrollment, cancellationToken);
        }

        public Task<IReadOnlyList<CollectionInstanceRecord>> ListForStudyAsync(
            TenantId tenant,
            StudyId study,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _listForStudyCalls);
            return inner.ListForStudyAsync(tenant, study, cancellationToken);
        }

        public Task<IReadOnlyDictionary<ObservationId, int>> FindObservationRevisionsAsync(
            TenantId tenant,
            IReadOnlyCollection<ObservationId> observations,
            IReadOnlyCollection<CollectionInstanceId>? instances = null,
            CancellationToken cancellationToken = default) =>
            inner.FindObservationRevisionsAsync(tenant, observations, instances, cancellationToken);

        public Task<IReadOnlyDictionary<ObservationId, CollectionObservationProjection>> FindObservationProjectionsAsync(
            TenantId tenant,
            IReadOnlyCollection<ObservationId> observations,
            IReadOnlyCollection<CollectionInstanceId>? instances = null,
            CancellationToken cancellationToken = default) =>
            inner.FindObservationProjectionsAsync(tenant, observations, instances, cancellationToken);
    }
}
