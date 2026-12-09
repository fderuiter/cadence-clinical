using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;

namespace Cadence.Modules.Intelligence.Grounding.PlanStore;

/// <summary>Reads stored plans through a tenant-scoped context, so Row-Level Security limits every query.</summary>
public interface IAgentPlans
{
    /// <summary>The plan stored under <paramref name="version"/> in <paramref name="tenant"/>, or null.</summary>
    /// <param name="tenant">The tenant.</param>
    /// <param name="version">The kernel artifact version that names the plan.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<AgentPlan?> FindAsync(TenantId tenant, ArtifactVersionId version, CancellationToken cancellationToken);
}
