using Cadence.Kernel.Application.Commands;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Application.Protocol;

/// <summary>Self-registering command slice for protocol lifecycle commands and legacy request-hash handling.</summary>
internal sealed class ProtocolCommandSlice : IKernelCommandSlice
{
    public void Register(IServiceCollection services)
    {
        services.AddKernelProtocolHandlers();
        services.TryAddEnumerable(
            ServiceDescriptor.Transient<IProtocolSubmissionCheck, ProtocolTerminologySubsetCheck>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ILegacyRequestHashProvider, ImportProtocolDraftLegacyRequestHashProvider>());
    }
}
