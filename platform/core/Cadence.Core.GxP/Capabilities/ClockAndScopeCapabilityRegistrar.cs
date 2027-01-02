using System;

using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Core.GxP.Capabilities;

/// <summary>
/// Registers canonical Core GxP clock, scope guard, clinical write-lock, kernel lock, and residency default ports.
/// </summary>
internal sealed class ClockAndScopeCapabilityRegistrar : ICoreGxPCapabilityRegistrar
{
    public int Order => 100;

    public void RegisterServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IGxPClock>(sp =>
        {
            IClock inner = sp.GetService<IClock>() ?? SystemClock.Instance;
            return new KernelClockAdapter(inner);
        });
        services.TryAddSingleton<IGxPScopeGuard, DefaultGxPScopeGuard>();
        services.TryAddSingleton<IGxPClinicalWriteLock, UnavailableClinicalWriteLock>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IExceptionHandler, GxPClinicalScopeLockedExceptionHandler>());
        services.TryAddSingleton<IGxPIdentityResidencyPort, UnavailableIdentityResidencyPort>();
        services.TryAddSingleton<IGxPKernelLockClient, UnavailableKernelLockClient>();
        services.TryAddSingleton<IGxPKernelExportManifestPort, UnavailableKernelExportManifestPort>();
    }
}
