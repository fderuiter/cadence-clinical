using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Identity;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Application.Trust;

/// <summary>Self-registering command slice for trust, attestation, authority, and qualification commands.</summary>
internal sealed class TrustCommandSlice : IKernelCommandSlice
{
    public void Register(IServiceCollection services)
    {
        services.AddKernelTrustHandlers();
        services.AddKernelAuthorityHandlers();
        services.TryAddScoped<AccountSecurityStewardshipService>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ICommandTargetResolver, AttestCommandTargetResolver>());
    }
}
