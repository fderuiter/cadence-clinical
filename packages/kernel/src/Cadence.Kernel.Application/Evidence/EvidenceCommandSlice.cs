using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Modules;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Application.Evidence;

/// <summary>Self-registering command slice for evidence, observation, assertion, and collection commands.</summary>
internal sealed class EvidenceCommandSlice : IKernelCommandSlice
{
    public void Register(IServiceCollection services)
    {
        services.AddKernelEvidenceHandlers();
        services.AddKernelObservationHandlers();
        services.AddKernelAssertionHandlers();
        services.TryAddScoped<IQueryAssertionWriter, QueryAssertionWriter>();
        services.AddKernelCollectionHandlers();
    }
}
