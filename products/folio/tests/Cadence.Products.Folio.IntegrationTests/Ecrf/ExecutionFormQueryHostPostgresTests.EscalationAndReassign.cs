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
    [Fact(DisplayName = "HostQuery_EndToEnd_EscalationAutoAnswerSeparationOfDutiesAsOfLineageAndActivity")]
    [GxPRequirement("PRD-QRY-001")]
    [GxPRequirement("PRD-QRY-002")]
    public async Task HostQueryEndToEndEscalationAutoAnswerSeparationOfDutiesAsOfLineageAndActivity()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var previousClock = fixture.Clock.UtcNow;
        var baseInstant = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero); // deid-ignore: fixed historical test instant
        fixture.Clock.Set(baseInstant);
        try
        {

            var (code, tenant, enrollment, form, observation) = await SeedWithClockAndServiceGrantsAsync(ct);
            var study = (await fixture.ObservationRecords.FindAsync(tenant, ObservationId.FromGuid(observation), ct))!.StudyId;

            using var crc = ClientWithSharedClock(code, Crc);
            using var monitor = ClientWithSharedClock(code, Monitor);
            using var crcDualMonitor = ClientWithSharedClock(code, CrcSiteB);

            // Grant CrcSiteB both answer and manage at this study so we can test self-close 409 SeparationOfDuties.
            foreach (var capability in new[] { "collection.record", "execution.query.answer", "execution.query.manage", "observation.query" })
            {
                await _scenario.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), Actor.Person(CrcSiteB), capability, null, AuthorityScope.Study(study), _scenario.Tick(), null, false,
                        FolioEcrfScenario.Key(), "Dual-hatted test user"),
                    ct);
            }

            // 1. Monitor raises manual query at T0 -> owner_role=site, due_at = T0 + 14d.
            var t0 = baseInstant.AddMinutes(5);
            fixture.Clock.Set(t0);
            var raised = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{form:D}/queries", "Monitor chart audit reason", new
            {
                observation_id = observation,
                revision = 1,
                text = "Verify systolic reading against bedside monitor strip.",
            }, HttpStatusCode.Created, ct);

            raised.Origin.Should().Be("manual");
            raised.OwnerRole.Should().Be("site");
            raised.Priority.Should().Be("normal");
            raised.DueAt.Should().Be(t0.AddDays(14));
            raised.EscalatedAt.Should().BeNull();

            // Attempting to close an Open manual query fails with 409 InvalidTransition.
            using (var openClose = await monitor.SendAsync(Request(HttpMethod.Post, $"/{form:D}/queries/{raised.QueryId:D}/close", "Premature close", null), ct))
            {
                openClose.StatusCode.Should().Be(HttpStatusCode.Conflict);
                (await ProblemCodeAsync(openClose, ct)).Should().Be(FormQueryErrors.InvalidTransition.Code);
            }

            // 2. Advance IClock past 14 calendar days -> escalate and emit daily aging digest with zero PII.
            var tEscalated = t0.AddDays(14).AddHours(2);
            fixture.Clock.Set(tEscalated);
            var escalationPass = await SendAsync<FormQueryEscalationPassResponse>(
                monitor, HttpMethod.Post, $"/queries/escalate?study_id={study.Value:D}", "Daily 14-day SLA check", null, HttpStatusCode.OK, ct);
            escalationPass.EscalatedQueries.Should().Be(1);
            escalationPass.Digests.Should().HaveCount(2, "one study-wide lead digest and one site investigator digest");

            var digestsRaw = await (await monitor.SendAsync(Request(HttpMethod.Get, $"/queries/digests?study_id={study.Value:D}", null, null), ct))
                .Content.ReadAsStringAsync(ct);
            digestsRaw.Should().NotContain("participant_id");
            digestsRaw.Should().Contain(raised.QueryId.ToString("D"));

            // Worklist filters by owner, origin, priority, and escalated.
            (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&owner=site&origin=manual&priority=high&escalated=true", null, null, HttpStatusCode.OK, ct))
                .Select(q => q.QueryId).Should().Equal(raised.QueryId);
            (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&origin=system", null, null, HttpStatusCode.OK, ct))
                .Should().BeEmpty();

            // 3. CrcSiteB edits the queried observation with a verbatim change reason -> auto-answers the open manual query!
            var tEdited = t0.AddDays(15);
            fixture.Clock.Set(tEdited);
            const string verbatimEditReason = "Corrected from signed vitals flowsheet line 4";
            await SendAsync<JsonElement>(crcDualMonitor, HttpMethod.Put, $"/{form:D}/values", verbatimEditReason, new
            {
                values = new[] { new { item_id = Systolic, value = new { type = "quantity", value = 126m, unit = "mm[Hg]" }, expected_revision = 1 } },
            }, HttpStatusCode.OK, ct);

            await RelayOutboxAsync(tenant, ct);

            var afterAutoAnswer = (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/{form:D}/queries", null, null, HttpStatusCode.OK, ct)).Single();
            afterAutoAnswer.Status.Should().Be("answered");
            afterAutoAnswer.OwnerRole.Should().Be("monitor");
            afterAutoAnswer.LastAnsweredBy.Should().Be(CrcSiteB);
            afterAutoAnswer.ValueChanged.Should().BeTrue();

            // Attempting to close as CrcSiteB (the same user whose edit answered it) fails with 409 SeparationOfDuties!
            var tCloseAttempt = tEdited.AddMinutes(10);
            fixture.Clock.Set(tCloseAttempt);
            using (var selfClose = await crcDualMonitor.SendAsync(Request(HttpMethod.Post, $"/{form:D}/queries/{raised.QueryId:D}/close", "Self-close attempt", null), ct))
            {
                selfClose.StatusCode.Should().Be(HttpStatusCode.Conflict);
                (await ProblemCodeAsync(selfClose, ct)).Should().Be(FormQueryErrors.SeparationOfDuties.Code);
            }

            // Distinct monitor closes with separate closing note and change reason.
            var tClosed = tEdited.AddMinutes(20);
            fixture.Clock.Set(tClosed);
            var closed = await SendAsync<FormQueryResponse>(
                monitor,
                HttpMethod.Post,
                $"/{form:D}/queries/{raised.QueryId:D}/close",
                "SDV completed against flowsheet",
                new { text = "Accepted flowsheet correction to 126 mm[Hg]." },
                HttpStatusCode.OK,
                ct);
            closed.Status.Should().Be("closed");
            closed.Messages[^1].Text.Should().Be("Accepted flowsheet correction to 126 mm[Hg].");
            closed.Messages[^1].ReasonForChange.Should().Be("SDV completed against flowsheet");

            // Cancelling an open manual query raised in error succeeds for authorized monitor.
            var raisedInError = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{form:D}/queries", "Raised on wrong row", new
            {
                observation_id = observation,
                revision = 2,
                text = "Accidental duplicate query",
            }, HttpStatusCode.Created, ct);
            fixture.Clock.Set(tClosed.AddMinutes(5));
            var cancelled = await SendAsync<FormQueryResponse>(
                monitor,
                HttpMethod.Post,
                $"/{form:D}/queries/{raisedInError.QueryId:D}/cancel",
                "Withdrawn as duplicate",
                new { text = "Raised on wrong item row." },
                HttpStatusCode.OK,
                ct);
            cancelled.Status.Should().Be("cancelled");

            await RelayOutboxAsync(tenant, ct);

            // 4. Bitemporal as_of reads reconstruct exact historical states!
            var asOfDay5 = await SendAsync<FormQueryResponse[]>(
                monitor,
                HttpMethod.Get,
                $"/{form:D}/queries?as_of={Uri.EscapeDataString(t0.AddDays(5).ToString("O"))}",
                null,
                null,
                HttpStatusCode.OK,
                ct);
            asOfDay5.Should().ContainSingle(q => q.QueryId == raised.QueryId && q.Status == "open" && q.Priority == "normal" && q.EscalatedAt == null);

            var asOfEscalated = await SendAsync<FormQueryResponse[]>(
                monitor,
                HttpMethod.Get,
                $"/{form:D}/queries?as_of={Uri.EscapeDataString(tEscalated.AddMinutes(30).ToString("O"))}",
                null,
                null,
                HttpStatusCode.OK,
                ct);
            asOfEscalated.Should().ContainSingle(q => q.QueryId == raised.QueryId && q.Status == "open" && q.Priority == "high" && q.EscalatedAt != null);

            // 5. Kernel assertions carry TargetRevision, real AssertedBy, and verbatim ReasonForChange.
            await using (var db = fixture.CreateAdminContext())
            {
                var assertions = await db.Assertions.AsNoTracking().Where(a => a.TenantId == tenant).ToListAsync(ct);
                assertions.Should().Contain(a =>
                    a.Kind == AssertionKind.Queried
                    && a.TargetId == observation
                    && a.TargetRevision == 1
                    && a.AssertedBy == Monitor
                    && a.ReasonForChange == "Monitor chart audit reason");
                assertions.Should().Contain(a =>
                    a.Kind == AssertionKind.QueryAnswered
                    && a.TargetRevision == 2
                    && a.AssertedBy == CrcSiteB
                    && a.ReasonForChange == verbatimEditReason);
            }

            // 6. Casebook HTML export renders revision, real actor, and verbatim ReasonForChange.
            using (var casebookRes = await monitor.GetAsync(
                new Uri($"/api/v1/kernel/enrollments/enrollment:{enrollment.Value:D}/casebook?format=html", UriKind.Relative), ct))
            {
                var casebookHtml = await casebookRes.Content.ReadAsStringAsync(ct);
                casebookRes.StatusCode.Should().Be(HttpStatusCode.OK, casebookHtml);
                casebookHtml.Should().Contain("(r1)");
                casebookHtml.Should().Contain(Monitor);
                casebookHtml.Should().Contain("Monitor chart audit reason");
                casebookHtml.Should().Contain("(r2)");
                casebookHtml.Should().Contain(CrcSiteB);
                casebookHtml.Should().Contain(verbatimEditReason);
            }

            // 7. Lineage for form_query:{id} links to Enrollment and Observation, and Activity feeds include execution.FormQueryChanged!
            await _scenario.OkAsync(
                new IssueGrant(tenant, GrantId.New(), Actor.Person("auditor@execution-queries.test"), "study.read", null, AuthorityScope.Tenant(), _scenario.Tick(), null, false,
                    FolioEcrfScenario.Key(), "Tenant auditor for lineage trace"),
                ct);
            using var auditor = ClientWithSharedClock(code, "auditor@execution-queries.test");
            using (var lineageRes = await auditor.GetAsync(
                new Uri($"/api/v1/kernel/nodes/form_query:{raised.QueryId:D}/lineage?direction=Backward", UriKind.Relative), ct))
            {
                var lineageJson = await lineageRes.Content.ReadAsStringAsync(ct);
                lineageRes.StatusCode.Should().Be(HttpStatusCode.OK, lineageJson);
                lineageJson.Should().Contain($"enrollment:{enrollment.Value:D}");
                lineageJson.Should().Contain($"observation:{observation:D}");
            }

            using (var enrActivityRes = await monitor.GetAsync(
                new Uri($"/api/v1/kernel/activity?scope=enrollment:{enrollment.Value:D}", UriKind.Relative), ct))
            {
                var activityJson = await enrActivityRes.Content.ReadAsStringAsync(ct);
                enrActivityRes.StatusCode.Should().Be(HttpStatusCode.OK, activityJson);
                activityJson.Should().Contain("execution.FormQueryChanged");
            }

            using var studyActivityRes = await monitor.GetAsync(
                new Uri($"/api/v1/kernel/activity?scope=study:{study.Value:D}&family=execution", UriKind.Relative), ct);
            var studyActivityJson = await studyActivityRes.Content.ReadAsStringAsync(ct);
            studyActivityRes.StatusCode.Should().Be(HttpStatusCode.OK, studyActivityJson);
            studyActivityJson.Should().Contain("execution.FormQueryChanged");
        }
        finally
        {
            fixture.Clock.Set(previousClock);
        }
    }

    /// <summary>
    /// End-to-end verification of query assignee lifecycle, audited reassignment (<c>POST /{formId}/queries/{queryId}/reassign</c>),
    /// role-flip stale assignee clearing (manual answer, auto-answer on value edit, and reopen), bitemporal <c>assignee</c>
    /// filtering (<c>GET /queries?study_id=…&amp;assignee=…</c> current and <c>as_of</c>), and zero side-channel leakage on
    /// blinded treatment items (<c>K-AUTH-4</c>).
    /// </summary>
    [Fact(DisplayName = "HostQuery_ReassignRoleFlipAndAssigneeFilter_EnforceAuditTemporalHistoryAndBlindedSafety")]
    [GxPRequirement("PRD-QRY-001")]
    [GxPRequirement("PRD-QRY-002")]
    public async Task HostQueryReassignRoleFlipAndAssigneeFilterEnforceAuditTemporalHistoryAndBlindedSafety()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var previousClock = fixture.Clock.UtcNow;
        var baseInstant = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero); // deid-ignore: fixed historical test instant
        fixture.Clock.Set(baseInstant);
        try
        {
            var world = await SeedBlindedMultiSiteWorldAsync(ct);
            using var crcA = ClientWithSharedClock(world.Code, Crc);
            using var monitor = ClientWithSharedClock(world.Code, Monitor);
            using var unblindedPharm = ClientWithSharedClock(world.Code, "pharm.unblinded@execution-queries.test");

            // 1. Raise a standard query with initial assignee crc.alice and a blinded treatment query with assignee pharm.secret.
            var tRaise = baseInstant.AddMinutes(10);
            fixture.Clock.Set(tRaise);
            var sbpQuery = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{world.FormA:D}/queries", "Monitor baseline SDV", new
            {
                observation_id = world.SystolicObservationA,
                revision = 1,
                text = "Confirm baseline systolic BP.",
                assignee = "crc.alice",
            }, HttpStatusCode.Created, ct);
            sbpQuery.Assignee.Should().Be("crc.alice");
            sbpQuery.OwnerRole.Should().Be("site");

            var blindedQuery = await SendAsync<FormQueryResponse>(unblindedPharm, HttpMethod.Post, $"/{world.FormA:D}/queries", "Pharmacy kit check", new
            {
                observation_id = world.BlindedArmObservationA,
                revision = 1,
                text = "Confirm randomized arm kit.",
                assignee = "pharm.secret",
            }, HttpStatusCode.Created, ct);
            blindedQuery.Assignee.Should().Be("pharm.secret");

            // 2. Reassignment requires execution.query.manage, Idempotency-Key (422), and X-Change-Reason (422).
            await ExpectDeniedAsync(crcA, HttpMethod.Post, $"/{world.FormA:D}/queries/{sbpQuery.QueryId:D}/reassign", new { assignee = "crc.bob" }, ct);

            using (var missingKeyReq = new HttpRequestMessage(HttpMethod.Post, new Uri($"{FormEndpoints.RoutePrefix}/{world.FormA:D}/queries/{sbpQuery.QueryId:D}/reassign", UriKind.Relative))
            {
                Content = JsonContent.Create(new { assignee = "crc.bob" }),
            })
            {
                missingKeyReq.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode("Query handoff"));
                using var missingKeyRes = await monitor.SendAsync(missingKeyReq, ct);
                missingKeyRes.StatusCode.Should().Be((HttpStatusCode)422);
            }

            using (var missingReasonReq = new HttpRequestMessage(HttpMethod.Post, new Uri($"{FormEndpoints.RoutePrefix}/{world.FormA:D}/queries/{sbpQuery.QueryId:D}/reassign", UriKind.Relative))
            {
                Content = JsonContent.Create(new { assignee = "crc.bob" }),
            })
            {
                missingReasonReq.Headers.Add(FormEndpoints.IdempotencyKeyHeader, FolioEcrfScenario.Key());
                using var missingReasonRes = await monitor.SendAsync(missingReasonReq, ct);
                missingReasonRes.StatusCode.Should().Be((HttpStatusCode)422);
            }

            // 3. Valid audited reassignment updates assignee and appends bitemporal period + Reassigned message.
            var tReassign = tRaise.AddHours(1);
            fixture.Clock.Set(tReassign);
            var reassigned = await SendAsync<FormQueryResponse>(
                monitor,
                HttpMethod.Post,
                $"/{world.FormA:D}/queries/{sbpQuery.QueryId:D}/reassign",
                "Coordinator shift handoff",
                new { assignee = "crc.bob", text = "Handed off to evening coordinator." },
                HttpStatusCode.OK,
                ct);
            reassigned.Assignee.Should().Be("crc.bob");
            reassigned.Messages[^1].Kind.Should().Be("reassigned");
            reassigned.Messages[^1].Text.Should().Be("Handed off to evening coordinator.");
            reassigned.Messages[^1].ReasonForChange.Should().Be("Coordinator shift handoff");

            // 4. Server-side assignee filter works on current and historical as_of reads WITHOUT leaking blinded assignees.
            (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={world.Study.Value:D}&assignee=crc.bob", null, null, HttpStatusCode.OK, ct))
                .Select(q => q.QueryId).Should().Equal(sbpQuery.QueryId);
            (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={world.Study.Value:D}&assignee=crc.alice", null, null, HttpStatusCode.OK, ct))
                .Should().BeEmpty();
            (await SendAsync<FormQueryResponse[]>(
                monitor,
                HttpMethod.Get,
                $"/queries?study_id={world.Study.Value:D}&assignee=crc.alice&as_of={Uri.EscapeDataString(tRaise.AddMinutes(15).ToString("O"))}",
                null,
                null,
                HttpStatusCode.OK,
                ct))
                .Select(q => q.QueryId).Should().Equal(sbpQuery.QueryId);

            // Blinded monitor probing assignee=pharm.secret gets 0 rows (both current and as_of), whereas unblinded pharmacist gets blindedQuery!
            (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={world.Study.Value:D}&assignee=pharm.secret", null, null, HttpStatusCode.OK, ct))
                .Should().BeEmpty();
            (await SendAsync<FormQueryResponse[]>(
                monitor,
                HttpMethod.Get,
                $"/queries?study_id={world.Study.Value:D}&assignee=pharm.secret&as_of={Uri.EscapeDataString(tRaise.AddMinutes(15).ToString("O"))}",
                null,
                null,
                HttpStatusCode.OK,
                ct))
                .Should().BeEmpty();
            (await SendAsync<FormQueryResponse[]>(unblindedPharm, HttpMethod.Get, $"/queries?study_id={world.Study.Value:D}&assignee=pharm.secret", null, null, HttpStatusCode.OK, ct))
                .Select(q => q.QueryId).Should().Equal(blindedQuery.QueryId);

            // 5. Answering without replacement assignee flips Site -> Monitor and clears stale crc.bob.
            var tAnswer = tReassign.AddHours(1);
            fixture.Clock.Set(tAnswer);
            var answered = await SendAsync<FormQueryResponse>(
                crcA,
                HttpMethod.Post,
                $"/{world.FormA:D}/queries/{sbpQuery.QueryId:D}/answer",
                "Checked source chart",
                new { text = "Confirmed on source." },
                HttpStatusCode.OK,
                ct);
            answered.OwnerRole.Should().Be("monitor");
            answered.Assignee.Should().BeNull();

            // Reopening with replacement assignee crc.carol sets Assignee = crc.carol on Monitor -> Site flip.
            var tReopen = tAnswer.AddHours(1);
            fixture.Clock.Set(tReopen);
            var reopened = await SendAsync<FormQueryResponse>(
                monitor,
                HttpMethod.Post,
                $"/{world.FormA:D}/queries/{sbpQuery.QueryId:D}/reopen",
                "Please re-check cuff log",
                new { text = "Cuff log lists 134 mm[Hg].", assignee = "crc.carol" },
                HttpStatusCode.OK,
                ct);
            reopened.OwnerRole.Should().Be("site");
            reopened.Assignee.Should().Be("crc.carol");

            // Editing the queried value auto-answers via outbox and clears stale site assignee crc.carol!
            var tEdit = tReopen.AddHours(1);
            fixture.Clock.Set(tEdit);
            await SendAsync<JsonElement>(crcA, HttpMethod.Put, $"/{world.FormA:D}/values", "Corrected from cuff log", new
            {
                values = new[] { new { item_id = Systolic, value = new { type = "quantity", value = 134m, unit = "mm[Hg]" }, expected_revision = 1 } },
            }, HttpStatusCode.OK, ct);
            await RelayOutboxAsync(world.Tenant, ct);

            var afterAutoAnswer = (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/{world.FormA:D}/queries", null, null, HttpStatusCode.OK, ct))
                .Single(q => q.QueryId == sbpQuery.QueryId);
            afterAutoAnswer.Status.Should().Be("answered");
            afterAutoAnswer.OwnerRole.Should().Be("monitor");
            afterAutoAnswer.Assignee.Should().BeNull();
        }
        finally
        {
            fixture.Clock.Set(previousClock);
        }
    }
}
