using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;

namespace Cadence.Kernel.Application.Evidence;

/// <summary>
/// Runs the kernel's own query handlers against the unit of work of a running module command
/// (ADR-KERNEL-20261227-query-assertions-join-the-module-command).
/// </summary>
internal sealed class QueryAssertionWriter(
    IAuthorizer authorizer,
    ICommandHandler<RaiseQuery, AssertionState> raise,
    ICommandHandler<AnswerQuery, AssertionState> answer,
    ICommandHandler<RetractAssertion, AssertionState> retract) : IQueryAssertionWriter
{
    public Task LockObservationAsync(ICommandContext context, ObservationId observation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Work.LockAsync<Observation>(observation, cancellationToken);
    }

    public async Task<KernelError?> StageAsync(
        ICommandContext context,
        string serviceAccount,
        ICommand<AssertionState> step,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceAccount);
        ArgumentNullException.ThrowIfNull(step);
        if (step.TenantId != context.TenantId)
        {
            throw new ArgumentException("A query step belongs to the tenant of the command that takes it.", nameof(step));
        }

        var stepContext = new StepContext(context, Actor.ServiceAccount(serviceAccount));
        var decision = await authorizer.AuthorizeAsync(stepContext.Actor, step, cancellationToken).ConfigureAwait(false);
        if (!decision.Permitted)
        {
            var reason = decision.Reason ?? KernelErrors.AuthorizationDenied.Message;
            return KernelErrors.AuthorizationDenied.WithMessage(reason) with
            {
                Explanation = (decision with { Reason = reason }).Explain(step.GetType().Name),
            };
        }

        var result = step switch
        {
            RaiseQuery command => await raise.HandleAsync(command, stepContext, cancellationToken).ConfigureAwait(false),
            AnswerQuery command => await answer.HandleAsync(command, stepContext, cancellationToken).ConfigureAwait(false),
            RetractAssertion command => await retract.HandleAsync(command, stepContext, cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentException($"{step.GetType().Name} is not a query step.", nameof(step)),
        };
        return result.Error;
    }

    private sealed class StepContext(ICommandContext command, Actor actor) : ICommandContext
    {
        public Actor Actor => actor;

        public TenantId TenantId => command.TenantId;

        public DateTimeOffset RecordedAt => command.RecordedAt;

        public Guid ActivityId => command.ActivityId;

        public IKernelUnitOfWork Work => command.Work;
    }
}
