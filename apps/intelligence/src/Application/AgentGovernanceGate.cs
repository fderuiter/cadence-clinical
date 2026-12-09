using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Time;
using Cadence.Modules.Intelligence.Domain;

namespace Cadence.Modules.Intelligence.Application;

/// <summary>
/// The checks every model turn passes first (ADR-2630 §4.2, ADR-2631): the configuration version is still qualified in
/// the tenant on its current content, no kill switch covers the task (its own scope or <see cref="AgentControl.AllTasks"/>),
/// and no monthly budget that covers it is spent. Read fresh from the ledger on every call, so a switch flipped, a
/// suspension or a spent budget mid-run stops the run at its next turn.
/// </summary>
/// <param name="ledger">The tenant's controls, usage and qualifications.</param>
/// <param name="clock">The kernel clock, for the budget month.</param>
public sealed class AgentGovernanceGate(IAgentLedger ledger, IClock clock)
{
    /// <summary>
    /// The registered error that refuses the next turn of <paramref name="configuration"/> in <paramref name="tenant"/>,
    /// or null when it may go on. <paramref name="inFlightTokens"/> are the tokens the current run used so far, which the
    /// ledger does not count until the run completes.
    /// </summary>
    public async Task<KernelError?> RefusalAsync(
        TenantId tenant, TaskConfiguration configuration, long inFlightTokens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var qualification = (await ledger.QualificationsAsync(tenant, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(q => q.TaskKey == configuration.Key && q.TaskVersion == configuration.Version);
        if (TaskQualification.WhyNotUsable(qualification, configuration) is { } why)
        {
            return IntelligenceErrors.ConfigurationUnqualified.WithMessage(why);
        }

        return await ControlRefusalAsync(tenant, configuration.Key, inFlightTokens, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The kill switch or budget that refuses <paramref name="taskKey"/> now, or null.</summary>
    public async Task<KernelError?> ControlRefusalAsync(
        TenantId tenant, string taskKey, long inFlightTokens, CancellationToken cancellationToken)
    {
        var controls = (await ledger.ControlsAsync(tenant, cancellationToken).ConfigureAwait(false))
            .Where(c => c.Scope == AgentControl.AllTasks || c.Scope == taskKey)
            .ToList();
        if (controls.Any(c => !c.Enabled))
        {
            return IntelligenceErrors.AgentDisabled;
        }

        var since = AgentRunner.MonthStart(clock.UtcNow);
        foreach (var control in controls.Where(c => c.MonthlyTokenLimit is not null))
        {
            var used = await ledger.TokensUsedAsync(tenant, control.Scope == AgentControl.AllTasks ? null : taskKey, since, cancellationToken)
                .ConfigureAwait(false);
            if (used + Math.Max(0, inFlightTokens) >= control.MonthlyTokenLimit)
            {
                return IntelligenceErrors.BudgetExhausted;
            }
        }

        return null;
    }
}
