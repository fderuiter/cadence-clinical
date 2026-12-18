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

public sealed partial class ExecutionFormQueryHostPostgresTests
{
    [Fact(DisplayName = "HostQuery_ScheduledSweepDigestBlindingScopeVisibilityAlertsAndSubscriptionGate")]
    [GxPRequirement("PRD-QRY-002")]
    public async Task HostQueryScheduledSweepDigestBlindingScopeVisibilityAlertsAndSubscriptionGate()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var previousClock = fixture.Clock.UtcNow;
        var baseInstant = new DateTimeOffset(2026, 7, 1, 8, 0, 0, TimeSpan.Zero); // deid-ignore: fixed historical test instant
        fixture.Clock.Set(baseInstant);
        try
        {
            var world = await SeedBlindedMultiSiteWorldAsync(ct);
            using var crcA = ClientWithSharedClock(world.Code, Crc);
            using var siteAInvestigator = ClientWithSharedClock(world.Code, "pi.sitea@execution-queries.test");
            using var monitor = ClientWithSharedClock(world.Code, Monitor);
            using var unblindedPharm = ClientWithSharedClock(world.Code, "pharm.unblinded@execution-queries.test");

            // 1. Open both a normal Systolic query and a blinded treatment-arm query at Site A.
            var t0 = baseInstant.AddMinutes(5);
            fixture.Clock.Set(t0);
            var sbpQuery = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{world.FormA:D}/queries", "Baseline SDV", new
            {
                observation_id = world.SystolicObservationA,
                revision = 1,
                text = "Verify baseline systolic value.",
                assignee = "crc.alice",
            }, HttpStatusCode.Created, ct);

            var blindedQuery = await SendAsync<FormQueryResponse>(unblindedPharm, HttpMethod.Post, $"/{world.FormA:D}/queries", "Pharmacy reconciliation", new
            {
                observation_id = world.BlindedArmObservationA,
                revision = 1,
                text = "Verify blinded treatment arm kit.",
            }, HttpStatusCode.Created, ct);

            // 2. Manual POST /queries/escalate enforces execution.query.manage (403), Idempotency-Key (422), and X-Change-Reason (422).
            var tOverdue = t0.AddDays(15);
            fixture.Clock.Set(tOverdue);
            await ExpectDeniedAsync(crcA, HttpMethod.Post, $"/queries/escalate?study_id={world.Study.Value:D}", null, ct);

