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
    [Fact(DisplayName = "HostQuery_BlankRequiredItem_KeepsFormIncompleteUntilCoordinatorRecordsValueOrReasonedMissing")]
    public async Task HostQueryBlankRequiredItemKeepsFormIncompleteUntilCoordinatorRecordsValueOrReasonedMissing()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, _, _, form, _) = await SeedAsync(ct);
        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);

        var raised = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{form:D}/queries", "Missing diastolic BP on source worksheet", new
        {
            item_id = Diastolic,
            text = "Diastolic BP is blank; please enter the source value or why it was not done.",
        }, HttpStatusCode.Created, ct);

        raised.ItemId.Should().Be(Diastolic);
        raised.ObservationId.Should().NotBeEmpty();
        raised.Revision.Should().Be(1);
        raised.CurrentRevision.Should().Be(1);
        raised.ValueChanged.Should().BeFalse();

        // Form must remain incomplete because NotAsked is not a recorded value or reasoned missing status!
        var formAfterBlankQuery = await SendAsync<FormResponse>(monitor, HttpMethod.Get, $"/{form:D}", null, null, HttpStatusCode.OK, ct);
        formAfterBlankQuery.Complete.Should().BeFalse();
        formAfterBlankQuery.MissingRequired.Should().Equal(Diastolic);
        var diastolicItem = formAfterBlankQuery.Items.Single(i => i.ItemId == Diastolic);
        diastolicItem.ObservationId.Should().Be(raised.ObservationId);
        diastolicItem.Revision.Should().Be(1);
        diastolicItem.Value.Should().Be(new MissingValue(NullFlavor.NotAsked));

        // Coordinator records a reasoned missing status (NotDone) at expected_revision = 1 -> missing_required clears and value_changed = true, while open query keeps Complete false until closed!
        await SendAsync<JsonElement>(crc, HttpMethod.Put, $"/{form:D}/values", "Confirmed not measured at visit", new
        {
            values = new[]
            {
                new { item_id = Diastolic, value = new { type = "missing", reason = "NotDone" }, expected_revision = 1 },
            },
        }, HttpStatusCode.OK, ct);

        var formAfterMissing = await SendAsync<FormResponse>(monitor, HttpMethod.Get, $"/{form:D}", null, null, HttpStatusCode.OK, ct);
        formAfterMissing.MissingRequired.Should().BeEmpty();
        formAfterMissing.Complete.Should().BeFalse("the open query blocks completeness until answered and closed");

        var queriesAfterMissing = await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/{form:D}/queries", null, null, HttpStatusCode.OK, ct);
        queriesAfterMissing.Should().ContainSingle().Which.Should().Match<FormQueryResponse>(q =>
            q.QueryId == raised.QueryId && q.Revision == 1 && q.CurrentRevision == 2 && q.ValueChanged);

        await SendAsync<FormQueryResponse>(crc, HttpMethod.Post, $"/{form:D}/queries/{raised.QueryId:D}/answer", "Confirmed not measured", new
        {
            text = "Cuff not available; marked NotDone",
        }, HttpStatusCode.OK, ct);
        await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{form:D}/queries/{raised.QueryId:D}/close", "Missingness documented", null, HttpStatusCode.OK, ct);
        (await SendAsync<FormResponse>(monitor, HttpMethod.Get, $"/{form:D}", null, null, HttpStatusCode.OK, ct)).Complete.Should().BeTrue();
    }

    /// <summary>
    /// <c>Frozen</c> blocks form value saves (<c>423</c>) while still allowing blank-item queries and query transitions;
    /// <c>Locked</c> refuses blank-item queries, recorded-item queries, and query transitions with <c>423 K.Assertion.Locked</c>.
    /// </summary>
    [Fact(DisplayName = "HostQuery_FrozenAllowsBlankAndTransitions_WhileLockedRefusesWith423")]
    public async Task HostQueryFrozenAllowsBlankAndTransitionsWhileLockedRefusesWith423()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, enrollment, form, observation) = await SeedAsync(ct);
        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);

        // Open a second complete form whose optional Comment remains blank so blank-item query refusal under Locked is also tested.
        var obsRecord = (await fixture.ObservationRecords.FindAsync(tenant, ObservationId.FromGuid(observation), ct))!;
        var study = obsRecord.StudyId;
        var formRecord = (await fixture.CollectionInstanceRecords.FindAsync(tenant, CollectionInstanceId.FromGuid(form), ct))!;
        var subject = new FolioEcrfScenario.Subject(tenant, study, formRecord.StudySiteId, enrollment);
        var openedSecond = await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct);
        await _scenario.OkAsync(
            Save(new Form(subject, formRecord.ProtocolVersionId, openedSecond.CollectionInstanceId), Value(Systolic, Mmhg(118)), Value(Diastolic, Mmhg(76))),
            ct);
        var secondForm = openedSecond.CollectionInstanceId.Value;

        var frozen = await _scenario.OkAsync(
            await _scenario.LockAsync(tenant, study, NodeRef.For(enrollment), ct, LockKind.Frozen), ct);

        // Frozen blocks value saves (423) ...
        using (var frozenSave = await crc.SendAsync(Request(HttpMethod.Put, $"/{form:D}/values", SaveReason, new
        {
            values = new[] { new { item_id = Systolic, value = new { type = "quantity", value = 126m, unit = "mm[Hg]" }, expected_revision = 1 } },
        }), ct))
        {
            frozenSave.StatusCode.Should().Be((HttpStatusCode)423);
        }

        // ... while allowing blank-item query raise, answer, and closure!
        var blankQuery = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{form:D}/queries", "Interim freeze review", new
        {
            item_id = Diastolic,
            text = "Please record diastolic blood pressure or document missingness",
        }, HttpStatusCode.Created, ct);
        var answered = await SendAsync<FormQueryResponse>(crc, HttpMethod.Post, $"/{form:D}/queries/{blankQuery.QueryId:D}/answer", "Answering under freeze", new
        {
            text = "Will mark NotDone once freeze is lifted",
        }, HttpStatusCode.OK, ct);
        answered.Status.Should().Be("answered");

        var commentQuery = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{form:D}/queries", "Optional note check", new
        {
            item_id = Comment,
            text = "Please confirm whether a positional note applies",
        }, HttpStatusCode.Created, ct);
        await SendAsync<FormQueryResponse>(crc, HttpMethod.Post, $"/{form:D}/queries/{commentQuery.QueryId:D}/answer", "Answering comment under freeze", new
        {
            text = "No positional note recorded on worksheet",
        }, HttpStatusCode.OK, ct);
        var closedUnderFreeze = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{form:D}/queries/{commentQuery.QueryId:D}/close", "Closing under freeze", null, HttpStatusCode.OK, ct);
        closedUnderFreeze.Status.Should().Be("closed");

        async Task RelayHostOutboxAsync()
        {
            var savedClock = fixture.Clock.UtcNow;
            try
            {
                if (Cadence.Kernel.Time.SystemClock.Instance.UtcNow > savedClock)
                {
                    fixture.Clock.Set(Cadence.Kernel.Time.SystemClock.Instance.UtcNow);
                }

                var relayed = await fixture.OutboxRelay.RelayBatchAsync(10_000, ct);
                relayed.Failed.Should().Be(0);
            }
            finally
            {
                fixture.Clock.Set(savedClock);
            }
        }

        // Switch from Frozen to Locked: while Diastolic is still missing and blankQuery is still open, Locked is refused with ScopeNotReady (#5466).
        await RelayHostOutboxAsync();
        await _scenario.OkReleaseAsync(tenant, study, frozen.LockId, ct);
        var prematureLock = await fixture.Sender.SendAsync(
            await _scenario.LockAsync(tenant, study, NodeRef.For(enrollment), ct, LockKind.Locked),
            cancellationToken: ct);
        prematureLock.Error!.Code.Should().Be(AssertionErrors.ScopeNotReady.Code);

        // Record required Diastolic and close the answered query, relay to kernel, then apply Locked.
        await SendAsync<JsonElement>(crc, HttpMethod.Put, $"/{form:D}/values", SaveReason, new
        {
            values = new[] { new { item_id = Diastolic, value = new { type = "missing", reason = "NotDone" }, expected_revision = 1 } },
        }, HttpStatusCode.OK, ct);
        await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{form:D}/queries/{blankQuery.QueryId:D}/close", "Resolved missing diastolic", null, HttpStatusCode.OK, ct);
        await RelayHostOutboxAsync();
        await _scenario.VerifyAndSignAsync(new Form(subject, formRecord.ProtocolVersionId, CollectionInstanceId.FromGuid(form)), ct);
        await _scenario.VerifyAndSignAsync(new Form(subject, formRecord.ProtocolVersionId, openedSecond.CollectionInstanceId), ct);

        await _scenario.OkAsync(await _scenario.LockAsync(tenant, study, NodeRef.For(enrollment), ct, LockKind.Locked), ct);

        using (var lockedReopen = await monitor.SendAsync(Request(HttpMethod.Post, $"/{form:D}/queries/{blankQuery.QueryId:D}/reopen", "Attempted reopen under lock", new
        {
            text = "Attempted reopen after lock",
        }), ct))
        {
            lockedReopen.StatusCode.Should().Be((HttpStatusCode)423);
            (await ProblemCodeAsync(lockedReopen, ct)).Should().Be(AssertionErrors.Locked.Code);
        }

        using (var lockedRaise = await monitor.SendAsync(Request(HttpMethod.Post, $"/{form:D}/queries", "Attempted raise under lock", new
        {
            observation_id = observation,
            revision = 1,
            text = "Late query",
        }), ct))
        {
            lockedRaise.StatusCode.Should().Be((HttpStatusCode)423);
            (await ProblemCodeAsync(lockedRaise, ct)).Should().Be(AssertionErrors.Locked.Code);
        }

        using var lockedBlankRaise = await monitor.SendAsync(Request(HttpMethod.Post, $"/{secondForm:D}/queries", "Attempted blank raise under lock", new
        {
            item_id = Comment,
            text = "Late blank query",
        }), ct);
        lockedBlankRaise.StatusCode.Should().Be((HttpStatusCode)423);
        (await ProblemCodeAsync(lockedBlankRaise, ct)).Should().Be(AssertionErrors.Locked.Code);
    }

    /// <summary>
    /// Study-wide query worklist (<c>GET /api/v1/execution/forms/queries?study_id=…</c>) returns queries across enrollments the
    /// caller may see, enriches site/participant metadata, supports <c>status</c>, <c>site</c>, <c>participant</c>, and
    /// <c>value_changed</c> filters, masks out enrollments at other sites for site-scoped callers, and refuses strangers (403).
    /// </summary>
    [Fact(DisplayName = "HostQuery_StudyWorklist_FiltersAndEnforcesPerEnrollmentVisibility")]
    public async Task HostQueryStudyWorklistFiltersAndEnforcesPerEnrollmentVisibility()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var code = $"T-SQ-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(
            new ProvisionTenant(tenant, code, "Study query worklist tenant", FolioEcrfScenario.Key(), FolioEcrfScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        var version = await _scenario.EffectiveVersionAsync(tenant, study, ct);

        StudySiteId siteA;
        StudySiteId siteB;
        await using (var db = fixture.CreateContext(tenant))
        {
            var sponsor = await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.SponsorId).SingleAsync(ct);
            var sA = new Site(SiteId.New(), tenant, sponsor, "SITE-A", "Alpha Clinic", "US", FolioEcrfPostgresFixture.ActorId, "Seeded");
            var sB = new Site(SiteId.New(), tenant, sponsor, "SITE-B", "Beta Clinic", "US", FolioEcrfPostgresFixture.ActorId, "Seeded");
            var linkA = new StudySite(StudySiteId.New(), tenant, study, sA.Id, "Selected", FolioEcrfPostgresFixture.ActorId, "Seeded");
            var linkB = new StudySite(StudySiteId.New(), tenant, study, sB.Id, "Selected", FolioEcrfPostgresFixture.ActorId, "Seeded");
            await fixture.SeedAsync(sA, sB, linkA, linkB);
            siteA = linkA.Id;
            siteB = linkB.Id;
        }

        var partA = await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), FolioEcrfScenario.Key(), "Participant consented"), ct);
        var partB = await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), FolioEcrfScenario.Key(), "Participant consented"), ct);
        SubjectCode.TryFrom("SUBJ-A1", out var codeA);
        SubjectCode.TryFrom("SUBJ-B1", out var codeB);
        var enrA = (await _scenario.OkAsync(new ScreenParticipant(tenant, EnrollmentId.New(), partA, siteA, codeA, _scenario.Tick(), FolioEcrfScenario.Key(), "Participant screened"), ct)).EnrollmentId;
        var enrB = (await _scenario.OkAsync(new ScreenParticipant(tenant, EnrollmentId.New(), partB, siteB, codeB, _scenario.Tick(), FolioEcrfScenario.Key(), "Participant screened"), ct)).EnrollmentId;

        // Grant CRC at Site A only, CrcSiteB at Site B only, and Monitor across the whole Study.
        foreach (var capability in new[] { "collection.record", "execution.query.answer" })
        {
            await _scenario.OkAsync(new IssueGrant(tenant, GrantId.New(), Actor.Person(Crc), capability, null, AuthorityScope.StudySite(siteA), _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Site A CRC"), ct);
            await _scenario.OkAsync(new IssueGrant(tenant, GrantId.New(), Actor.Person(CrcSiteB), capability, null, AuthorityScope.StudySite(siteB), _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Site B CRC"), ct);
        }

        foreach (var capability in new[] { "collection.record_unasked", "execution.query.raise", "execution.query.manage" })
        {
            await _scenario.OkAsync(new IssueGrant(tenant, GrantId.New(), Actor.Person(Monitor), capability, null, AuthorityScope.Study(study), _scenario.Tick(), null, false, FolioEcrfScenario.Key(), "Study monitor"), ct);
        }

        var subjA = new FolioEcrfScenario.Subject(tenant, study, siteA, enrA);
        var subjB = new FolioEcrfScenario.Subject(tenant, study, siteB, enrB);
        var formA = (await _scenario.OkAsync(Open(subjA, CollectionInstanceId.New(), _scenario.Tick()), ct)).CollectionInstanceId;
        var formB = (await _scenario.OkAsync(Open(subjB, CollectionInstanceId.New(), _scenario.Tick()), ct)).CollectionInstanceId;
        var obsA = (await _scenario.OkAsync(Save(new Form(subjA, version, formA), Value(Systolic, Mmhg(150))), ct)).Values.Single().ObservationId.Value;
        var obsB = (await _scenario.OkAsync(Save(new Form(subjB, version, formB), Value(Systolic, Mmhg(118))), ct)).Values.Single().ObservationId.Value;

        using var monitor = Client(code, Monitor);
        using var crcA = Client(code, Crc);
        using var stranger = Client(code, Stranger);

        var qA = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{formA.Value:D}/queries", "Check Site A", new
        {
            observation_id = obsA,
            revision = 1,
            text = "Confirm elevated systolic BP",
        }, HttpStatusCode.Created, ct);

        var qB = await SendAsync<FormQueryResponse>(monitor, HttpMethod.Post, $"/{formB.Value:D}/queries", "Check Site B", new
        {
            observation_id = obsB,
            revision = 1,
            text = "Confirm systolic BP",
        }, HttpStatusCode.Created, ct);

        // Site A CRC answers and corrects Site A's value -> qA becomes status=answered, value_changed=true.
        await SendAsync<FormQueryResponse>(crcA, HttpMethod.Post, $"/{formA.Value:D}/queries/{qA.QueryId:D}/answer", "Answered query", new { text = "Updated to 132" }, HttpStatusCode.OK, ct);
        await SendAsync<JsonElement>(crcA, HttpMethod.Put, $"/{formA.Value:D}/values", SaveReason, new
        {
            values = new[] { new { item_id = Systolic, value = new { type = "quantity", value = 132m, unit = "mm[Hg]" }, expected_revision = 1 } },
        }, HttpStatusCode.OK, ct);

        // Study-wide monitor sees both queries with enriched metadata.
        var allForMonitor = await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}", null, null, HttpStatusCode.OK, ct);
        allForMonitor.Select(q => (q.QueryId, q.SiteCode, q.SubjectCode, q.Status, q.ValueChanged))
            .Should().Equal(
                (qA.QueryId, "SITE-A", "SUBJ-A1", "answered", true),
                (qB.QueryId, "SITE-B", "SUBJ-B1", "open", false));

        // Server-side filters: status, site, participant, value_changed.
        (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&status=open", null, null, HttpStatusCode.OK, ct))
            .Select(q => q.QueryId).Should().Equal(qB.QueryId);
        (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&site=SITE-A", null, null, HttpStatusCode.OK, ct))
            .Select(q => q.QueryId).Should().Equal(qA.QueryId);
        (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&participant=SUBJ-B1", null, null, HttpStatusCode.OK, ct))
            .Select(q => q.QueryId).Should().Equal(qB.QueryId);
        (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&value_changed=true", null, null, HttpStatusCode.OK, ct))
            .Select(q => q.QueryId).Should().Equal(qA.QueryId);
        (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&value_changed=false", null, null, HttpStatusCode.OK, ct))
            .Select(q => q.QueryId).Should().Equal(qB.QueryId);

        // Database pagination: limit and offset slice deterministically by CreatedAt, Id.
        (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&limit=1&offset=0", null, null, HttpStatusCode.OK, ct))
            .Select(q => q.QueryId).Should().Equal(qA.QueryId);
        (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&limit=1&offset=1", null, null, HttpStatusCode.OK, ct))
            .Select(q => q.QueryId).Should().Equal(qB.QueryId);
        (await SendAsync<FormQueryResponse[]>(monitor, HttpMethod.Get, $"/queries?study_id={study.Value:D}&limit=1&offset=2", null, null, HttpStatusCode.OK, ct))
            .Should().BeEmpty();
        using (var invalidLimit = await monitor.SendAsync(Request(HttpMethod.Get, $"/queries?study_id={study.Value:D}&limit=0", null, null), ct))
        {
            invalidLimit.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // Site-scoped CRC sees ONLY Site A's enrollment queries — Site B is completely invisible!
        var visibleToSiteACrc = await SendAsync<FormQueryResponse[]>(crcA, HttpMethod.Get, $"/queries?study_id={study.Value:D}", null, null, HttpStatusCode.OK, ct);
        visibleToSiteACrc.Select(q => q.QueryId).Should().Equal(qA.QueryId);

        // Stranger with no grant in the study gets 403 Forbidden.
        using var denied = await stranger.SendAsync(Request(HttpMethod.Get, $"/queries?study_id={study.Value:D}", null, null), ct);
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
