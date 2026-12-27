using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;

namespace Cadence.Kernel.Modules;

/// <summary>
/// States a module's query step as a kernel assertion inside the module command that takes the step, so the module's
/// query and the assertion commit or roll back together (K-TX-1 as amended, K-TX-2,
/// ADR-KERNEL-20261227-query-assertions-join-the-module-command). The kernel keeps its own rules for the assertion: the
/// service account must hold the step's capability, and the step is decided by the handler of <see cref="RaiseQuery"/>,
/// <see cref="AnswerQuery"/> or <see cref="RetractAssertion"/>.
/// </summary>
public interface IQueryAssertionWriter
{
    /// <summary>
    /// Takes the exclusive advisory lock of the observation the query is about and holds it until the command has
    /// committed or failed. Call it before the command reads the query it changes or shares any scope lock (K-TX-4), so
    /// that steps on one value's queries run one after another and never overlap its verification.
    /// </summary>
    Task LockObservationAsync(ICommandContext context, ObservationId observation, CancellationToken cancellationToken);

    /// <summary>
    /// Adds the assertion for <paramref name="step"/> to the running command, after the command has loaded or added its own
    /// aggregate. Nothing is saved until the command commits. A command states at most one assertion.
    /// </summary>
    /// <param name="context">The running module command.</param>
    /// <param name="serviceAccount">The service account that states the assertion; the step's <c>AssertedBy</c> names who is behind it.</param>
    /// <param name="step">A <see cref="RaiseQuery"/>, <see cref="AnswerQuery"/> or <see cref="RetractAssertion"/>.</param>
    /// <param name="cancellationToken">Cancels the step.</param>
    /// <returns>Why the kernel refuses the step, which the command must return, or null when it is staged.</returns>
    Task<KernelError?> StageAsync(
        ICommandContext context,
        string serviceAccount,
        ICommand<AssertionState> step,
        CancellationToken cancellationToken);
}
