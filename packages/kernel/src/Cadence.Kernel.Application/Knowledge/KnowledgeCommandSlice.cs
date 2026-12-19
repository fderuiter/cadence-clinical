using Cadence.Kernel.Application.Commands;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Application.Knowledge;

/// <summary>Self-registering command slice for knowledge and concept-registry commands.</summary>
internal sealed class KnowledgeCommandSlice : IKernelCommandSlice
{
    public void Register(IServiceCollection services) => services.AddKernelKnowledgeHandlers();
}
