using System;

using Cadence.Core.GxP.Capabilities;
using Cadence.Telemetry;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cadence.Platform.Host.Capabilities;

/// <summary>
/// Registers runtime governance ports, readiness probes, and conditional recovery-epoch health checks
/// on <c>Cadence.Platform.Host</c>.
/// </summary>
internal sealed class RuntimeGovernanceHostCapabilityRegistrar : ICoreGxPHostCapabilityRegistrar
{
    public int Order => 400;

    public void RegisterServices(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        IHealthChecksBuilder healthChecks = services.AddHealthChecks();
        services.AddPlatformHostRuntimeGovernance(configuration, healthChecks);
        if (KernelPersistenceHostCapabilityRegistrar.IsKernelPersistenceEnabled(configuration))
        {
            healthChecks.AddCheck<KernelRecoveryEpochHealthCheck>(
                "kernel-recovery-epoch",
                tags: [CadenceTelemetryExtensions.ReadinessTag]);
        }
    }
}