            using (var escalateNoKey = new HttpRequestMessage(HttpMethod.Post, new Uri($"{FormEndpoints.RoutePrefix}/queries/escalate?study_id={world.Study.Value:D}", UriKind.Relative)))
            {
                escalateNoKey.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode("Manual SLA check"));
                using var res = await monitor.SendAsync(escalateNoKey, ct);
                res.StatusCode.Should().Be((HttpStatusCode)422);
            }

            using (var escalateNoReason = new HttpRequestMessage(HttpMethod.Post, new Uri($"{FormEndpoints.RoutePrefix}/queries/escalate?study_id={world.Study.Value:D}", UriKind.Relative)))
            {
                escalateNoReason.Headers.Add(FormEndpoints.IdempotencyKeyHeader, FolioEcrfScenario.Key());
                using var res = await monitor.SendAsync(escalateNoReason, ct);
                res.StatusCode.Should().Be((HttpStatusCode)422);
            }

            // 3. Leader-lock contention skips the scheduled sweep when another replica holds the PostgreSQL advisory lock.
            var scheduler = _sharedClockHost!.Services.GetRequiredService<FormQueryEscalationHostedService>();
            var peerLock = new KernelLeaderLock(new KernelConnectionString(fixture.ConnectionString!));
            var contendedResult = default(FormQueryEscalationSweepSummary);
            var acquiredByPeer = await peerLock.TryRunAsync(
                FormQueryEscalationHostedService.JobName,
                async innerCt =>
                {
                    contendedResult = await scheduler.RunSweepOnceAsync(innerCt);
                },
                ct);
            acquiredByPeer.Should().BeTrue();
            contendedResult!.AcquiredLeaderLock.Should().BeFalse();

            // 4. Once released, the scheduled daily sweep executes under svc:execution-query-sla, escalates both queries, and saves digests!
            var sweepSummary = await scheduler.RunSweepOnceAsync(ct);
            sweepSummary.AcquiredLeaderLock.Should().BeTrue();
            sweepSummary.EscalatedQueries.Should().BeGreaterThanOrEqualTo(2);
            sweepSummary.DigestsGenerated.Should().BeGreaterThanOrEqualTo(2);

            var escalatedRows = await SendAsync<FormQueryResponse[]>(
                unblindedPharm,
                HttpMethod.Get,
                $"/queries?study_id={world.Study.Value:D}&escalated=true&assignee=crc.alice",
                null,
                null,
                HttpStatusCode.OK,
                ct);
            escalatedRows.Select(q => q.QueryId).Should().Equal(sbpQuery.QueryId);

            // 5. Outbox relay delivers execution.FormQueryAgingDigestGenerated -> idempotent de-identified alerts to study_lead & site_investigator,
            // unconditionally redacting the blinded treatment item even when unblindedPharm is among study leads!
            await RelayOutboxAsync(world.Tenant, ct);
            var alerts = fixture.AlertDispatcher.GetSentAlerts(world.Tenant, world.Study);
            alerts.Should().HaveCount(2);

            var studyAlert = alerts.Single(a => a.StudySiteId is null);
            studyAlert.RecipientRole.Should().Be("study_lead");
            studyAlert.RecipientActorIds.Should().Contain([Monitor, "pharm.unblinded@execution-queries.test"]);
            studyAlert.Entries.Should().HaveCount(2);
            studyAlert.Entries.Should().ContainSingle(e => e.QueryId == sbpQuery.QueryId && e.ItemId == Systolic);
            studyAlert.Entries.Should().ContainSingle(e =>
                e.ItemId == FormQueryAgingDigestEntry.MaskedLiteral
                && e.QueryId == Guid.Empty
                && e.FormId == Guid.Empty);
            studyAlert.Entries.Select(e => e.ItemId).Should().NotContain(world.BlindedItemId);

            var siteAlert = alerts.Single(a => a.StudySiteId == world.SiteA);
            siteAlert.RecipientRole.Should().Be("site_investigator");
            siteAlert.RecipientActorIds.Should().Contain("pi.sitea@execution-queries.test");
            siteAlert.Entries.Should().ContainSingle(e => e.ItemId == FormQueryAgingDigestEntry.MaskedLiteral && e.QueryId == Guid.Empty);

            // Re-running the sweep on the same UTC date is idempotent and dispatches zero duplicate alerts.
            await scheduler.RunSweepOnceAsync(ct);
            await RelayOutboxAsync(world.Tenant, ct);
            fixture.AlertDispatcher.GetSentAlerts(world.Tenant, world.Study).Should().HaveCount(2);

            // 6. Scoped GET /queries/digests:
            // - Site A Investigator (site-only grant) sees ONLY Site A's digest (never the study-wide StudySiteId == null digest), with blinded entry redacted.
            var siteInvestigatorDigests = await SendAsync<FormQueryAgingDigestResponse[]>(
                siteAInvestigator, HttpMethod.Get, $"/queries/digests?study_id={world.Study.Value:D}", null, null, HttpStatusCode.OK, ct);
            siteInvestigatorDigests.Should().ContainSingle(d => d.StudySiteId == world.SiteA.Value);
            siteInvestigatorDigests.Should().NotContain(d => d.StudySiteId == null);
            siteInvestigatorDigests.Single().Entries.Should().ContainSingle(e => e.ItemId == FormQueryAgingDigestEntry.MaskedLiteral && e.QueryId == Guid.Empty);

            // - Blinded Study Monitor sees BOTH study-wide and site digests, with blinded entry redacted.
            var monitorDigests = await SendAsync<FormQueryAgingDigestResponse[]>(
                monitor, HttpMethod.Get, $"/queries/digests?study_id={world.Study.Value:D}", null, null, HttpStatusCode.OK, ct);
            monitorDigests.Should().HaveCount(2);
            monitorDigests.Single(d => d.StudySiteId == null).Entries
                .Should().ContainSingle(e => e.ItemId == FormQueryAgingDigestEntry.MaskedLiteral && e.QueryId == Guid.Empty);

            // - Unblinded Pharmacist (holds enrollment.unblind) sees unredacted blinded entry in digests!
            var unblindedDigests = await SendAsync<FormQueryAgingDigestResponse[]>(
                unblindedPharm, HttpMethod.Get, $"/queries/digests?study_id={world.Study.Value:D}", null, null, HttpStatusCode.OK, ct);
            unblindedDigests.Single(d => d.StudySiteId == null).Entries
                .Should().ContainSingle(e => e.QueryId == blindedQuery.QueryId && e.ItemId == world.BlindedItemId);

            // 7. Expiring the tenant's Capture subscription blocks manual POST /queries/escalate with 403 K.Subscription.Expired,
            // while GET /queries/digests remains readable (200 OK).
            await _scenario.OkAsync(
                new ProvisionSubscription(
                    world.Tenant,
                    SubscriptionId.New(),
                    CommercialTier.Individual,
                    SubscriptionStatus.Expired,
                    tOverdue.AddDays(-1),
                    FolioEcrfScenario.Key(),
                    "Simulate expired trial"),
                ct);

            using (var expiredEscalate = await monitor.SendAsync(
                Request(HttpMethod.Post, $"/queries/escalate?study_id={world.Study.Value:D}", "Manual SLA check after expiry", null), ct))
            {
                expiredEscalate.StatusCode.Should().Be(HttpStatusCode.Forbidden);
                (await ProblemCodeAsync(expiredEscalate, ct)).Should().Be(KernelErrors.SubscriptionExpired.Code);
            }

            (await SendAsync<FormQueryAgingDigestResponse[]>(
                monitor, HttpMethod.Get, $"/queries/digests?study_id={world.Study.Value:D}", null, null, HttpStatusCode.OK, ct))
                .Should().HaveCount(2);
        }
        finally
        {
            fixture.Clock.Set(previousClock);
        }
    }

    /// <summary>
    /// Regression checks for batch form-record projections and slim query endpoints:
    /// <list type="number">
    /// <item><c>ListQueriesAsync</c> (<c>study_id</c>) executes the exact same constant SQL query count across 4 forms and 20 forms,
    /// loads headers and observation revisions in two batch SQL queries, and invokes <see cref="ProtocolDesignDocument.Read"/> zero times.</item>
    /// <item><c>site</c> and <c>participant</c> filters narrow visible enrollments before touching <c>execution.form_queries</c> or <c>kernel.collection_instances</c>.</item>
    /// <item><c>ListQueriesAsync</c> (<c>enrollment_id</c>) and <c>ListForFormAsync</c> batch headers/revisions and deduplicate site/enrollment resolution with zero protocol parses.</item>
    /// <item><c>StepAsync</c> (<c>answer</c>, <c>reopen</c>, <c>close</c>) invokes <see cref="ProtocolDesignDocument.Read"/> zero times, and blank-item <c>RaiseAsync</c> parses protocol JSON once.</item>
    /// </list>
    /// </summary>
    [Fact(DisplayName = "HostQuery_BatchProjectionsAndSlimSteps_KeepSqlConstantAndSkipProtocolParses")]
    public async Task HostQueryBatchProjectionsAndSlimStepsKeepSqlConstantAndSkipProtocolParses()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var code = $"T-BATCH-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(
            new ProvisionTenant(tenant, code, "Batch query projection tenant", FolioEcrfScenario.Key(), FolioEcrfScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        var version = await _scenario.EffectiveVersionAsync(tenant, study, ct);

        StudySiteId siteA;
        StudySiteId siteB;
        await using (var db = fixture.CreateContext(tenant))
        {
            var sponsor = await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.SponsorId).SingleAsync(ct);
            var sA = new Site(SiteId.New(), tenant, sponsor, "SITE-BA", "Batch Alpha", "US", FolioEcrfPostgresFixture.ActorId, "Seeded");
            var sB = new Site(SiteId.New(), tenant, sponsor, "SITE-BB", "Batch Beta", "US", FolioEcrfPostgresFixture.ActorId, "Seeded");
            var linkA = new StudySite(StudySiteId.New(), tenant, study, sA.Id, "Selected", FolioEcrfPostgresFixture.ActorId, "Seeded");
            var linkB = new StudySite(StudySiteId.New(), tenant, study, sB.Id, "Selected", FolioEcrfPostgresFixture.ActorId, "Seeded");
            await fixture.SeedAsync(sA, sB, linkA, linkB);
            siteA = linkA.Id;
            siteB = linkB.Id;
        }

        var partA = await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), FolioEcrfScenario.Key(), "Participant consented"), ct);
        var partB = await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), FolioEcrfScenario.Key(), "Participant consented"), ct);
        SubjectCode.TryFrom("SUBJ-BA1", out var codeA);
        SubjectCode.TryFrom("SUBJ-BB1", out var codeB);
        var enrA = (await _scenario.OkAsync(new ScreenParticipant(tenant, EnrollmentId.New(), partA, siteA, codeA, _scenario.Tick(), FolioEcrfScenario.Key(), "Participant screened"), ct)).EnrollmentId;
        var enrB = (await _scenario.OkAsync(new ScreenParticipant(tenant, EnrollmentId.New(), partB, siteB, codeB, _scenario.Tick(), FolioEcrfScenario.Key(), "Participant screened"), ct)).EnrollmentId;

        foreach (var capability in new[] { "collection.record", "execution.query.answer" })
        {
            await _scenario.OkAsync(new IssueGrant(tenant, GrantId.New(), Actor.Person(Crc), capability, null, AuthorityScope.Study(study), _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Appoint study CRC"), ct);
        }

        foreach (var capability in new[] { "collection.record_unasked", "execution.query.raise", "execution.query.manage" })
        {
            await _scenario.OkAsync(new IssueGrant(tenant, GrantId.New(), Actor.Person(Monitor), capability, null, AuthorityScope.Study(study), _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Study monitor"), ct);
        }

        foreach (var capability in new[] { "observation.query", "observation.query.answer", "assertion.retract" })
        {
            await _scenario.OkAsync(new IssueGrant(tenant, GrantId.New(), Actor.ServiceAccount("execution-queries"), capability, null, AuthorityScope.Tenant(), _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Query mirror"), ct);
        }

        using var monitor = Client(code, Monitor);
        using var crc = Client(code, Crc);

        var subjA = new FolioEcrfScenario.Subject(tenant, study, siteA, enrA);
        var subjB = new FolioEcrfScenario.Subject(tenant, study, siteB, enrB);

        async Task<(CollectionInstanceId FormId, FormQueryResponse Query)> OpenSavedAndQueriedFormAsync(FolioEcrfScenario.Subject subject, int index)
        {
            var formId = (await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct)).CollectionInstanceId;
            var saved = await _scenario.OkAsync(Save(new Form(subject, version, formId), Value(Systolic, Mmhg(120 + (index % 20)))), ct);
            var obsId = saved.Values.Single().ObservationId.Value;
            var query = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{formId.Value:D}/queries", "SDV batch check", new
            {
                observation_id = obsId,
                revision = 1,
                text = $"Confirm systolic reading #{index}",
            }, HttpStatusCode.Created, ct);
            return (formId, query);
        }

        // Seed initial 4 forms (2 per enrollment).
        var firstFormA = await OpenSavedAndQueriedFormAsync(subjA, 1);
        await OpenSavedAndQueriedFormAsync(subjA, 2);
        await OpenSavedAndQueriedFormAsync(subjB, 3);
        await OpenSavedAndQueriedFormAsync(subjB, 4);

        // Warm up host caches/JIT once before recording exact SQL counts.
        (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}", null, null, HttpStatusCode.OK, ct))
            .Should().HaveCount(4);

        IReadOnlyList<string> sql4Forms;
        using (var reads4 = ProtocolDesignDocument.MeasureReads())
        {
            _sql.Reset();
            var list4 = await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}", null, null, HttpStatusCode.OK, ct);
            sql4Forms = _sql.Snapshot();
            list4.Should().HaveCount(4);
            reads4.Count.Should().Be(0);
        }

        sql4Forms.Count(s => s.Contains("FROM kernel.collection_instances", StringComparison.Ordinal) || s.Contains("FROM \"kernel\".\"collection_instances\"", StringComparison.Ordinal)).Should().Be(1);
        sql4Forms.Count(s => s.Contains("FROM kernel.observations", StringComparison.Ordinal) || s.Contains("FROM \"kernel\".\"observations\"", StringComparison.Ordinal)).Should().Be(1);
        sql4Forms.Count(s => !s.StartsWith("SELECT DISTINCT ON (o.id)", StringComparison.Ordinal) && s.Contains("FROM kernel.protocol_versions", StringComparison.Ordinal)).Should().Be(0);
        sql4Forms.Count(s => s.Contains("attestations", StringComparison.Ordinal)).Should().Be(0);

        // Add 16 more forms (total 20 forms: 10 on enrA, 10 on enrB) and verify SQL count stays strictly constant!
        for (var i = 5; i <= 12; i++)
        {
            await OpenSavedAndQueriedFormAsync(subjA, i);
        }

        for (var i = 13; i <= 20; i++)
        {
            await OpenSavedAndQueriedFormAsync(subjB, i);
        }

        IReadOnlyList<string> sql20Forms;
        using (var reads20 = ProtocolDesignDocument.MeasureReads())
        {
            _sql.Reset();
            var list20 = await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}", null, null, HttpStatusCode.OK, ct);
            sql20Forms = _sql.Snapshot();
            list20.Should().HaveCount(20);
            reads20.Count.Should().Be(0);
        }

        sql20Forms.Count.Should().Be(sql4Forms.Count, "study worklist SQL count is O(1) with respect to form count");
        sql20Forms.Count(s => s.Contains("FROM kernel.collection_instances", StringComparison.Ordinal) || s.Contains("FROM \"kernel\".\"collection_instances\"", StringComparison.Ordinal)).Should().Be(1);
        sql20Forms.Count(s => s.Contains("FROM kernel.observations", StringComparison.Ordinal) || s.Contains("FROM \"kernel\".\"observations\"", StringComparison.Ordinal)).Should().Be(1);
        sql20Forms.Count(s => !s.StartsWith("SELECT DISTINCT ON (o.id)", StringComparison.Ordinal) && s.Contains("FROM kernel.protocol_versions", StringComparison.Ordinal)).Should().Be(0);

        // Pre-filtering visible enrollments by site or participant short-circuits before touching form_queries or collection_instances.
        foreach (var emptyFilter in new[] { "site=SITE-MISSING", "participant=SUBJ-MISSING" })
        {
            using var filterReads = ProtocolDesignDocument.MeasureReads();
            _sql.Reset();
            var emptyResult = await SendAsync<FormQueryResponse[]>(
                monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&{emptyFilter}", null, null, HttpStatusCode.OK, ct);
            var filterSql = _sql.Snapshot();
            emptyResult.Should().BeEmpty();
            filterReads.Count.Should().Be(0);
            filterSql.Count(s => s.Contains("form_queries", StringComparison.Ordinal)).Should().Be(0);
            filterSql.Count(s => s.Contains("collection_instances", StringComparison.Ordinal)).Should().Be(0);
        }

        // Enrollment query list across 10 forms batches headers, revisions, and site/enrollment navigation with 0 protocol parses.
        using (var enrReads = ProtocolDesignDocument.MeasureReads())
        {
            _sql.Reset();
            var enrList = await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?enrollment_id={enrA.Value:D}", null, null, HttpStatusCode.OK, ct);
            var enrSql = _sql.Snapshot();
            enrList.Should().HaveCount(10);
            enrList.Should().OnlyContain(q => q.SiteCode == "SITE-BA" && q.SubjectCode == "SUBJ-BA1" && q.CollectionSpecId == SpecId);
            enrReads.Count.Should().Be(0);
            enrSql.Count(s => s.Contains("FROM kernel.collection_instances", StringComparison.Ordinal) || s.Contains("FROM \"kernel\".\"collection_instances\"", StringComparison.Ordinal)).Should().Be(1);
            enrSql.Count(s => s.Contains("FROM kernel.observations", StringComparison.Ordinal) || s.Contains("FROM \"kernel\".\"observations\"", StringComparison.Ordinal)).Should().Be(1);
            enrSql.Count(s => !s.StartsWith("SELECT DISTINCT ON (o.id)", StringComparison.Ordinal) && s.Contains("FROM kernel.protocol_versions", StringComparison.Ordinal)).Should().Be(0);
        }

        // StepAsync (answer, reopen, close) parses ProtocolDesignDocument zero times per request.
        using (var stepReads = ProtocolDesignDocument.MeasureReads())
        {
            _sql.Reset();
            var answered = await SendAsync<FormQueryResponse>(
                crc, HttpMethod.Post, $"/{firstFormA.FormId.Value:D}/queries/{firstFormA.Query.QueryId:D}/answer", "Confirmed on chart", new { text = "Matches source" }, HttpStatusCode.OK, ct);
            answered.Status.Should().Be("answered");

            var reopened = await SendAsync<FormQueryResponse>(
                monitor, HttpMethod.Post, $"/{firstFormA.FormId.Value:D}/queries/{firstFormA.Query.QueryId:D}/reopen", "Re-check cuff log", new { text = "Please double-check cuff log" }, HttpStatusCode.OK, ct);
            reopened.Status.Should().Be("open");

            await SendAsync<FormQueryResponse>(
                crc, HttpMethod.Post, $"/{firstFormA.FormId.Value:D}/queries/{firstFormA.Query.QueryId:D}/answer", "Re-confirmed", new { text = "Verified cuff log" }, HttpStatusCode.OK, ct);

            var closed = await SendAsync<FormQueryResponse>(
                monitor, HttpMethod.Post, $"/{firstFormA.FormId.Value:D}/queries/{firstFormA.Query.QueryId:D}/close", "Accepted answer", new { text = "Closed after SDV" }, HttpStatusCode.OK, ct);
            closed.Status.Should().Be("closed");

            var stepSql = _sql.Snapshot();
            stepReads.Count.Should().Be(0, "StepAsync never parses ProtocolDesignDocument");
            stepSql.Count(s => !s.StartsWith("SELECT DISTINCT ON (o.id)", StringComparison.Ordinal) && s.Contains("FROM kernel.protocol_versions", StringComparison.Ordinal)).Should().Be(0);
            stepSql.Count(s => s.Contains("attestations", StringComparison.Ordinal)).Should().Be(0);
        }

        // Blank-item RaiseAsync parses governing protocol content at most once per request.
        using var blankReads = ProtocolDesignDocument.MeasureReads();
        _sql.Reset();
        var blankRaised = await SendAsync<FormQueryResponse>(
            monitor, HttpMethod.Post, $"/{firstFormA.FormId.Value:D}/queries", "Missing diastolic", new
            {
                item_id = Diastolic,
                text = "Please enter diastolic BP or reason not done.",
            }, HttpStatusCode.Created, ct);
        blankRaised.ItemId.Should().Be(Diastolic);
        blankReads.Count.Should().Be(1, "blank-item RaiseAsync parses ProtocolDesignDocument only inside RecordUnaskedCollectionItemHandler");
    }
}
