using Cadence.Kernel.Application.Commands;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Application.Evidence;

/// <summary>Self-registering command slice for evidence, observation, assertion, and collection commands.</summary>
internal sealed class EvidenceCommandSlice : IKernelCommandSlice
{
    public void Register(IServiceCollection services)
    {
        services.AddKernelEvidenceHandlers();
        services.AddKernelObservationHandlers();
        services.AddKernelAssertionHandlers();
        services.AddKernelCollectionHandlers();
    }
}
