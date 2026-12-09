using Cadence.Kernel.Commands;

namespace Cadence.Modules.Intelligence.Domain;

/// <summary>
/// The registered errors of the governed agent runtime and its auditor view (K-ERR-1, ADR-2600 §4.5). Every refusal
/// happens before a model call and says the work can go on without AI (K-AI-8).
/// </summary>
public static class AgentRuntimeErrors
{
    /// <summary>The study does not exist, or the requester (or the agent acting for the requester) may not see it.</summary>
    public static readonly KernelError StudyNotVisible =
        new("M.Intelligence.Agent.StudyNotVisible", 404, "The study does not exist or you may not see it. The work can be done without AI.");

    /// <summary>The task's autonomy level is not one this runtime runs: it writes nothing but a Proposal (K-AI-1).</summary>
    public static readonly KernelError AutonomyNotSupported =
        new("M.Intelligence.Agent.AutonomyNotSupported", 422, "This AI task does not write proposals, so it cannot run here.");

    /// <summary>The run request is malformed: no study, no input, input too long or a missing idempotency key.</summary>
    public static readonly KernelError InvalidRequest =
        new("M.Intelligence.Agent.InvalidRequest", 422, "The agent run request is not valid.");

    /// <summary>The host provides no agent tools or no proposal writer, so a governed run cannot happen here.</summary>
    public static readonly KernelError RuntimeUnavailable =
        new("M.Intelligence.Agent.RuntimeUnavailable", 503, "The governed agent runtime is not available in this deployment. The work can be done without AI.");

    /// <summary>A run with the same idempotency key is still in progress.</summary>
    public static readonly KernelError RunInProgress =
        new("M.Intelligence.Agent.RunInProgress", 409, "An agent run with this idempotency key is still in progress.");

    /// <summary>The caller holds no auditor role, so the tenant-wide ledger view is refused.</summary>
    public static readonly KernelError AuditorRequired =
        new("M.Intelligence.Audit.AuditorRequired", 403, "Only an auditor or inspector may read every agent run in the tenant.");
}
