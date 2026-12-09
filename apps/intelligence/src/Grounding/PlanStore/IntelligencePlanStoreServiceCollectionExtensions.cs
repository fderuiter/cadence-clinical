using System.Linq;

using Cadence.Kernel.Modules;
using Cadence.Modules.Intelligence.Infrastructure.Persistence;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Modules.Intelligence.Grounding.PlanStore;

/// <summary>Registers the module side of the plan store (ADR-2633 §4.7): the store command and the tenant-scoped reader.</summary>
public static class IntelligencePlanStoreServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="StoreAgentPlan"/> to the kernel pipeline and <see cref="IAgentPlans"/>. Call it after
    /// <c>AddCadenceIntelligenceModule</c>, which registers the module's command store and tenant context. The host's
    /// <c>IPlanArtifactStore</c> sends the command and registers the kernel artifact version (ADR-2632).
    /// </summary>
    public static IServiceCollection AddIntelligencePlanStore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(d => d.ServiceType == typeof(ICommandHandler<StoreAgentPlan, AgentPlanState>)))
        {
            return services;
        }

        services
            .AddCommandHandler<StoreAgentPlan, AgentPlanState, StoreAgentPlanHandler>()
            .AddCommandValidator<StoreAgentPlan, StoreAgentPlanValidator>();
        services.TryAddSingleton<IAgentPlans, AgentPlanReader>();
        return services;
    }
}
