using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Trust;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Application.Evidence;

/// <summary>
/// Handles <see cref="VerifyObservation"/>: under an exclusive advisory lock on the observation and shared locks on its
/// covering scopes, refuses when a <see cref="AssertionKind.Locked"/> lock holds, when the revision is stale, when an
/// open query holds on the observation, or when the revision already holds an active verification (ADR-2621).
/// </summary>
internal sealed class VerifyObservationHandler : ICommandHandler<VerifyObservation, AssertionState>
{
    public Task<CommandResult<AssertionState>> HandleAsync(VerifyObservation command, ICommandContext context, CancellationToken cancellationToken) =>
        ObservationAssertions.AssertRevisionAsync(
            context,
            command.AssertionId,
            command.EnrollmentId,
            command.ObservationId,
            command.Revision,
            AssertionKind.Verified,
            AssertionErrors.AlreadyVerified,
            "verify",
            Assertion.Verify,
            cancellationToken);
}

/// <summary>
/// Handles <see cref="ReviewObservation"/>: records an <see cref="AssertionKind.Reviewed"/> source data review assertion
/// against the current revision of an observation when no open query or active review already holds.
/// </summary>
internal sealed class ReviewObservationHandler : ICommandHandler<ReviewObservation, AssertionState>
{
    public Task<CommandResult<AssertionState>> HandleAsync(ReviewObservation command, ICommandContext context, CancellationToken cancellationToken) =>
        ObservationAssertions.AssertRevisionAsync(
            context,
            command.AssertionId,
            command.EnrollmentId,
            command.ObservationId,
            command.Revision,
            AssertionKind.Reviewed,
            AssertionErrors.AlreadyReviewed,
            "review",
            Assertion.Review,
            cancellationToken);
}

/// <summary>Handles <see cref="RaiseQuery"/> the way <see cref="VerifyObservationHandler"/> checks its observation.</summary>
internal sealed class RaiseQueryHandler : ICommandHandler<RaiseQuery, AssertionState>
{
    public async Task<CommandResult<AssertionState>> HandleAsync(RaiseQuery command, ICommandContext context, CancellationToken cancellationToken)
    {
        var (observation, refused) = await ObservationAssertions.OpenAsync(
            context, command.AssertionId, command.EnrollmentId, command.ObservationId, cancellationToken, lockObservation: true).ConfigureAwait(false);
        if (observation is null)
        {
            return refused!;
        }

        var assertedBy = ObservationAssertions.ResolveAssertedBy(context, command.AssertedBy);
        var query = Assertion.Query(command.AssertionId, observation, command.Text, assertedBy, context.RecordedAt, command.Revision);
        if (query.Value is not { } raised)
        {
            return query.Error!;
        }

        context.Work.LinkInput(NodeRef.For(observation.Id, raised.TargetRevision!.Value), LineageEdgeKind.DerivedFrom, target: NodeRef.For(raised.Id));
        return ObservationAssertions.Made(context, raised);
    }
}

