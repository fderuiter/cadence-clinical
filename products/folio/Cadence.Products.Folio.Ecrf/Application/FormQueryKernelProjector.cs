using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Products.Folio.Ecrf.Domain;

namespace Cadence.Products.Folio.Ecrf.Application;

/// <summary>
/// States a <see cref="FormQuery"/> step in <c>kernel.assertions</c> inside the query command's own transaction, so
/// <c>LockReadinessEvaluator</c> and <c>KernelLockRecords</c> never see a query the form does not hold, or miss one it does
/// (ADR-KERNEL-20261227-query-assertions-join-the-module-command).
/// </summary>
internal interface IFormQueryKernelProjector
{
    /// <summary>
    /// Takes the lock every step on a query of <paramref name="observationId"/> runs under. Call it before the command
    /// reads the query it changes or shares a scope lock (K-TX-4).
    /// </summary>
    Task LockAsync(ICommandContext context, ObservationId observationId, CancellationToken cancellationToken);

    /// <summary>Stages the assertions for <paramref name="steps"/>; nothing is saved until the query command commits.</summary>
    /// <returns>Why the kernel refuses a step, or null when every step is staged.</returns>
    Task<KernelError?> ProjectAsync(
        ICommandContext context,
        FormQuery query,
        int revision,
        string actorId,
        string reasonForChange,
        IReadOnlyList<KernelAssertionStep> steps,
        CancellationToken cancellationToken);
}

/// <summary>
/// Stages <see cref="RaiseQuery"/>, <see cref="AnswerQuery"/> or <see cref="RetractAssertion"/> for each
/// <see cref="KernelAssertionStep"/> as <c>svc:execution-queries</c>, through the kernel's <see cref="IQueryAssertionWriter"/>.
/// </summary>
internal sealed class FormQueryKernelProjector(IQueryAssertionWriter assertions) : IFormQueryKernelProjector
{
    public static string StepIdempotencyKey(KernelAssertionStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return $"execution-queries:{step.Kind}:{step.AssertionId.Value:D}";
    }

    public Task LockAsync(ICommandContext context, ObservationId observationId, CancellationToken cancellationToken) =>
        assertions.LockObservationAsync(context, observationId, cancellationToken);

    public async Task<KernelError?> ProjectAsync(
        ICommandContext context,
        FormQuery query,
        int revision,
        string actorId,
        string reasonForChange,
        IReadOnlyList<KernelAssertionStep> steps,
        CancellationToken cancellationToken)
    {
        foreach (var step in steps)
        {
            var key = StepIdempotencyKey(step);
            ICommand<AssertionState> command = step.Kind switch
            {
                KernelAssertionStepKind.Raise => new RaiseQuery(
                    context.TenantId,
                    step.AssertionId,
                    query.EnrollmentId,
                    query.ObservationId,
                    step.Text!,
                    key,
                    reasonForChange,
                    Revision: revision,
                    AssertedBy: actorId),
                KernelAssertionStepKind.Answer => new AnswerQuery(
                    context.TenantId,
                    step.AssertionId,
                    query.EnrollmentId,
                    step.TargetId!.Value,
                    step.Text!,
                    key,
                    reasonForChange,
                    Revision: revision,
                    AssertedBy: actorId),
                _ => new RetractAssertion(
                    context.TenantId,
                    step.AssertionId,
                    query.EnrollmentId,
                    step.TargetId!.Value,
                    key,
                    reasonForChange,
                    AssertedBy: actorId),
            };
            if (await assertions.StageAsync(context, MirrorFormQueryToKernel.Name, command, cancellationToken).ConfigureAwait(false) is { } refused)
            {
                return refused;
            }
        }

        return null;
    }
}
