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

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed partial class ExecutionFormMemoryQuotaCollection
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
public sealed partial class ExecutionFormProjectionPerfPostgresTests(
    FolioEcrfPostgresFixture fixture,
    ITestOutputHelper output)
    : IClassFixture<FolioEcrfPostgresFixture>, IDisposable
{
    private const string Crc = "crc@form-perf.test";
    private const string Monitor = "cra@form-perf.test";
    private const string UnblindedPharmacist = "pharmacist@form-perf.test";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    private readonly FolioEcrfScenario _scenario = new(fixture);
    private DelegatingRecordsSpy? _recordsSpy;
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    [Fact(DisplayName = "NarrowProjections_MatchFullRecords_PreserveBlindingAndLocks_AndCutSqlInPostgres")]
    public async Task NarrowProjectionsMatchFullRecordsPreserveBlindingAndLocksAndCutSqlInPostgres()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, study) = await _scenario.NewStudyAsync(ct);

        var sbpConcept = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Systolic BP", "Systolic BP.", FolioEcrfScenario.Key(), "Define concept"),
            ct);
        var armConcept = await _scenario.OkAsync(
            new DefineConcept(tenant, ConceptId.New(), ConceptOrigin.Sponsor, null, ConceptKind.BiomedicalConcept, "Randomization Arm", "Blinded treatment arm.", FolioEcrfScenario.Key(), "Define concept"),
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
        (await _scenario.CreateDraftAsync(tenant, study, version, ct, ProtocolDesignDocument.Write(design))).IsSuccess.Should().BeTrue();
        var inReview = await _scenario.OkAsync(new SubmitProtocolVersionForReview(tenant, version, FolioEcrfScenario.Key(), "Ready for review"), ct);
        var sig = await _scenario.OkAsync(_scenario.AttestCommand(tenant, AttestationMeaning.Approved, FolioEcrfScenario.Target(inReview)), ct);
        await _scenario.OkAsync(new ApproveProtocolVersion(tenant, version, sig, FolioEcrfScenario.Key(), "Approved protocol"), ct);
        var eff = EffectivityId.New();
        await _scenario.OkAsync(new DeclareEffectivity(tenant, eff, version, EffectivityScope.Study(), _scenario.Tick(), FolioEcrfScenario.Key(), "Study-wide"), ct);
        var ethicsBytes = Encoding.UTF8.GetBytes($"ethics-{Guid.CreateVersion7():N}");
        var ethics = ArtifactVersionId.New();
        await _scenario.OkAsync(
            new RegisterArtifact(
                tenant,
                ArtifactId.New(),
                ethics,
                ArtifactKind.EthicsApproval,
                study,
                "Ethics approval letter",
                new ArtifactContent(ContentHash.OfBytes(ethicsBytes), ethicsBytes.Length, "application/pdf", "blob://evidence/ethics"),
                FolioEcrfScenario.Key(),
                "Filed approval"),
            ct);
        await _scenario.OkAsync(new ChangeEffectivityStatus(tenant, eff, EffectivityStatus.Effective, _scenario.Tick(), [ethics], FolioEcrfScenario.Key(), "Made effective"), ct);

        var site = await _scenario.AddStudySiteAsync(tenant, study, ct);
        var subject = new FolioEcrfScenario.Subject(tenant, study, site, await _scenario.ScreenAsync(tenant, site, ct));
        var vitalsId = (await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick(), SpecId), ct)).CollectionInstanceId;
        var dispenseId = (await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick(), "cs.dispense"), ct)).CollectionInstanceId;

        var sbpObs = (await _scenario.OkAsync(
            Save(new Form(subject, version, vitalsId), Value(Systolic, Mmhg(126))), ct)).Values.Single().ObservationId;
        var armObs = (await _scenario.OkAsync(
            Save(new Form(subject, version, dispenseId), new CollectedValue("item.arm", new TextValue("Treatment Arm A"), 0)), ct)).Values.Single().ObservationId;

        // Place and keep a Frozen lock on enrollment to verify ScopedAssertions.ReadLocksAsync.
        var frozen = await _scenario.OkAsync(
            await _scenario.LockAsync(tenant, study, NodeRef.For(subject.Enrollment), ct, LockKind.Frozen), ct);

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

        await _scenario.OkReleaseAsync(tenant, study, frozen.LockId, ct);
        (await records.FindScopeStateAsync(tenant, vitalsId, ct))!.Locks.Should().BeEmpty();
    }

    [Fact(DisplayName = "ListForEnrollment_Across30Forms_MergesQueriesAndCutsSqlBelow28")]
    public async Task ListForEnrollmentAcross30FormsMergesQueriesAndCutsSqlBelow28()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, study, site, enrollment, version) = await SeedStudyAndActorsAsync(ct);
        var subject = new FolioEcrfScenario.Subject(tenant, study, site, enrollment);

        var formIds = new List<CollectionInstanceId>(30);
        var firstObs = ObservationId.Empty;
        var secondObs = ObservationId.Empty;
        for (var i = 0; i < 30; i++)
        {
            var opened = await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct);
            formIds.Add(opened.CollectionInstanceId);
            var saved = await _scenario.OkAsync(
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
        await _scenario.OkAsync(
            new RaiseQuery(tenant, AssertionId.New(), enrollment, firstObs, "Standalone kernel query", FolioEcrfScenario.Key(), "Kernel check", Revision: 1),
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
        var subject = new FolioEcrfScenario.Subject(tenant, study, site, enrollment);
        var formId = (await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct)).CollectionInstanceId;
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
}
