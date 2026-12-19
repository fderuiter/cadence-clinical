using Cadence.Kernel.Api.Runtime;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Validation;
using Cadence.Telemetry;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Host.Composition;

/// <summary>Host slice registering runtime identity, alert redaction, readiness dependencies, and health checks.</summary>
internal sealed class RuntimeReadinessHostSlice : IKernelHostSlice
{
    public int Order => 60;

    public void ConfigureServices(KernelHostContext context)
    {
        var services = context.Services;
        services.AddSingleton<IAlertPayloadRedactor>(AllowlistAlertPayloadRedactor.Instance);
        services.AddSingleton(new RuntimeHostIdentity(
            HostName: "Cadence.Kernel.Host",
            ActiveReleaseDigest: context.Configuration["RELEASE_IMAGE_DIGEST"],
            ActiveConfigRevisionId: context.Configuration["CONFIG_REVISION_ID"]));
        services.AddSingleton(sp =>
            new KernelValidationReadinessDependency(
                KernelValidationReadinessDependency.CreateLiveRegistryProbe(
                    sp.GetService<IConceptRegistry>(),
                    sp.GetService<IStandardsRegistry>(),
                    sp.GetService<IValidationFindings>()),
                sp.GetRequiredService<IClock>()));
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IOperationFamilyReadinessDependency, KernelValidationReadinessDependency>(
                sp => sp.GetRequiredService<KernelValidationReadinessDependency>()));
        services.AddSingleton(sp =>
            new KernelDatabaseHealthCheck(
                context.ConnectionString,
                sp.GetRequiredService<IKernelWriteAuthorityGuard>()));
        services.AddSingleton<OperationFamilyReadinessHealthCheck>();
        services.AddHealthChecks()
            .AddCheck<KernelDatabaseHealthCheck>("kernel-database", tags: [CadenceTelemetryExtensions.ReadinessTag])
            .AddCheck<OperationFamilyReadinessHealthCheck>("operation-family-readiness", tags: [CadenceTelemetryExtensions.ReadinessTag]);
    }
}
