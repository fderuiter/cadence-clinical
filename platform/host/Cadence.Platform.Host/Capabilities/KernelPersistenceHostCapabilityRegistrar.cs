using System;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Capabilities;
using Cadence.Database;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Cadence.Platform.Host.Capabilities;

/// <summary>
/// Conditionally registers PostgreSQL Kernel persistence, runtime services, and
/// <see cref="PlatformDurableAuditVerifier"/> when Kernel persistence is enabled and configured.
/// </summary>
internal sealed class KernelPersistenceHostCapabilityRegistrar : ICoreGxPHostCapabilityRegistrar
{
    public int Order => 300;

    public void RegisterServices(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        if (!IsKernelPersistenceEnabled(configuration))
        {
            return;
        }

        services.AddCadencePostgresOptions(configuration, environment);
        string connectionString = CadenceDatabaseExtensions.ResolvePostgresConnectionString(configuration, environment);
        services.AddPlatformHostKernelRuntime(connectionString, configuration, environment);
        services.Replace(ServiceDescriptor.Singleton<IGxPDurableAuditVerifier, PlatformDurableAuditVerifier>());
    }

    internal static bool IsKernelPersistenceEnabled(IConfiguration configuration)
    {
        bool enableKernelPersistence = configuration.GetValue("PlatformHost:EnableKernelPersistence", defaultValue: true);
        string? configuredConnectionString = configuration.GetConnectionString("cadence")
            ?? configuration["POSTGRES_CONNECTION_STRING"];
        return enableKernelPersistence && !string.IsNullOrWhiteSpace(configuredConnectionString);
    }
}
