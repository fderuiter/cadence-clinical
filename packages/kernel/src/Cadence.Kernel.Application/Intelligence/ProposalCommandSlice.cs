using Cadence.Kernel.Application.Commands;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Application.Intelligence;

/// <summary>Self-registering command slice for governed AI proposal commands.</summary>
internal sealed class ProposalCommandSlice : IKernelCommandSlice
{
    public void Register(IServiceCollection services) => services.AddKernelProposalHandlers();
}