/// <summary>Handles <see cref="AnswerQuery"/>: the query must be open, and its observation not locked.</summary>
internal sealed class AnswerQueryHandler : ICommandHandler<AnswerQuery, AssertionState>
{
    public async Task<CommandResult<AssertionState>> HandleAsync(AnswerQuery command, ICommandContext context, CancellationToken cancellationToken)
    {
        if (await context.Work.ReadAsync<Assertion>(command.QueryId, cancellationToken).ConfigureAwait(false) is not { } query
            || query.EnrollmentId != command.EnrollmentId)
        {
            return KernelErrors.NotFound;
        }

        if (query.Kind != AssertionKind.Queried || query.RetractsId is not null)
        {
            return AssertionErrors.NotAQuery;
        }

        var (observation, refused) = await ObservationAssertions.OpenAsync(
            context, command.AssertionId, command.EnrollmentId, ObservationId.FromGuid(query.TargetId), cancellationToken).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        if (command.Revision is { } rev && (rev < 1 || rev > observation!.Revision))
        {
            return AssertionErrors.RevisionStale;
        }

        if ((await LocksInForce.RetractedAsync(context.Work, [query.Id], cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return AssertionErrors.AlreadyRetracted.WithMessage("The query is closed; raise a new one.");
        }

        var assertedBy = ObservationAssertions.ResolveAssertedBy(context, command.AssertedBy);
        var answer = Assertion.Answer(command.AssertionId, query, command.Text, assertedBy, context.RecordedAt, command.Revision);
        if (answer.Value is not { } answered)
        {
            return answer.Error!;
        }

        var answerTarget = NodeRef.For(answered.Id);
        context.Work.LinkInput(NodeRef.For(query.Id, Math.Max(1L, query.VersionIndex)), LineageEdgeKind.DerivedFrom, target: answerTarget);
        context.Work.LinkInput(NodeRef.For(observation!.Id, answered.TargetRevision ?? observation.Revision), LineageEdgeKind.DerivedFrom, target: answerTarget);
        return ObservationAssertions.Made(context, answered);
    }
}

/// <summary>
/// Handles <see cref="RetractAssertion"/>: withdraws a verification or an answer, or closes a query, once. Locks are
/// released with <see cref="ReleaseLock"/>, which needs a signature.
/// </summary>
internal sealed class RetractAssertionHandler : ICommandHandler<RetractAssertion, AssertionState>
{
    public async Task<CommandResult<AssertionState>> HandleAsync(RetractAssertion command, ICommandContext context, CancellationToken cancellationToken)
    {
        if (await context.Work.ReadAsync<Assertion>(command.RetractedId, cancellationToken).ConfigureAwait(false) is not { } retracted
            || retracted.EnrollmentId != command.EnrollmentId)
        {
            return KernelErrors.NotFound;
        }

        if (retracted.IsLock || retracted.RetractsId is not null)
        {
            return AssertionErrors.NotRetractable;
        }

        // An answer is about its query; the query and a verification are about the observation.
        var observationId = ObservationId.FromGuid(retracted.TargetId);
        if (retracted.Kind == AssertionKind.QueryAnswered)
        {
            if (await context.Work.ReadAsync<Assertion>(AssertionId.FromGuid(retracted.TargetId), cancellationToken).ConfigureAwait(false) is not { } query)
            {
                return KernelErrors.NotFound;
            }

            observationId = ObservationId.FromGuid(query.TargetId);
        }

        var (observation, refused) = await ObservationAssertions.OpenAsync(
            context, command.AssertionId, command.EnrollmentId, observationId, cancellationToken).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        if ((await LocksInForce.RetractedAsync(context.Work, [retracted.Id], cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return AssertionErrors.AlreadyRetracted;
        }

        var assertedBy = ObservationAssertions.ResolveAssertedBy(context, command.AssertedBy);
        var retraction = Assertion.Retract(command.AssertionId, retracted, attestation: null, assertedBy, context.RecordedAt);
        var retractionTarget = NodeRef.For(retraction.Id);
        context.Work.Add(retraction);
        context.Work.LinkInput(NodeRef.For(retracted.Id, Math.Max(1L, retracted.VersionIndex)), LineageEdgeKind.DerivedFrom, target: retractionTarget);
        context.Work.LinkInput(NodeRef.For(observation!.Id, retracted.TargetRevision ?? observation.Revision), LineageEdgeKind.DerivedFrom, target: retractionTarget);
        context.Work.Raise(new AssertionRetracted(
            context.TenantId, retraction.Id, retracted.Id, retracted.Kind, retracted.StudyId, command.EnrollmentId));
        return ObservationAssertions.StateOf(retraction);
    }
}

/// <summary>Shared steps of the handlers that assert something about an observation.</summary>
internal static class ObservationAssertions
{
    public static async Task<CommandResult<AssertionState>> AssertRevisionAsync(
        ICommandContext context,
        AssertionId assertionId,
        EnrollmentId enrollmentId,
        ObservationId observationId,
        int revision,
        AssertionKind kind,
        KernelError duplicateError,
        string verb,
        Func<AssertionId, Observation, int, string, DateTimeOffset, Assertion> factory,
        CancellationToken cancellationToken)
    {
        var (observation, refused) = await OpenAsync(
            context, assertionId, enrollmentId, observationId, cancellationToken, lockObservation: true).ConfigureAwait(false);
        if (observation is null)
        {
            return refused!;
        }

        if (revision != observation.Revision)
        {
            return AssertionErrors.RevisionStale.WithMessage(
                $"The observation's current revision is {observation.Revision}, not {revision}; reload it and {verb} the current value.");
        }

        var assertions = await context.Work.ReadAllAsync<Assertion>(
            a => a.TargetKind == NodeKinds.Observation && a.TargetId == observation.Id.Value,
            cancellationToken).ConfigureAwait(false);
        var retractedIds = assertions
            .Where(a => a.RetractsId is not null)
            .Select(a => a.RetractsId!.Value)
            .ToHashSet();

        if (assertions.Any(a => a.Kind == AssertionKind.Queried && a.RetractsId is null && !retractedIds.Contains(a.Id)))
        {
            return AssertionErrors.QueryOpen;
        }

        if (assertions.Any(a => a.Kind == kind && a.RetractsId is null && a.TargetRevision == revision && !retractedIds.Contains(a.Id)))
        {
            return duplicateError;
        }

        var recorded = factory(assertionId, observation, revision, context.Actor.Id, context.RecordedAt);
        context.Work.LinkInput(NodeRef.For(observation.Id, revision), LineageEdgeKind.DerivedFrom, target: NodeRef.For(recorded.Id));
        return Made(context, recorded);
    }

    /// <summary>
    /// Checks that <paramref name="assertion"/> is new, then, under shared locks on the observation's covering scopes,
    /// that no <see cref="AssertionKind.Locked"/> lock holds and that the observation belongs to the enrollment.
    /// Returns the observation, or the error that refuses the command.
    /// </summary>
    public static async Task<(Observation? Observation, KernelError? Refused)> OpenAsync(
        ICommandContext context,
        AssertionId assertion,
        EnrollmentId enrollmentId,
        ObservationId observationId,
        CancellationToken cancellationToken,
        bool lockObservation = false)
    {
        if (await context.Work.ExistsAsync<Assertion>(assertion, cancellationToken).ConfigureAwait(false))
        {
            return (null, KernelErrors.AlreadyExists);
        }

        if (await context.Work.ReadAsync<Enrollment>(enrollmentId, cancellationToken).ConfigureAwait(false) is not { } enrollment)
        {
            return (null, KernelErrors.NotFound);
        }

        if (lockObservation)
        {
            await context.Work.LockAsync<Observation>(observationId, cancellationToken).ConfigureAwait(false);
        }

        var instance = await CollectionMembership.InstanceOfAsync(context.Work, observationId, cancellationToken).ConfigureAwait(false);
        if (await LocksInForce.RefusalAsync(
            context.Work,
            LockScopes.Covering(enrollment.StudyId, enrollment.StudySiteId, enrollment.Id, observationId, instance),
            LocksInForce.DenyingAssertions,
            AssertionErrors.Locked,
            "Assertion",
            NodeRef.For(observationId),
            cancellationToken).ConfigureAwait(false) is { } locked)
        {
            return (null, locked);
        }

        return await context.Work.ReadAsync<Observation>(observationId, cancellationToken).ConfigureAwait(false) is { } observation
            && observation.EnrollmentId == enrollmentId
            ? (observation, null)
            : (null, KernelErrors.NotFound);
    }

    /// <summary>Adds <paramref name="assertion"/> and raises <see cref="AssertionMade"/>.</summary>
    public static CommandResult<AssertionState> Made(ICommandContext context, Assertion assertion)
    {
        context.Work.Add(assertion);
        context.Work.Raise(new AssertionMade(
            assertion.TenantId, assertion.Id, assertion.Kind, assertion.StudyId, assertion.EnrollmentId!.Value, assertion.Target, assertion.TargetRevision));
        return StateOf(assertion);
    }

    public static CommandResult<AssertionState> StateOf(Assertion assertion) =>
        CommandResult<AssertionState>.Success(new AssertionState(
            assertion.Id, assertion.Kind, assertion.Target, assertion.TargetRevision, assertion.RetractsId, assertion.AssertedAt, assertion.AssertedBy));

    public static string ResolveAssertedBy(ICommandContext context, string? forwardedActorId) =>
        context.Actor.Kind == ActorKind.ServiceAccount && !string.IsNullOrWhiteSpace(forwardedActorId)
            ? forwardedActorId.Trim()
            : context.Actor.Id;
}

/// <summary>Registers the assertion and lock command handlers (spec §8.2, §10.5).</summary>
public static class AssertionServiceCollectionExtensions
{
    /// <summary>Called by <see cref="KernelApplicationServiceCollectionExtensions.AddKernelCommandPipeline"/>.</summary>
    public static IServiceCollection AddKernelAssertionHandlers(this IServiceCollection services)
    {
        services.AddTransient<ICommandHandler<ApplyLock, LockState>, ApplyLockHandler>();
        services.AddTransient<ICommandHandler<ReleaseLock, LockState>, ReleaseLockHandler>();
        services.AddTransient<ICommandHandler<VerifyObservation, AssertionState>, VerifyObservationHandler>();
        services.AddTransient<ICommandHandler<ReviewObservation, AssertionState>, ReviewObservationHandler>();
        services.AddTransient<ICommandHandler<RaiseQuery, AssertionState>, RaiseQueryHandler>();
        services.AddTransient<ICommandHandler<AnswerQuery, AssertionState>, AnswerQueryHandler>();
        services.AddTransient<ICommandHandler<RetractAssertion, AssertionState>, RetractAssertionHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Transient<IAttestationTargetCheck, LockStatementAttestationCheck>());
        return services;
    }
}
