using Cadence.Kernel.Application.Commands;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Application.Governance;

/// <summary>Self-registering command slice for governance and legal-hold commands.</summary>
internal sealed class GovernanceCommandSlice : IKernelCommandSlice
{
    public void Register(IServiceCollection services) => services.AddKernelGovernanceHandlers();
}
