using System;
using System.IO;

using Cadence.Kernel.Runtime;
using Cadence.Testing.Security;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Testing.Hosting;

/// <summary>
/// Host settings for tests that boot a real service <c>Program</c> through <c>WebApplicationFactory</c>.
/// Production code has no fallback connection string, so a test host must supply one explicitly.
/// </summary>
public static class TestHostSettings
{
    /// <summary>
    /// A syntactically valid, credential-free PostgreSQL connection string. It is never opened: the test
    /// factories replace the DbContext provider (InMemory, SQLite or a Testcontainers instance).
    /// </summary>
    public const string PostgresConnectionString = "Host=localhost;Port=5432;Database=cadence_test;Username=cadence_test";

    /// <summary>Supplies <see cref="PostgresConnectionString"/> as <c>POSTGRES_CONNECTION_STRING</c> so startup validation passes.</summary>
    public static IWebHostBuilder UseTestPostgresConnectionString(this IWebHostBuilder builder) =>
        builder
            .UseSetting("POSTGRES_CONNECTION_STRING", PostgresConnectionString)
            .ConfigureServices(services =>
            {
                // The dummy connection string is never opened in unit-test hosts; remove the live
                // PostgreSQL readiness probes (by type name so Cadence.Testing stays decoupled from
                // Cadence.Kernel.Persistence) so admission gating does not fail with 503 on fake hosts.
                for (int i = services.Count - 1; i >= 0; i--)
                {
                    ServiceDescriptor descriptor = services[i];
                    if ((descriptor.ServiceType == typeof(IOperationFamilyReadinessDependency)
                            && (descriptor.ImplementationType?.Name is "KernelDatabaseReadinessDependency" or "KernelValidationReadinessDependency"
                                || descriptor.ImplementationFactory?.Method.ReturnType.Name is "KernelDatabaseReadinessDependency" or "KernelValidationReadinessDependency"))
                        || descriptor.ServiceType == typeof(IOperationFamilyRequalificationLatchStore))
                    {
                        services.RemoveAt(i);
                    }
                }
            });

    /// <summary>Supplies an isolated filesystem <c>Storage</c> configuration so <c>AddCadenceStorage</c> startup validation passes in every environment.</summary>
    public static IWebHostBuilder UseTestStorage(this IWebHostBuilder builder) =>
        builder
            .UseSetting("Storage:Provider", "filesystem")
            .UseSetting("Storage:RootPath", Path.Combine(Path.GetTempPath(), $"cadence-test-storage-{Guid.NewGuid():N}"));

    /// <summary>
    /// Supplies the Platform Host's module connection string and disables in-process kernel persistence as host
    /// settings, so top-level <c>Program</c> registration sees them before <c>Build()</c> (app configuration added
    /// through <c>ConfigureAppConfiguration</c> is applied too late for minimal-hosting module composition).
    /// </summary>
    public static IWebHostBuilder UseTestPlatformHostSettings(
        this IWebHostBuilder builder,
        string connectionString = PostgresConnectionString) =>
        builder
            .UseSetting("PlatformHost:EnableKernelPersistence", "false")
            .UseSetting("ConnectionStrings:cadence", connectionString)
            .UseTestBiometricLivenessKey()
            .UseTestAuditCheckpointKey()
            .UseTestExportSigningKey()
            .UseTestBeaconComprehensionKey()
            .ConfigureServices((context, services) =>
            {
                bool kernelPersistenceDisabled = string.Equals(
                    context.Configuration["PlatformHost:EnableKernelPersistence"],
                    "false",
                    StringComparison.OrdinalIgnoreCase);
                bool hasRemoteKernel = !string.IsNullOrWhiteSpace(context.Configuration["KERNEL_SERVICE_URL"]);
                if (kernelPersistenceDisabled && !hasRemoteKernel)
                {
                    for (int i = services.Count - 1; i >= 0; i--)
                    {
                        ServiceDescriptor descriptor = services[i];
                        if (descriptor.ServiceType == typeof(IOperationFamilyReadinessDependency)
                            && (descriptor.ImplementationType?.Name == "KernelValidationReadinessDependency"
                                || descriptor.ImplementationFactory?.Method.ReturnType.Name == "KernelValidationReadinessDependency"))
                        {
                            services.RemoveAt(i);
                        }
                    }
                }
            });
}
