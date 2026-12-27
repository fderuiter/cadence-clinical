using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Evidence;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Evidence;
using Cadence.Kernel.References;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

using NSubstitute;

using Xunit;

namespace Cadence.UnitTests.Kernel.Evidence;

/// <summary>
/// The K-TX-1 exception that lets a module command state its query step as one kernel assertion
/// (ADR-KERNEL-20261227-query-assertions-join-the-module-command), and the port that is the only way to use it.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ModuleQueryAssertionTests
{
    private const string Module = "execution";
    private const string ServiceAccount = "execution-queries";
    private const string Reason = "Source document review";

    private static readonly DateTimeOffset At = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private static readonly TenantId Tenant = TenantId.New();
    private static readonly EnrollmentId Enrollment = EnrollmentId.New();
    private static readonly ModuleQueryAssertionMultiAggregateRule Rule = new();

    [Fact]
    [KernelRule("K-TX-1")]
    public void TryClaim_PermitsOneAssertionAfterOneModuleAggregate_AndNothingElse()
    {
        var module = (typeof(ModuleAggregate), "q");
        var assertion = (typeof(Assertion), "a");

        Claims(typeof(Assertion), Context(module)).Should().BeTrue();
        Claims(typeof(Assertion), Context()).Should().BeFalse("the module's aggregate is the command's own and comes first");
        Claims(typeof(Assertion), Context(module, assertion)).Should().BeFalse("a command states one assertion");
        Claims(typeof(Assertion), Context((typeof(Observation), "o"))).Should().BeFalse("kernel commands keep one aggregate");
        Claims(typeof(Observation), Context(module)).Should().BeFalse("a module command never changes a value");
        Claims(typeof(Assertion), Context(module) with { ScopeLocked = true }).Should().BeFalse("locks have their own rule");
        Claims(typeof(Assertion), Context(module) with { Collection = CollectionInstanceId.New() }).Should().BeFalse("form saves have their own rule");

        static bool Claims(Type type, KernelMultiAggregateContext context) => Rule.TryClaim(context, type, "new");
    }

    [Fact]
    [KernelRule("K-TX-1")]
    public void TryOrder_PutsTheModuleAggregateFirst_AndRefusesAnyOtherSet()
    {
        using var db = TrackingContext();
        var query = Track(db, Query());
        var second = Track(db, Query());
        var retraction = Track(db, Assertion.Retract(AssertionId.New(), Query(), attestation: null, "cra", At));
        var verified = Track(db, Assertion.Verify(AssertionId.New(), Value(), 1, "cra", At));
        var kernelAggregate = Track(db, Value());
        var module = (Track(db, Value()).Entry, (string?)Module);

        Rule.TryOrder(Context(), [query, module], out var ordered).Should().BeTrue();
        ordered.Should().Equal(module, query);
        Rule.TryOrder(Context(), [module, retraction], out _).Should().BeTrue("closing a query retracts it");
        Rule.TryOrder(Context(), [module], out _).Should().BeFalse("a step that states nothing needs no exception");
        Rule.TryOrder(Context(), [query, kernelAggregate], out _).Should().BeFalse("kernel commands are other rules' business");

        Refused(module, query, second);
        Refused(module, query, kernelAggregate);
        Refused(module, verified);

        static void Refused(params (EntityEntry<AggregateRootBase> Entry, string? Module)[] changed)
        {
            var order = () => Rule.TryOrder(Context(), changed, out _);
            order.Should().Throw<InvalidOperationException>().WithMessage("K-TX-1*");
        }
    }

    [Fact]
    public void SubjectOf_KeepsAnAssertionsEventsAboutTheAssertion()
    {
        var query = new ChangedAggregate("execution.FormQuery", "q", 2, "Updated", "{}", NodeRef.For(FormQueryId.New(), 2), Derived: true);
        var assertion = new ChangedAggregate(nameof(Assertion), "a", 1, "Created", "{}", NodeRef.For(AssertionId.New(), 1), Derived: false);
        ChangedAggregate[] changed = [query, assertion];
        var id = AssertionId.New();

        Rule.SubjectOf(new AssertionMade(Tenant, id, AssertionKind.Queried, StudyId.New(), Enrollment, NodeRef.For(ObservationId.New()), 1), changed)
            .Should().BeSameAs(assertion);
        Rule.SubjectOf(new AssertionRetracted(Tenant, id, AssertionId.New(), AssertionKind.Queried, StudyId.New(), Enrollment), changed)
            .Should().BeSameAs(assertion);
        Rule.SubjectOf(new object(), changed).Should().BeNull("the module's event is about the module's own aggregate");
    }

    [Fact]
    [KernelRule("K-AUTH-1")]
    public async Task StageAsync_RefusesAServiceAccountThatMayNotStateTheStep()
    {
        var authorizer = Substitute.For<IAuthorizer>();
        authorizer.AuthorizeAsync(Arg.Any<Actor>(), Arg.Any<ICommand>(), Arg.Any<CancellationToken>())
            .Returns(AuthorizationDecision.Deny("svc:execution-queries holds no grant of observation.query."));
        var raise = Substitute.For<ICommandHandler<RaiseQuery, AssertionState>>();

        var refused = await Writer(authorizer, raise).StageAsync(CommandContext(), ServiceAccount, Raise(Tenant), TestContext.Current.CancellationToken);

        refused!.Code.Should().Be(KernelErrors.AuthorizationDenied.Code);
        refused.Explanation.Should().NotBeNull("the command that took the step records why it was refused");
        await authorizer.Received(1).AuthorizeAsync(Actor.ServiceAccount(ServiceAccount), Arg.Any<ICommand>(), Arg.Any<CancellationToken>());
        raise.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task StageAsync_RunsTheKernelHandlerInTheCommandsOwnUnitOfWork()
    {
        var context = CommandContext();
        var raise = Substitute.For<ICommandHandler<RaiseQuery, AssertionState>>();
        raise.HandleAsync(Arg.Any<RaiseQuery>(), Arg.Any<ICommandContext>(), Arg.Any<CancellationToken>())
            .Returns(CommandResult<AssertionState>.Success(
                new AssertionState(AssertionId.New(), AssertionKind.Queried, NodeRef.For(ObservationId.New()), 1, null, At, "cra")));
        var step = Raise(Tenant);

        var refused = await Writer(Permitting(), raise).StageAsync(context, ServiceAccount, step, TestContext.Current.CancellationToken);

        refused.Should().BeNull();
        await raise.Received(1).HandleAsync(
            step,
            Arg.Is<ICommandContext>(c => ReferenceEquals(c.Work, context.Work)
                && c.Actor == Actor.ServiceAccount(ServiceAccount)
                && c.TenantId == Tenant
                && c.RecordedAt == At
                && c.ActivityId == context.ActivityId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StageAsync_AcceptsOnlyQueryStepsOfTheCommandsTenant()
    {
        var ct = TestContext.Current.CancellationToken;
        var writer = Writer(Permitting(), Substitute.For<ICommandHandler<RaiseQuery, AssertionState>>());

        var verify = () => writer.StageAsync(
            CommandContext(), ServiceAccount, new VerifyObservation(Tenant, AssertionId.New(), Enrollment, ObservationId.New(), 1, "k", Reason), ct);
        await verify.Should().ThrowAsync<ArgumentException>();
        var foreign = () => writer.StageAsync(CommandContext(), ServiceAccount, Raise(TenantId.New()), ct);
        await foreign.Should().ThrowAsync<ArgumentException>();
    }

    private static QueryAssertionWriter Writer(IAuthorizer authorizer, ICommandHandler<RaiseQuery, AssertionState> raise) =>
        new(
            authorizer,
            raise,
            Substitute.For<ICommandHandler<AnswerQuery, AssertionState>>(),
            Substitute.For<ICommandHandler<RetractAssertion, AssertionState>>());

    private static IAuthorizer Permitting()
    {
        var authorizer = Substitute.For<IAuthorizer>();
        authorizer.AuthorizeAsync(Arg.Any<Actor>(), Arg.Any<ICommand>(), Arg.Any<CancellationToken>()).Returns(AuthorizationDecision.Permit());
        return authorizer;
    }

    private static ICommandContext CommandContext()
    {
        var context = Substitute.For<ICommandContext>();
        context.TenantId.Returns(Tenant);
        context.RecordedAt.Returns(At);
        context.ActivityId.Returns(Guid.CreateVersion7());
        context.Work.Returns(Substitute.For<IKernelUnitOfWork>());
        return context;
    }

    private static RaiseQuery Raise(TenantId tenant) =>
        new(tenant, AssertionId.New(), Enrollment, ObservationId.New(), "Please confirm", "k", Reason, Revision: 1, AssertedBy: "cra");

    private static Observation Value() =>
        Observation.Record(
            ObservationId.New(), Tenant, Enrollment, ParticipantId.New(), StudyId.New(), new ConceptRef(ConceptId.New(), 1),
            new QuantityValue(120m, "mm[Hg]"), At, Reason, "crc", At).Value!;

    private static Assertion Query() => Assertion.Query(AssertionId.New(), Value(), "Please confirm", "cra", At).Value!;

    private static KernelMultiAggregateContext Context(params (Type Type, string Key)[] claimed) =>
        new(
            new CommandExecution(Raise(Tenant), "TestCommand", Actor.Person("cra"), At, Guid.CreateVersion7(), new CommandMetadata(Guid.CreateVersion7()), "hash"),
            claimed.ToHashSet(),
            Collection: null,
            ScopeLocked: false,
            LockedScope: null);

    private static KernelDbContext TrackingContext()
    {
        var options = new DbContextOptionsBuilder<KernelDbContext>();
        KernelDatabase.UseKernelNpgsql(options, "Host=localhost;Database=never-opened");
        return new KernelDbContext(options.Options);
    }

    private static (EntityEntry<AggregateRootBase> Entry, string? Module) Track(KernelDbContext db, AggregateRootBase aggregate)
    {
        db.Entry(aggregate).State = EntityState.Added;
        return (db.ChangeTracker.Entries<AggregateRootBase>().Single(e => ReferenceEquals(e.Entity, aggregate)), null);
    }

    private sealed class ModuleAggregate : AggregateRootBase;
}
