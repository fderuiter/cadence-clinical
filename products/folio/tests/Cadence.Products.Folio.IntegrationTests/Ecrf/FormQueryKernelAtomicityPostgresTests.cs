using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.References;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

/// <summary>
/// A form query step and the kernel assertion that states it are saved together or not at all (CAD-3295, K-TX-1, K-TX-2),
/// against a real PostgreSQL server as the application role. Failures are raised by PostgreSQL itself, by a trigger scoped
/// to one test's tenant, so the tests hold whichever way the command path is composed.
/// </summary>
[Trait("Category", "Integration")]
public sealed class FormQueryKernelAtomicityPostgresTests(FolioEcrfPostgresFixture fixture)
    : IClassFixture<FolioEcrfPostgresFixture>
{
    private const string Reason = "Source document review";
    private const string Site = "crc@query-atomicity.test";
    private const string OtherSite = "crc2@query-atomicity.test";
    private const string InjectedFailure = "CAD-3295 injected failure";

    /// <summary>Every command that states a kernel assertion for a form query.</summary>
    public enum QueryStep
    {
        Raise,
        RaiseBySystem,
        Answer,
        AutoAnswer,
        ReopenAnswered,
        ReopenClosed,
        Close,
        CloseBySystem,
        Cancel,
    }

    /// <summary>Where PostgreSQL fails the save.</summary>
    public enum FailurePoint
    {
        /// <summary>The form query's own rows are refused.</summary>
        FormQueryWrite,

        /// <summary>The kernel assertion's row is refused.</summary>
        AssertionWrite,

        /// <summary>Every row is written, then the commit is refused.</summary>
        Commit,
    }

    /// <summary>Every step at every failure point.</summary>
    public static TheoryData<QueryStep, FailurePoint> StepsAndFailurePoints
    {
        get
        {
            var data = new TheoryData<QueryStep, FailurePoint>();
            foreach (var step in Enum.GetValues<QueryStep>())
            {
                foreach (var point in Enum.GetValues<FailurePoint>())
                {
                    data.Add(step, point);
                }
            }

            return data;
        }
    }

    [Theory(DisplayName = "FormQueryStep_WhenTheSaveFails_KeepsNeitherRecord_AndTheRetrySavesBothOnce")]
    [MemberData(nameof(StepsAndFailurePoints))]
    [KernelRule("K-TX-1")]
    [KernelRule("K-TX-2")]
    [KernelRule("K-TX-3")]
    public async Task FormQueryStepWhenTheSaveFailsKeepsNeitherRecordAndTheRetrySavesBothOnce(QueryStep step, FailurePoint point)
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var prepared = await PrepareAsync(step, ct);
        var before = await RowCountsAsync(prepared.Tenant, ct);
        var assertionsBefore = await AssertionIdsAsync(prepared.Tenant, ct);

        await using (await FailAsync(prepared.Tenant, point, ct))
        {
            var send = () => SendAsAsync(prepared.Actor, prepared.Command, ct);
            (await send.Should().ThrowAsync<Exception>()).Which.GetBaseException().Message.Should().Contain(InjectedFailure);
        }

        (await RowCountsAsync(prepared.Tenant, ct)).Should().BeEquivalentTo(
            before, "a step that was not saved leaves no query, assertion, audit, event, lineage or idempotency row");

        var saved = await SendAsAsync(prepared.Actor, prepared.Command, ct);
        saved.Error.Should().BeNull("the same key may be sent again after a failure");
        saved.Replayed.Should().BeFalse();
        var after = await RowCountsAsync(prepared.Tenant, ct);
        after["kernel.assertions"].Should().Be(before["kernel.assertions"] + 1, "one step states one assertion");
        await AssertKernelAgreesAsync(prepared.Tenant, prepared.QueryId, ct);
        await AssertOneActivityAsync(prepared, assertionsBefore, ct);

        var replayed = await SendAsAsync(prepared.Actor, prepared.Command, ct);
        replayed.Replayed.Should().BeTrue();
        replayed.Value!.Status.Should().Be(saved.Value!.Status);
        (await RowCountsAsync(prepared.Tenant, ct)).Should().BeEquivalentTo(after, "a replay writes nothing");

        await RelayAsync(ct);
        (await AssertionIdsAsync(prepared.Tenant, ct)).Should().HaveCount(assertionsBefore.Count + 1, "the outbox delivery finds the assertion already stated");
    }

    /// <summary>The assertion takes its reason from the query command, so no step can state one without a reason.</summary>
    [Theory(DisplayName = "FormQueryStep_WithoutAReason_StatesNothing")]
    [InlineData(QueryStep.AutoAnswer)]
    [InlineData(QueryStep.CloseBySystem)]
    [KernelRule("K-TX-3")]
    public async Task FormQueryStepWithoutAReasonStatesNothing(QueryStep step)
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var prepared = await PrepareAsync(step, ct);
        var before = await RowCountsAsync(prepared.Tenant, ct);
        ICommand<FormQueryState> unexplained = prepared.Command switch
        {
            AutoAnswerFormQuery answer => answer with { ReasonForChange = " " },
            CloseFormQuery close => close with { ReasonForChange = " " },
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, null),
        };

        (await SendAsAsync(prepared.Actor, unexplained, ct)).Error!.Code.Should().Be(KernelErrors.ReasonForChangeRequired.Code);

        (await RowCountsAsync(prepared.Tenant, ct)).Should().BeEquivalentTo(before);
    }

    [Fact(DisplayName = "RaiseFormQuery_SentTwiceAtOnceWithOneKey_StatesOneKernelQuery")]
    [KernelRule("K-TX-3")]
    public async Task RaiseFormQuerySentTwiceAtOnceWithOneKeyStatesOneKernelQuery()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var prepared = await PrepareAsync(QueryStep.Raise, ct);

        // The first save is held at its commit long enough for the second request to run its handler.
        await using (await PauseCommitAsync(prepared.Tenant, ct))
        {
            var results = await Task.WhenAll(
                SendAsAsync(prepared.Actor, prepared.Command, ct),
                SendAsAsync(prepared.Actor, prepared.Command, ct));
            results.Should().OnlyContain(r => r.Error == null);
            results.Should().ContainSingle(r => r.Replayed);
        }

        (await AssertionIdsAsync(prepared.Tenant, ct)).Should().ContainSingle("a double click must not leave a kernel query nobody can close");
        await AssertKernelAgreesAsync(prepared.Tenant, prepared.QueryId, ct);
    }

    /// <summary>Two people act on one query at once: the first save wins, and the second is decided against it.</summary>
    [Theory(DisplayName = "TwoPeople_ActingOnOneQueryAtOnce_AreDecidedOneAfterTheOther")]
    [InlineData(QueryStep.Answer, QueryStep.Answer)]
    [InlineData(QueryStep.Answer, QueryStep.Cancel)]
    [InlineData(QueryStep.Close, QueryStep.Close)]
    [InlineData(QueryStep.Close, QueryStep.ReopenAnswered)]
    [InlineData(QueryStep.ReopenClosed, QueryStep.ReopenClosed)]
    [KernelRule("K-TX-4")]
    public async Task TwoPeopleActingOnOneQueryAtOnceAreDecidedOneAfterTheOther(QueryStep first, QueryStep second)
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var prepared = await PrepareAsync(first, ct);
        var assertionsBefore = await AssertionIdsAsync(prepared.Tenant, ct);
        var rival = CommandFor(second, prepared.Form, prepared.QueryId, prepared.Observation);

        CommandResult<FormQueryState>[] results;
        await using (await PauseCommitAsync(prepared.Tenant, ct))
        {
            results = await Task.WhenAll(
                SendAsAsync(prepared.Actor, prepared.Command, ct),
                SendAsAsync(Actor.Person(second == QueryStep.Answer ? OtherSite : "dm@query-atomicity.test"), rival, ct));
        }

        var saved = results.Count(r => r.IsSuccess);
        saved.Should().BeInRange(1, first == second ? 1 : 2, "the same step cannot be taken twice; a different one may still follow");
        results.Should().NotContain(r => !r.IsSuccess && r.Error!.Code != FormQueryErrors.InvalidTransition.Code);
        (await AssertionIdsAsync(prepared.Tenant, ct)).Should().HaveCount(assertionsBefore.Count + saved, "a refused step states nothing");
        await AssertKernelAgreesAsync(prepared.Tenant, prepared.QueryId, ct);
    }

    /// <summary>
    /// A lock request that queues while a query is being raised must not stop the query from finishing. When the kernel
    /// assertion was stated on a second connection, that connection waited behind the lock request, which waited for the
    /// first connection, and neither could go on.
    /// </summary>
    [Fact(DisplayName = "RaiseFormQuery_WhileAFreezeIsRequested_DoesNotDeadlock")]
    [KernelRule("K-TX-4")]
    public async Task RaiseFormQueryWhileAFreezeIsRequestedDoesNotDeadlock()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new FolioEcrfScenario(fixture);
        var prepared = await PrepareAsync(QueryStep.Raise, ct);
        var freeze = await scenario.LockAsync(
            prepared.Tenant, prepared.Form.Subject.Study, NodeRef.For(prepared.Form.Instance), ct, LockKind.Frozen);
        var observationLock = KernelCommandTransaction.AdvisoryLockKey(
            prepared.Tenant, typeof(Observation), prepared.Observation.Value.ToString("D"));

        await using var holder = new NpgsqlConnection(fixture.AdminConnectionString);
        await holder.OpenAsync(ct);
        await ExecuteAsync(holder, $"SELECT pg_advisory_lock({observationLock})", ct);
        var raising = SendAsAsync(prepared.Actor, prepared.Command, ct);
        await WaitForAdvisoryWaitersAsync(1, ct);
        var freezing = fixture.Sender.SendAsync(freeze, cancellationToken: ct);
        await Task.WhenAny(freezing, WaitForAdvisoryWaitersAsync(2, ct));
        await ExecuteAsync(holder, $"SELECT pg_advisory_unlock({observationLock})", ct);

        var both = Task.WhenAll(raising, freezing);
        (await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(15), ct))).Should().BeSameAs(both, "neither command waits for the other for ever");
        (await raising).Error.Should().BeNull("a freeze stops data entry, not queries");
        (await freezing).Error.Should().BeNull();
        await AssertKernelAgreesAsync(prepared.Tenant, prepared.QueryId, ct);
    }

    private async Task<PreparedStep> PrepareAsync(QueryStep step, CancellationToken ct)
    {
        var scenario = new FolioEcrfScenario(fixture);
        var form = await scenario.NewFormAsync(ct);
        var value = (await scenario.OkAsync(Save(form, Value(Systolic, Mmhg(120))), ct)).Values.Single();
        var id = FormQueryId.New();
        QueryStep[] setup = step switch
        {
            QueryStep.Raise or QueryStep.RaiseBySystem => [],
            QueryStep.Answer or QueryStep.AutoAnswer or QueryStep.Cancel => [QueryStep.Raise],
            QueryStep.CloseBySystem => [QueryStep.RaiseBySystem],
            QueryStep.ReopenAnswered or QueryStep.Close => [QueryStep.Raise, QueryStep.Answer],
            _ => [QueryStep.Raise, QueryStep.Answer, QueryStep.Close],
        };
        foreach (var earlier in setup)
        {
            (await SendAsAsync(ActorFor(earlier), CommandFor(earlier, form, id, value.ObservationId), ct)).Error.Should().BeNull();
        }

        await RelayAsync(ct);
        if (step == QueryStep.AutoAnswer)
        {
            // Not relayed, so the outbox consumer does not answer the query before the test's command does.
            await scenario.OkAsync(Save(form, Value(Systolic, Mmhg(128), expectedRevision: 1)), ct);
        }

        return new PreparedStep(form, id, value.ObservationId, ActorFor(step), CommandFor(step, form, id, value.ObservationId));
    }

    private static Actor ActorFor(QueryStep step) => step switch
    {
        QueryStep.Answer => Actor.Person(Site),
        QueryStep.AutoAnswer or QueryStep.RaiseBySystem or QueryStep.CloseBySystem => Actor.ServiceAccount("execution-edit-checks"),
        _ => Actor.Person(FolioEcrfPostgresFixture.ActorId),
    };

    private static ICommand<FormQueryState> CommandFor(QueryStep step, Form form, FormQueryId id, ObservationId observation)
    {
        var (tenant, enrollment) = (form.Subject.Tenant, form.Subject.Enrollment);
        return step switch
        {
            QueryStep.Raise => new RaiseFormQuery(
                tenant, id, form.Instance, enrollment, observation, 1, "Please confirm against the source", Key(), Reason),
            QueryStep.RaiseBySystem => new RaiseFormQuery(
                tenant, id, form.Instance, enrollment, observation, 1, "Outside the expected range", Key(), Reason, FormQueryOrigin.System),
            QueryStep.Answer => new AnswerFormQuery(tenant, id, enrollment, "Confirmed on the source document", Key(), Reason),
            QueryStep.AutoAnswer => new AutoAnswerFormQuery(tenant, id, enrollment, observation, 2, Site, Key(), Reason),
            QueryStep.ReopenAnswered or QueryStep.ReopenClosed => new ReopenFormQuery(tenant, id, enrollment, "The source reads 128", Key(), Reason),
            QueryStep.Close or QueryStep.CloseBySystem => new CloseFormQuery(tenant, id, enrollment, Key(), "The answer settles it"),
            QueryStep.Cancel => new CancelFormQuery(tenant, id, enrollment, Key(), "Raised on the wrong value"),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, null),
        };
    }

    /// <summary>What the kernel says about the query must be what the form query says: open, answered or settled.</summary>
    private async Task AssertKernelAgreesAsync(TenantId tenant, FormQueryId id, CancellationToken ct)
    {
        var query = (await fixture.ReadQueryAsync(id, ct))!;
        await using var db = fixture.CreateAdminContext();
        var assertions = await db.Assertions.AsNoTracking().Where(a => a.TenantId == tenant).ToListAsync(ct);
        var retracted = assertions.Where(a => a.RetractsId is not null).Select(a => a.RetractsId!.Value).ToList();
        retracted.Should().OnlyHaveUniqueItems("an assertion is withdrawn once");
        var standing = assertions.Where(a => a.RetractsId is null && !a.IsLock && !retracted.Contains(a.Id)).ToList();
        var openInKernel = standing.Where(a => a.Kind == AssertionKind.Queried).Select(a => a.Id).ToList();

        if (query.Status is FormQueryStatus.Closed or FormQueryStatus.Cancelled)
        {
            openInKernel.Should().BeEmpty("a settled query holds nothing open against database lock");
            return;
        }

        openInKernel.Should().Equal([query.KernelQueryId], "the kernel holds this query open, and no other");
        var answers = standing.Where(a => a.Kind == AssertionKind.QueryAnswered && a.TargetId == query.KernelQueryId.Value).ToList();
        if (query.Status == FormQueryStatus.Open)
        {
            answers.Should().BeEmpty();
        }
        else
        {
            answers.Should().ContainSingle().Which.Should().Match<Assertion>(a => a.Id == query.KernelAnswerId && a.AssertedBy == query.LastAnsweredBy);
        }
    }

    /// <summary>The step's new assertion and its form query share one provenance activity, with an audit entry and an event each.</summary>
    private async Task AssertOneActivityAsync(PreparedStep prepared, IReadOnlyCollection<AssertionId> assertionsBefore, CancellationToken ct)
    {
        var tenant = prepared.Tenant;
        await using var db = fixture.CreateAdminContext();
        var stated = await db.Assertions.AsNoTracking().Where(a => a.TenantId == tenant && !assertionsBefore.Contains(a.Id)).SingleAsync(ct);
        var id = stated.Id.Value.ToString("D");
        var entry = await db.AuditEntries.AsNoTracking().SingleAsync(e => e.TenantId == tenant && e.AggregateType == nameof(Assertion) && e.AggregateId == id, ct);
        var audited = await db.AuditEntries.AsNoTracking()
            .Where(e => e.ActivityId == entry.ActivityId)
            .OrderBy(e => e.Sequence)
            .ToListAsync(ct);
        audited.Select(e => e.AggregateType).Should().Equal("execution.FormQuery", nameof(Assertion));
        audited.Should().OnlyContain(
            e => e.ActorId == prepared.Actor.Id && e.ReasonForChange == prepared.Command.ReasonForChange,
            "both entries name who took the step, and why");
        stated.ReasonForChange.Should().Be(prepared.Command.ReasonForChange);

        var events = await db.DomainEvents.AsNoTracking().Where(e => e.ActivityId == entry.ActivityId).Select(e => e.EventId).ToListAsync(ct);
        var streams = await db.OutboxMessages.AsNoTracking()
            .Where(m => events.Contains(m.EventId))
            .Select(m => new { m.Type, m.StreamKey })
            .ToListAsync(ct);
        streams.Should().BeEquivalentTo(
            [
                new { Type = "execution.FormQueryChanged", StreamKey = NodeRef.For(prepared.QueryId).ToString() },
                new { Type = stated.RetractsId is null ? "AssertionMade" : "AssertionRetracted", StreamKey = NodeRef.For(stated.Id).ToString() },
            ],
            "each event is about its own record, as subscribers expect");
    }

    private async Task<List<AssertionId>> AssertionIdsAsync(TenantId tenant, CancellationToken ct)
    {
        await using var db = fixture.CreateAdminContext();
        return await db.Assertions.AsNoTracking().Where(a => a.TenantId == tenant).Select(a => a.Id).ToListAsync(ct);
    }

    private async Task<Dictionary<string, long>> RowCountsAsync(TenantId tenant, CancellationToken ct)
    {
        string[] tables =
        [
            "execution.form_queries", "execution.form_query_periods", "execution.form_query_messages",
            "kernel.assertions", "kernel.audit_entries", "kernel.provenance_activities", "kernel.domain_events",
            "kernel.outbox_messages", "kernel.lineage_nodes", "kernel.lineage_edges", "kernel.idempotency_records",
        ];
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(ct);
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            await using var command = new NpgsqlCommand($"SELECT count(*) FROM {table} WHERE tenant_id = @tenant", connection);
            command.Parameters.AddWithValue("tenant", tenant.Value);
            counts[table] = (long)(await command.ExecuteScalarAsync(ct))!;
        }

        return counts;
    }

    private Task<IAsyncDisposable> FailAsync(TenantId tenant, FailurePoint point, CancellationToken ct) => point switch
    {
        FailurePoint.FormQueryWrite => InstallAsync(tenant, "execution.form_query_messages", deferred: false, $"RAISE EXCEPTION '{InjectedFailure}'", ct),
        FailurePoint.AssertionWrite => InstallAsync(tenant, "kernel.assertions", deferred: false, $"RAISE EXCEPTION '{InjectedFailure}'", ct),
        _ => InstallAsync(tenant, "execution.form_queries", deferred: true, $"RAISE EXCEPTION '{InjectedFailure}'", ct),
    };

    private Task<IAsyncDisposable> PauseCommitAsync(TenantId tenant, CancellationToken ct) =>
        InstallAsync(tenant, "execution.form_queries", deferred: true, "PERFORM pg_sleep(0.75)", ct);

    private async Task<IAsyncDisposable> InstallAsync(TenantId tenant, string table, bool deferred, string statement, CancellationToken ct)
    {
        var name = $"cad3295_{Guid.NewGuid():N}";
        await fixture.ExecuteAdminAsync(
            $"""
            CREATE FUNCTION public.{name}() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN {statement}; RETURN NULL; END $$;
            CREATE CONSTRAINT TRIGGER {name} AFTER INSERT OR UPDATE ON {table}
                {(deferred ? "DEFERRABLE INITIALLY DEFERRED" : "NOT DEFERRABLE")}
                FOR EACH ROW WHEN (NEW.tenant_id = '{tenant.Value:D}') EXECUTE FUNCTION public.{name}();
            """,
            ct);
        return new InstalledTrigger(fixture, name, table);
    }

    /// <summary>Waits until <paramref name="count"/> sessions of this test database wait for an advisory lock.</summary>
    private async Task WaitForAdvisoryWaitersAsync(int count, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(ct);
        for (var attempt = 0; attempt < 200; attempt++)
        {
            await using var command = new NpgsqlCommand(
                "SELECT count(*) FROM pg_locks l JOIN pg_database d ON d.oid = l.database WHERE l.locktype = 'advisory' AND NOT l.granted AND d.datname = current_database()",
                connection);
            if ((long)(await command.ExecuteScalarAsync(ct))! >= count)
            {
                return;
            }

            await Task.Delay(25, ct);
        }
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Sends as <paramref name="actor"/>; the pipeline resolves the actor before it first awaits.</summary>
    private Task<CommandResult<FormQueryState>> SendAsAsync(Actor actor, ICommand<FormQueryState> command, CancellationToken ct)
    {
        var previous = fixture.CurrentActor.Actor;
        fixture.CurrentActor.Actor = actor;
        try
        {
            return fixture.Sender.SendAsync(command, cancellationToken: ct);
        }
        finally
        {
            fixture.CurrentActor.Actor = previous;
        }
    }

    private async Task RelayAsync(CancellationToken ct) =>
        (await fixture.OutboxRelay.RelayBatchAsync(10_000, ct)).Failed.Should().Be(0);

    private sealed record PreparedStep(Form Form, FormQueryId QueryId, ObservationId Observation, Actor Actor, ICommand<FormQueryState> Command)
    {
        public TenantId Tenant => Form.Subject.Tenant;
    }

    private sealed class InstalledTrigger(FolioEcrfPostgresFixture fixture, string name, string table) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() =>
            await fixture.ExecuteAdminAsync($"DROP TRIGGER {name} ON {table}; DROP FUNCTION public.{name}();", CancellationToken.None);
    }
}
