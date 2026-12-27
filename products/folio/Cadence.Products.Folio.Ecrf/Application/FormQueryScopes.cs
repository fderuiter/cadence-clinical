using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Products.Folio.Ecrf.Domain;

namespace Cadence.Products.Folio.Ecrf.Application;

/// <summary>The steps every query command shares.</summary>
internal static class FormQueryScopes
{
    internal sealed record StepDecision(
        System.Collections.Generic.IReadOnlyList<KernelAssertionStep> Steps,
        int Revision,
        string ActorId,
        string ReasonForChange);

    /// <summary>
    /// Takes the shared locks on the scopes covering <paramref name="observation"/> of <paramref name="form"/>, widest
    /// first (ADR-2621), and checks the target observation revision and active <c>Locked</c> locks under them.
    /// </summary>
    public static async Task<CollectionQueryTarget?> ShareAsync(
        ICollectionInstanceRecords records,
        ICommandContext context,
        CollectionInstanceId form,
        ObservationId observation,
        CancellationToken cancellationToken,
        CollectionInstanceHeader? header = null)
    {
        var resolvedHeader = header ?? await records.FindHeaderAsync(context.TenantId, form, cancellationToken).ConfigureAwait(false);
        if (resolvedHeader is null)
        {
            return null;
        }

        await context.Work.ShareScopesAsync(
            LockScopes.Covering(resolvedHeader.StudyId, resolvedHeader.StudySiteId, resolvedHeader.EnrollmentId, observation, form),
            cancellationToken).ConfigureAwait(false);
        return await records.FindQueryTargetAsync(
            context.TenantId,
            form,
            observation: observation,
            checkLocks: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>True when a Locked lock covers <paramref name="observation"/>: one on the form or a wider scope, or on the value itself.</summary>
    public static bool IsLocked(CollectionInstanceRecord record, ObservationId observation) =>
        IsLocked(record.Locks, observation);

    /// <summary>True when a Locked lock covers <paramref name="observation"/>: one on the form or a wider scope, or on the value itself.</summary>
    public static bool IsLocked(CollectionInstanceScopeState state, ObservationId observation) =>
        IsLocked(state.Locks, observation);

    private static bool IsLocked(IReadOnlyList<LockView> locks, ObservationId observation) =>
        locks.Any(l => l.Kind == LockKind.Locked && (l.Scope.Kind != NodeKinds.Observation || l.Scope.Id == observation.Value));

    /// <summary>
    /// Takes the lock of the value the query is about, loads the query for update, checks it belongs to
    /// <paramref name="enrollment"/> and that no Locked lock covers its value, applies <paramref name="step"/>, and states
    /// the step as a kernel assertion in the same transaction.
    /// </summary>
    public static async Task<CommandResult<FormQueryState>> StepAsync(
        ICollectionInstanceRecords records,
        IFormQueryKernelProjector projector,
        ICommandContext context,
        FormQueryId queryId,
        EnrollmentId enrollment,
        Func<FormQuery, CollectionQueryTarget?, (StepDecision? Allowed, KernelError? Error)> step,
        CancellationToken cancellationToken)
    {
        // A query never changes the value it is about, so the value read here still names the lock once it is held.
        if (await context.Work.ReadHeadAsync<FormQuery>(queryId, cancellationToken).ConfigureAwait(false) is not { } head)
        {
            return KernelErrors.NotFound;
        }

        await projector.LockAsync(context, head.ObservationId, cancellationToken).ConfigureAwait(false);
        if (await context.Work.FindAsync<FormQuery>(queryId, cancellationToken).ConfigureAwait(false) is not { } query
            || query.EnrollmentId != enrollment)
        {
            return KernelErrors.NotFound;
        }

        var target = await ShareAsync(records, context, query.FormId, query.ObservationId, cancellationToken).ConfigureAwait(false);
        if (target is { IsLocked: true })
        {
            return AssertionErrors.Locked;
        }

        var (allowed, error) = step(query, target);
        if (allowed is null)
        {
            return error ?? InvalidTransitionError(query.Status);
        }

        if (await projector.ProjectAsync(
                context,
                query,
                allowed.Revision,
                allowed.ActorId,
                allowed.ReasonForChange,
                allowed.Steps,
                cancellationToken).ConfigureAwait(false) is { } projectionError)
        {
            return projectionError;
        }

        FormQueryScopeContext? scope = null;
        if (target is not null)
        {
            context.Work.LinkInput(NodeRef.For(target.EnrollmentId, Math.Max(1L, target.EnrollmentVersion)), LineageEdgeKind.GovernedBy);
            scope = ToScopeContext(target, target.Revision);
        }

        return Changed(
            context,
            query,
            allowed.Steps,
            query.VersionIndex + 1,
            allowed.Revision,
            allowed.ActorId,
            allowed.ReasonForChange,
            scope);
    }

    internal static FormQueryScopeContext ToScopeContext(CollectionQueryTarget target, int? currentRevision) =>
        new(target.StudyId, target.StudySiteId, target.CollectionSpecId, target.PlannedActivityId, currentRevision);

    internal static FormQueryScopeContext ToScopeContext(CollectionInstanceScopeState state, int? currentRevision) =>
        new(state.StudyId, state.StudySiteId, state.CollectionSpecId, state.PlannedActivityId, currentRevision);

    public static (StepDecision? Allowed, KernelError? Error) StepAllowed(
        System.Collections.Generic.IReadOnlyList<KernelAssertionStep> steps,
        int revision,
        string actorId,
        string reasonForChange) =>
        (new StepDecision(steps, revision, actorId, reasonForChange), null);

    public static (StepDecision? Allowed, KernelError? Error) DeniedTransition(FormQueryStatus status) =>
        (null, InvalidTransitionError(status));

    public static KernelError InvalidTransitionError(FormQueryStatus status) =>
        FormQueryErrors.InvalidTransition.WithMessage($"A query that is {status.ToString().ToLowerInvariant()} does not allow that step.");

    /// <summary>Raises <see cref="FormQueryChanged"/> and returns the query's new state.</summary>
    public static CommandResult<FormQueryState> Changed(
        ICommandContext context,
        FormQuery query,
        IReadOnlyList<KernelAssertionStep> steps,
        long version,
        int revision,
        string actorId,
        string reasonForChange,
        FormQueryScopeContext? scope = null)
    {
        context.Work.Raise(new FormQueryChanged(
            context.TenantId,
            query.Id,
            query.FormId,
            query.EnrollmentId,
            query.ObservationId,
            revision,
            query.Status,
            query.Origin,
            query.OwnerRole,
            query.Priority,
            actorId,
            reasonForChange,
            steps));
        return CommandResult<FormQueryState>.Success(FormQueryState.Of(query, version, scope));
    }
}
