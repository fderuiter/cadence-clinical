using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Cadence.Core.GxP.Capabilities;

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
