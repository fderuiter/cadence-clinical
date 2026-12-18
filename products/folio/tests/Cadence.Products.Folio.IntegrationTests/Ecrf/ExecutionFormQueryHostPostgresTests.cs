using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Navigation;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Activity;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

/// <summary>
/// Execution's query endpoints through the real kernel host on PostgreSQL (#5461): a gateway-signed monitor raises a query
/// on the value a coordinator entered, the coordinator answers and corrects it, and the monitor sees that the value changed
/// and closes the query. Each role is held to its grants, so a coordinator cannot close a query and a stranger sees none.
/// Skipped unless <c>CADENCE_TEST_POSTGRES</c> is set.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class ExecutionFormQueryHostPostgresTests(FolioEcrfPostgresFixture fixture)
    : IClassFixture<FolioEcrfPostgresFixture>, IDisposable
{
    private const string Crc = "crc@execution-queries.test";
    private const string CrcSiteB = "crc-b@execution-queries.test";
    private const string Monitor = "cra@execution-queries.test";
    private const string Stranger = "stranger@execution-queries.test";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, AllowOutOfOrderMetadataProperties = true };

    private readonly FolioEcrfScenario _scenario = new(fixture);
    private readonly SqlCommandCollector _sql = new();
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _sharedClockHost;

    public void Dispose()
    {
        _host?.Dispose();
        _sharedClockHost?.Dispose();
        _sql.Dispose();
    }

    /// <summary>
    /// The monitor raises a query on revision 1 of the systolic value; the coordinator answers and then corrects the value
    /// to revision 2, so the query shows the value changed; the monitor closes it. The enrollment's list shows the same
    /// query, and a query on the stale revision is refused with its stable code.
    /// </summary>
    [Fact(DisplayName = "HostQuery_RaiseAnswerCorrectClose_ShowsTheValueChanged")]
    public async Task HostQueryRaiseAnswerCorrectCloseShowsTheValueChanged()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, _, enrollment, form, observation) = await SeedAsync(ct);
        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);

        var raised = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{form:D}/queries", "Source data verification", new
        {
            observation_id = observation,
            revision = 1,
            text = "Please confirm against the source",
        }, HttpStatusCode.Created, ct);
        raised.Should().Match<FormQueryResponse>(q =>
            q.Status == "open" && q.ItemId == Systolic && q.Revision == 1 && q.CurrentRevision == 1 && !q.ValueChanged && q.RaisedBy == Monitor);

        await SendAsync<FormQueryResponse>(crc, HttpMethod.Post, $"/{form:D}/queries/{raised.QueryId:D}/answer", "Answering the query", new
        {
            text = "Transcription error; corrected to 128",
        }, HttpStatusCode.OK, ct);
        await SendAsync<JsonElement>(crc, HttpMethod.Put, $"/{form:D}/values", SaveReason, new
        {
            values = new[] { new { item_id = Systolic, value = new { type = "quantity", value = 128m, unit = "mm[Hg]" }, expected_revision = 1 } },
        }, HttpStatusCode.OK, ct);

        var listed = await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/{form:D}/queries", null, null, HttpStatusCode.OK, ct);
        listed.Should().ContainSingle().Which.Should().Match<FormQueryResponse>(q =>
            q.Status == "answered" && q.Revision == 1 && q.CurrentRevision == 2 && q.ValueChanged);

        using (var stale = await monitor.SendAsync(Request(HttpMethod.Post, $"/{form:D}/queries", "Source data verification", new
        {
            observation_id = observation,
            revision = 1,
            text = "Please confirm again",
        }), ct))
        {
            stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await ProblemCodeAsync(stale, ct)).Should().Be("M.Execution.Query.RevisionStale");
        }

        var closed = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{form:D}/queries/{raised.QueryId:D}/close", "The correction settles it", null, HttpStatusCode.OK, ct);
        closed.Status.Should().Be("closed");
        closed.Messages.Select(m => m.Kind).Should().Equal("raised", "answered", "closed");
        closed.Messages[^1].Text.Should().Be("The correction settles it");

        var forEnrollment = await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?enrollment_id={enrollment.Value:D}", null, null, HttpStatusCode.OK, ct);
        forEnrollment.Should().ContainSingle().Which.Should().Match<FormQueryResponse>(q => q.QueryId == raised.QueryId && q.Status == "closed" && q.ValueChanged);
    }

    /// <summary>
    /// End-to-end kernel search with <c>ExecutionSearchContributor</c>: verifies GIN index creation and <c>EXPLAIN</c>
    /// index scans on <c>execution.form_queries</c> and <c>execution.form_query_messages</c>, cross-tenant RLS isolation,
    /// and non-confirming site/blinding/finding visibility filtering across enrollments, observations, form queries,
    /// and validation findings.
    /// </summary>
    [Fact(DisplayName = "HostKernelSearch_IndexesFormQueriesWithGinPlans_AndEnforcesVisibility")]
    [KernelRule("K-ID-2")]
    [KernelRule("K-ID-8")]
    [KernelRule("K-AUTH-4")]
    public async Task HostKernelSearchIndexesFormQueriesWithGinPlansAndEnforcesVisibility()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        const string unblindedPharm = "pharm.unblinded@execution-queries.test";

        await using (var adminDb = fixture.CreateAdminContext())
        {
            var execIndexes = await adminDb.Database
                .SqlQueryRaw<string>("SELECT indexname AS \"Value\" FROM pg_indexes WHERE schemaname = 'execution' AND indexname LIKE 'ix_%_search'")
                .ToListAsync(ct);
            execIndexes.Should().BeEquivalentTo(
                Cadence.Products.Folio.Ecrf.Infrastructure.ExecutionSearchSql.Sources.Select(s => s.IndexName).Distinct());

            var conn = adminDb.Database.GetDbConnection();
            await conn.OpenAsync(ct);
            await using (var off = conn.CreateCommand())
            {
                off.CommandText = "SET enable_seqscan = off";
                await off.ExecuteNonQueryAsync(ct);
            }

            foreach (var source in Cadence.Products.Folio.Ecrf.Infrastructure.ExecutionSearchSql.Sources)
            {
                await using var explain = conn.CreateCommand();
                explain.CommandText = $"""
                    EXPLAIN SELECT {source.QueryId}
                    FROM {source.From}
                    WHERE {source.Document} @@ to_tsquery('simple'::regconfig, 'x:*')
                    """;
                var plan = new StringBuilder();
                await using var reader = await explain.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    plan.AppendLine(reader.GetString(0));
                }

                plan.ToString().Should().Contain(source.IndexName, $"Execution source {source.Name} should use its GIN index");
            }
        }

        var world = await SeedBlindedMultiSiteWorldAsync(ct);
        var otherWorld = await SeedBlindedMultiSiteWorldAsync(ct);

        using var crc = Client(world.Code, Crc);
        using var monitor = Client(world.Code, Monitor);
        using var pharm = Client(world.Code, unblindedPharm);
        using var stranger = Client(world.Code, Stranger);
        using var otherPharm = Client(otherWorld.Code, unblindedPharm);

        var openQuery = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{world.FormA:D}/queries", "Verify vital sign", new
        {
            observation_id = world.SystolicObservationA,
            revision = 1,
            text = "Verify systolic reading cuff7742 tiebreak88",
        }, HttpStatusCode.Created, ct);
        await SendAsync<FormQueryResponse>(crc, HttpMethod.Post, $"/{world.FormA:D}/queries/{openQuery.QueryId:D}/answer", "Verify vital sign", new
        {
            text = "Aligned systolic reading arm9910 tiebreak88",
        }, HttpStatusCode.OK, ct);

        var blindedQuery = await SendAsync<FormQueryResponse>(pharm, HttpMethod.Post, $"/{world.FormA:D}/queries", "Verify randomized kit", new
        {
            observation_id = world.BlindedArmObservationA,
            revision = 1,
            text = "Confirm randomized kit allocation kit9981",
        }, HttpStatusCode.Created, ct);

        await RelayOutboxAsync(world.Tenant, ct);

        var pack = await _scenario.OkAsync(
            new Cadence.Kernel.Standards.DraftLibraryItem(
                world.Tenant,
                Cadence.Kernel.Standards.LibraryItemId.New(),
                Cadence.Kernel.Standards.LibraryItemKind.RulePack,
                "search-vis-pack",
                "Search visibility pack",
                Cadence.Rules.Packs.RulePackJson.ToJson(Cadence.TestSupport.Kernel.Rules.SampleRulePacks.Sample()),
                [],
                FolioEcrfScenario.Key(),
                "Drafted search rule pack"),
            ct);
        var packAttestation = await _scenario.OkAsync(
            new Attest(
                world.Tenant,
                AttestationId.New(),
                Cadence.Kernel.Trust.AttestationMeaning.Approved,
                new Cadence.Kernel.Trust.AttestationTarget(NodeKinds.LibraryItem, pack.Id.Value, pack.ContentHash),
                _scenario.Tick(),
                "pwd+otp",
                FolioEcrfScenario.Key(),
                "Approved search rule pack"),
            ct);
        await _scenario.OkAsync(
            new Cadence.Kernel.Standards.ApproveLibraryItem(
                world.Tenant,
                pack.Id,
                packAttestation,
                FolioEcrfScenario.Key(),
                "Released search rule pack"),
            ct);
        var runAt = _scenario.Tick();
        await _scenario.OkAsync(
            new Cadence.Kernel.Validation.RecordValidationRun(
                world.Tenant,
                Cadence.Kernel.Validation.ValidationRunId.New(),
                world.Study,
                Cadence.Kernel.Validation.ValidationStage.Collection,
                [pack.Id],
                new DateOnly(2026, 10, 20),
                null,
                null,
                null,
                [],
                [SpecId],
                runAt.AddSeconds(-1),
                runAt,
                [
                    new Cadence.Kernel.Validation.ValidationDetection(
                        "search-vis-pack",
                        "DEV-2026-SITEA",
                        1,
                        Cadence.Kernel.Validation.ValidationSeverity.Error,
                        new Cadence.Kernel.Validation.FindingTarget(
                            Cadence.Kernel.Validation.FindingTargetKind.Observation,
                            SpecId,
                            NodeRef.For(ObservationId.FromGuid(world.SystolicObservationA)).ToString(),
                            Systolic),
                        "Site A systolic deviation fnd7701.",
                        null,
                        [new Cadence.Kernel.Validation.ObservedVariable(Systolic, "128")]),
                    new Cadence.Kernel.Validation.ValidationDetection(
                        "search-vis-pack",
                        "DEV-2026-SITEB",
                        1,
                        Cadence.Kernel.Validation.ValidationSeverity.Error,
                        new Cadence.Kernel.Validation.FindingTarget(
                            Cadence.Kernel.Validation.FindingTargetKind.DesignElement,
                            SpecId,
                            NodeRef.For(world.SiteB).ToString(),
                            Systolic),
                        "Site B enrollment deviation fnd7701.",
                        null,
                        []),
                    new Cadence.Kernel.Validation.ValidationDetection(
                        "search-vis-pack",
                        "DEV-2026-BLIND",
                        1,
                        Cadence.Kernel.Validation.ValidationSeverity.Error,
                        new Cadence.Kernel.Validation.FindingTarget(
                            Cadence.Kernel.Validation.FindingTargetKind.DatasetRecord,
                            SpecId,
                            world.FormA.ToString("D"),
                            world.BlindedItemId),
                        "Blinded arm discrepancy fnd7701.",
                        null,
                        [new Cadence.Kernel.Validation.ObservedVariable(world.BlindedItemId, "ACTIVE_DRUG_200MG")]),
                ],
                FolioEcrfScenario.Key(),
                "Recorded search validation run"),
            ct);

        static async Task<JsonElement[]> SearchHitsAsync(HttpClient client, string q, CancellationToken token)
        {
            using var res = await client.GetAsync(new Uri($"/api/v1/kernel/search?q={Uri.EscapeDataString(q)}&limit=50", UriKind.Relative), token);
            var body = await res.Content.ReadAsStringAsync(token);
            res.StatusCode.Should().Be(HttpStatusCode.OK, body);
            using var doc = JsonDocument.Parse(body);
            return [.. doc.RootElement.EnumerateArray().Select(e => e.Clone())];
        }

        var openQueryCode = $"QRY-{openQuery.QueryId.ToString("N")[^8..].ToUpperInvariant()}";
        var pharmByQryCode = await SearchHitsAsync(pharm, openQueryCode, ct);
        var exactQueryHit = pharmByQryCode.Should().ContainSingle(h =>
            h.GetProperty("kind").GetString() == NodeKinds.FormQuery
            && h.GetProperty("exact_code").GetBoolean()).Subject;
        exactQueryHit.GetProperty("title").GetString().Should().Be($"Query on {Systolic} (Answered)");

        var otherTenantByCode = await SearchHitsAsync(otherPharm, openQueryCode, ct);
        otherTenantByCode.Should().BeEmpty("RLS isolates execution.form_queries across tenants");

        (await SearchHitsAsync(crc, "SUBJ-A1", ct)).Should().ContainSingle(h => h.GetProperty("kind").GetString() == NodeKinds.Enrollment);
        (await SearchHitsAsync(crc, "SUBJ-B1", ct)).Should().BeEmpty();
        (await SearchHitsAsync(monitor, "SUBJ-B1", ct)).Should().ContainSingle(h => h.GetProperty("kind").GetString() == NodeKinds.Enrollment);
        (await SearchHitsAsync(stranger, "SUBJ-A1", ct)).Should().BeEmpty();

        (await SearchHitsAsync(pharm, "ACTIVE_DRUG_200MG", ct)).Should().Contain(h => h.GetProperty("kind").GetString() == NodeKinds.Observation);
        (await SearchHitsAsync(monitor, "ACTIVE_DRUG_200MG", ct)).Should().BeEmpty();
        (await SearchHitsAsync(crc, "ACTIVE_DRUG_200MG", ct)).Should().BeEmpty();

        (await SearchHitsAsync(pharm, "kit9981", ct)).Should().ContainSingle(h =>
            h.GetProperty("kind").GetString() == NodeKinds.FormQuery
            && h.GetProperty("ref").GetString()!.StartsWith($"form_query:{blindedQuery.QueryId:D}", StringComparison.Ordinal));
        (await SearchHitsAsync(monitor, "kit9981", ct)).Should().BeEmpty();
        (await SearchHitsAsync(crc, "kit9981", ct)).Should().BeEmpty();
        (await SearchHitsAsync(crc, "cuff7742", ct)).Should().ContainSingle(h =>
            h.GetProperty("kind").GetString() == NodeKinds.FormQuery
            && h.GetProperty("title").GetString() == "Verify systolic reading cuff7742 tiebreak88");
        (await SearchHitsAsync(crc, "arm9910", ct)).Should().ContainSingle(h =>
            h.GetProperty("kind").GetString() == NodeKinds.FormQuery
            && h.GetProperty("title").GetString() == "Aligned systolic reading arm9910 tiebreak88");
        var tiedMessageHit = (await SearchHitsAsync(crc, "tiebreak88", ct)).Should().ContainSingle(h =>
            h.GetProperty("kind").GetString() == NodeKinds.FormQuery).Subject;
        tiedMessageHit.GetProperty("exact_code").GetBoolean().Should().BeFalse();
        tiedMessageHit.GetProperty("title").GetString().Should().Be("Verify systolic reading cuff7742 tiebreak88");

        var pharmFindings = await SearchHitsAsync(pharm, "fnd7701", ct);
        pharmFindings.Select(h => h.GetProperty("code").GetString()).Should().BeEquivalentTo("DEV-2026-SITEA", "DEV-2026-SITEB", "DEV-2026-BLIND");

        var monitorFindings = await SearchHitsAsync(monitor, "fnd7701", ct);
        monitorFindings.Select(h => h.GetProperty("code").GetString()).Should().BeEquivalentTo("DEV-2026-SITEA", "DEV-2026-SITEB");

        var crcFindings = await SearchHitsAsync(crc, "fnd7701", ct);
        crcFindings.Select(h => h.GetProperty("code").GetString()).Should().Equal("DEV-2026-SITEA");

        (await SearchHitsAsync(stranger, "fnd7701", ct)).Should().BeEmpty();
    }

    /// <summary>
    /// Each role keeps to its grants: the coordinator may answer but neither raise nor close (403), and a caller with no
    /// grant at the study site can neither list the form's queries nor the enrollment's (403) nor answer one (403).
    /// </summary>
    [Fact(DisplayName = "HostQuery_RolesFailClosed")]
    public async Task HostQueryRolesFailClosed()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, _, enrollment, form, observation) = await SeedAsync(ct);
        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);
        using var stranger = Client(code, Stranger);
        var raised = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{form:D}/queries", "Source data verification", new
        {
            observation_id = observation,
            revision = 1,
            text = "Please confirm against the source",
        }, HttpStatusCode.Created, ct);

        await ExpectDeniedAsync(crc, HttpMethod.Post, $"/{form:D}/queries", new { observation_id = observation, revision = 1, text = "Raised by the site" }, ct);
        await ExpectDeniedAsync(crc, HttpMethod.Post, $"/{form:D}/queries/{raised.QueryId:D}/close", null, ct);
        await ExpectDeniedAsync(stranger, HttpMethod.Post, $"/{form:D}/queries/{raised.QueryId:D}/answer", new { text = "Not mine to answer" }, ct);
        foreach (var path in new[] { $"/{form:D}/queries", $"/queries?enrollment_id={enrollment.Value:D}" })
        {
            using var hidden = await stranger.SendAsync(Request(HttpMethod.Get, path, null, null), ct);
            hidden.StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }

        var unchanged = await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/{form:D}/queries", null, null, HttpStatusCode.OK, ct);
        unchanged.Should().ContainSingle().Which.Status.Should().Be("open");
    }
}
