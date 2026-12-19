using Cadence.Kernel.Application.Commands;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Application.WorkQueues;

/// <summary>Self-registering command slice for work-queue commands.</summary>
internal sealed class WorkQueueCommandSlice : IKernelCommandSlice
{
    public void Register(IServiceCollection services) => services.AddKernelWorkQueueHandlers();
}
