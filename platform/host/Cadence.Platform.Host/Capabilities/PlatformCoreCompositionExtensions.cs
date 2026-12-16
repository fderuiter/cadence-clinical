using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Cadence.Core.GxP.Capabilities;
using Cadence.Core.GxP.Modules;
using Cadence.Telemetry;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cadence.Platform.Host;

/// <summary>
/// Composition extensions wiring modular <see cref="ICoreGxPHostCapabilityRegistrar"/> implementations
/// for <c>Cadence.Platform.Host</c> in deterministic order.
/// </summary>
internal static class PlatformCoreCompositionExtensions
{
    private static readonly Lazy<ICoreGxPHostCapabilityRegistrar[]> HostCapabilityRegistrars =
        new(DiscoverHostCapabilityRegistrars);

    /// <summary>
    /// Registers Core GxP foundation services, DDF compilers, Kernel HTTP bridges, conditional Kernel persistence,
    /// and runtime governance checks via self-registering <see cref="ICoreGxPHostCapabilityRegistrar"/> implementations.
    /// </summary>
    /// <param name="services">Host service collection.</param>
    /// <param name="configuration">Host configuration.</param>
    /// <param name="environment">Host environment.</param>
    public static IServiceCollection AddCadencePlatformCore(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        foreach (ICoreGxPHostCapabilityRegistrar registrar in HostCapabilityRegistrars.Value)
        {
            registrar.RegisterServices(services, configuration, environment);
        }

        return services;
    }

    /// <summary>
    /// Registers the named <c>platform</c> OpenAPI document (Core endpoints and ungrouped host probes)
    /// alongside one isolated OpenAPI document for every <see cref="ICadenceProductModule"/> registered in
    /// <see cref="GxPModuleRegistry"/>.
    /// </summary>
    /// <param name="services">Host service collection.</param>
    /// <returns>The configured <see cref="IServiceCollection"/>.</returns>
    public static IServiceCollection AddCadencePlatformOpenApiDocuments(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddCadenceOpenApiDocument("platform", includeUngrouped: true);

        GxPModuleRegistry? registry = services
            .FirstOrDefault(static d => d.ServiceType == typeof(GxPModuleRegistry) && d.ImplementationInstance is GxPModuleRegistry)
            ?.ImplementationInstance as GxPModuleRegistry;

        if (registry is not null)
        {
            foreach (GxPModuleDescriptor descriptor in registry.Descriptors)
            {
                services.AddCadenceOpenApiDocument(descriptor.ModuleName, includeUngrouped: false);
            }
        }

        return services;
    }

    private static ICoreGxPHostCapabilityRegistrar[] DiscoverHostCapabilityRegistrars()
    {
        Assembly hostAssembly = typeof(PlatformCoreCompositionExtensions).Assembly;
        return GetLoadableTypes(hostAssembly)
            .Where(static type =>
                type is { IsClass: true, IsAbstract: false }
                && typeof(ICoreGxPHostCapabilityRegistrar).IsAssignableFrom(type)
                && type.GetConstructor(Type.EmptyTypes) is not null)
            .Select(static type => (ICoreGxPHostCapabilityRegistrar)Activator.CreateInstance(type)!)
            .OrderBy(static registrar => registrar.Order)
            .ThenBy(static registrar => registrar.GetType().FullName, StringComparer.Ordinal)
            .ToArray();
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }
}
