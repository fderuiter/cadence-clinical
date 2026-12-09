using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Modules.Intelligence.Domain;

namespace Cadence.Modules.Intelligence.Application;

/// <summary>What an auditor asks of the tenant's interaction ledger.</summary>
/// <param name="TaskKey">Only runs of this task, or every task when null.</param>
/// <param name="StudyRef">Only governed runs in this study (<c>study:&lt;id&gt;</c>), or every run when null.</param>
/// <param name="Limit">The most runs to return, newest first; clamped to 1 to 200.</param>
public sealed record AgentRunAuditQuery(string? TaskKey, string? StudyRef, int Limit);

/// <summary>
/// The auditor's read of the interaction ledger (21 CFR 11.10(e)): every person's runs in one tenant, under Row-Level
/// Security. The endpoint decides who may ask and shows only metadata and integrity, never prompts or answers.
/// </summary>
public interface IAgentRunAudit
{
    /// <summary>The tenant's runs matching <paramref name="query"/>, newest first.</summary>
    Task<IReadOnlyList<AgentRun>> RunsAsync(TenantId tenant, AgentRunAuditQuery query, CancellationToken cancellationToken);
}
