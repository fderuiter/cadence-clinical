using Cadence.Kernel.Application.Commands;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Application.Execution;

/// <summary>Self-registering command slice for study, site, effectivity, and participant execution commands.</summary>
internal sealed class ExecutionCommandSlice : IKernelCommandSlice
{
    public void Register(IServiceCollection services)
    {
        services.AddKernelExecutionHandlers();
        services.AddKernelStudyHandlers();
        services.AddKernelEffectivityHandlers();
        services.TryAddEnumerable(ServiceDescriptor.Transient<ISubscriptionScopingRule, RegisterStudyScopingRule>());
        services.TryAddEnumerable(ServiceDescriptor.Transient<ISubscriptionScopingRule, RegisterStudyWithInitialProtocolScopingRule>());
        services.TryAddEnumerable(ServiceDescriptor.Transient<ISubscriptionScopingRule, RegisterSiteScopingRule>());
        services.TryAddEnumerable(ServiceDescriptor.Transient<ISubscriptionScopingRule, DeclareEffectivityScopingRule>());
        services.TryAddEnumerable(ServiceDescriptor.Transient<ISubscriptionScopingRule, ChangeEffectivityStatusScopingRule>());
        services.TryAddEnumerable(ServiceDescriptor.Transient<ISubscriptionScopingRule, RegisterParticipantScopingRule>());
    }
}
