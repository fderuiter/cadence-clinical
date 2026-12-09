using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Modules;
using Cadence.Modules.Intelligence.Grounding.PlanStore;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Modules.Intelligence.Infrastructure.Persistence;

/// <summary>Reads stored plans through a tenant-scoped context, so Row-Level Security limits every query.</summary>
internal sealed class AgentPlanReader(IModuleTenantContextFactory<IntelligenceDbContext> contexts) : IAgentPlans
{
    public async Task<AgentPlan?> FindAsync(TenantId tenant, ArtifactVersionId version, CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await db.Set<AgentPlan>().AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == version.Value, cancellationToken)
            .ConfigureAwait(false);
    }
}
