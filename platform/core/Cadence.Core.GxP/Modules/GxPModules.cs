using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

using Cadence.Core.GxP.Capabilities;

using MassTransit;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Modules;

/// <summary>Modular monolith registration contract implemented by every Cadence product module.</summary>
public interface ICadenceProductModule
{
    /// <summary>Canonical product module name (e.g. <c>Blueprint</c>, <c>Folio</c>, <c>Atlas</c>, <c>Beacon</c>, <c>Assure</c>).</summary>
    string ModuleName { get; }

    /// <summary>Dedicated PostgreSQL schema owned by this product module.</summary>
    string SchemaName { get; }

    /// <summary>Canonical HTTP API route prefix (e.g. <c>/api/v1/folio</c>).</summary>
    string RoutePrefix { get; }

    /// <summary>Registers module services, handlers, and persistence into the host container.</summary>
    /// <param name="services">Host service collection.</param>
    /// <param name="configuration">Host configuration.</param>
    void RegisterServices(IServiceCollection services, IConfiguration configuration);

    /// <summary>Maps module Minimal API endpoints into the host route builder.</summary>
    /// <param name="endpoints">Host endpoint route builder.</param>
    void MapEndpoints(IEndpointRouteBuilder endpoints);
}

/// <summary>
/// Optional MassTransit registration contract implemented by product modules that register
/// consumers, sagas, or Entity Framework transactional outboxes on the shared platform bus.
/// </summary>
public interface ICadenceMassTransitModule
{
    /// <summary>Configures module consumers and transactional outbox hooks on the host bus.</summary>
    /// <param name="bus">Host MassTransit bus registration configurator.</param>
    /// <param name="configuration">Host configuration.</param>
    void ConfigureMassTransit(IBusRegistrationConfigurator bus, IConfiguration configuration);
}

/// <summary>
/// Optional HTTP middleware registration contract implemented by product modules that require
/// module-scoped request pipeline hooks in <c>Cadence.Platform.Host</c>.
/// </summary>
public interface ICadenceProductMiddlewareModule
{
    /// <summary>Configures module-scoped HTTP middleware on the host application pipeline.</summary>
    /// <param name="app">Host application builder.</param>
    void ConfigureMiddleware(IApplicationBuilder app);
}

/// <summary>Public discovery descriptor for a registered <see cref="ICadenceProductModule"/>.</summary>
/// <param name="ModuleName">Canonical module name.</param>
/// <param name="SchemaName">Dedicated PostgreSQL schema name.</param>
/// <param name="RoutePrefix">Canonical HTTP route prefix.</param>
public sealed record GxPModuleDescriptor(string ModuleName, string SchemaName, string RoutePrefix);

/// <summary>Registry of active <see cref="ICadenceProductModule"/> instances composed into the platform host.</summary>
public sealed class GxPModuleRegistry
{
    private readonly List<ICadenceProductModule> _modules = [];
    private readonly List<GxPModuleDescriptor> _descriptors = [];

    /// <summary>Ordered list of registered product modules.</summary>
    public IReadOnlyList<ICadenceProductModule> Modules => _modules;

    /// <summary>Discovery metadata for all registered product modules.</summary>
    public IReadOnlyList<GxPModuleDescriptor> Descriptors => _descriptors;

    internal bool TryRegister(ICadenceProductModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (_modules.Any(m => string.Equals(m.ModuleName, module.ModuleName, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        _modules.Add(module);
        _descriptors.Add(new GxPModuleDescriptor(module.ModuleName, module.SchemaName, module.RoutePrefix));
        return true;
    }
}

/// <summary>Dependency injection and endpoint composition extensions for <c>Cadence.Core.GxP</c>.</summary>
public static class CadenceCoreGxPServiceCollectionExtensions
{
    private const string ProductAssemblyPrefix = "Cadence.Products.";

    private static readonly Lazy<ICoreGxPCapabilityRegistrar[]> CoreCapabilityRegistrars = new(DiscoverCoreCapabilityRegistrars);

    /// <summary>Registers canonical GxP clock, scope guard, authority evaluator, Merkle audit, e-signature, command pipeline, and module registry.</summary>
    /// <param name="services">Host service collection.</param>
    public static IServiceCollection AddCadenceCoreGxP(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        foreach (ICoreGxPCapabilityRegistrar registrar in CoreCapabilityRegistrars.Value)
        {
            registrar.RegisterServices(services);
        }

        GetOrAddRegistry(services);

        return services;
    }

    /// <summary>Registers a <typeparamref name="TModule"/> into the host service collection and <see cref="GxPModuleRegistry"/>.</summary>
    /// <typeparam name="TModule">Product module type.</typeparam>
    /// <param name="services">Host service collection.</param>
    /// <param name="configuration">Host configuration.</param>
    public static IServiceCollection AddCadenceProductModule<TModule>(
        this IServiceCollection services,
        IConfiguration configuration)
        where TModule : class, ICadenceProductModule, new()
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var module = new TModule();
        RegisterModule(services, configuration, module);
        return services;
    }

    /// <summary>
    /// Discovers and registers all concrete <see cref="ICadenceProductModule"/> implementations in deterministic
    /// <see cref="ICadenceProductModule.ModuleName"/> order so hosts never need per-product registration lines.
    /// </summary>
    /// <param name="services">Host service collection.</param>
    /// <param name="configuration">Host configuration.</param>
    /// <param name="assemblies">
    /// Optional explicit assemblies to scan. When omitted, scans all <c>Cadence.Products.*</c> assemblies
    /// available in the application base directory and current app domain (excluding contracts and test assemblies).
    /// </param>
    /// <returns>The configured <see cref="IServiceCollection"/>.</returns>
    public static IServiceCollection AddCadenceProductModules(
        this IServiceCollection services,
        IConfiguration configuration,
        IEnumerable<Assembly>? assemblies = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        IEnumerable<Assembly> targetAssemblies = assemblies ?? DiscoverProductAssemblies();
        List<ICadenceProductModule> modules = DiscoverModules(targetAssemblies);
        foreach (ICadenceProductModule module in modules)
        {
            RegisterModule(services, configuration, module);
        }

        return services;
    }

    /// <summary>
    /// Configures MassTransit consumers and transactional outboxes for every registered product module
    /// implementing <see cref="ICadenceMassTransitModule"/> in deterministic registry order.
    /// </summary>
    /// <param name="bus">Host MassTransit bus registration configurator.</param>
    /// <param name="services">Host service collection containing the populated <see cref="GxPModuleRegistry"/>.</param>
    /// <param name="configuration">Host configuration.</param>
    /// <returns>The configured <see cref="IBusRegistrationConfigurator"/>.</returns>
    public static IBusRegistrationConfigurator ConfigureCadenceProductModules(
        this IBusRegistrationConfigurator bus,
        IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        GxPModuleRegistry registry = GetOrAddRegistry(services);
        foreach (ICadenceProductModule module in registry.Modules)
        {
            if (module is ICadenceMassTransitModule massTransitModule)
            {
                massTransitModule.ConfigureMassTransit(bus, configuration);
            }
        }

        return bus;
    }

    /// <summary>
    /// Configures HTTP middleware for every registered product module implementing
    /// <see cref="ICadenceProductMiddlewareModule"/> in deterministic <see cref="GxPModuleRegistry.Modules"/> order.
    /// </summary>
    /// <param name="app">Host application builder.</param>
    /// <returns>The configured <see cref="IApplicationBuilder"/>.</returns>
    public static IApplicationBuilder UseCadenceProductModules(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        GxPModuleRegistry? registry = app.ApplicationServices.GetService<GxPModuleRegistry>();
        if (registry is null)
        {
            return app;
        }

        foreach (ICadenceProductModule module in registry.Modules)
        {
            if (module is ICadenceProductMiddlewareModule middlewareModule)
            {
                middlewareModule.ConfigureMiddleware(app);
            }
        }

        return app;
    }

    /// <summary>Maps HTTP endpoints for every <see cref="ICadenceProductModule"/> registered in <see cref="GxPModuleRegistry"/>.</summary>
    /// <param name="endpoints">Host endpoint route builder.</param>
    public static IEndpointRouteBuilder MapCadenceProductModules(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        GxPModuleRegistry? registry = endpoints.ServiceProvider.GetService<GxPModuleRegistry>();
        if (registry is null)
        {
            return endpoints;
        }

        foreach (ICadenceProductModule module in registry.Modules)
        {
            RouteGroupBuilder moduleGroup = endpoints.MapGroup(string.Empty).WithGroupName(module.ModuleName);
            module.MapEndpoints(moduleGroup);
        }

        return endpoints;
    }

    private static void RegisterModule(
        IServiceCollection services,
        IConfiguration configuration,
        ICadenceProductModule module)
    {
        GxPModuleRegistry registry = GetOrAddRegistry(services);
        if (registry.TryRegister(module))
        {
            module.RegisterServices(services, configuration);
        }
    }

    private static List<Assembly> DiscoverProductAssemblies()
    {
        var discovered = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic)
            {
                continue;
            }

            string? name = assembly.GetName().Name;
            if (IsCandidateProductAssemblyName(name))
            {
                discovered.TryAdd(name!, assembly);
            }
        }

        string baseDirectory = AppContext.BaseDirectory;
        if (Directory.Exists(baseDirectory))
        {
            string[] candidateFiles = Directory.GetFiles(
                baseDirectory,
                ProductAssemblyPrefix + "*.dll",
                SearchOption.TopDirectoryOnly);
            Array.Sort(candidateFiles, StringComparer.OrdinalIgnoreCase);

            foreach (string filePath in candidateFiles)
            {
                string assemblyName = Path.GetFileNameWithoutExtension(filePath);
                if (!IsCandidateProductAssemblyName(assemblyName) || discovered.ContainsKey(assemblyName))
                {
                    continue;
                }

                Assembly loaded = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(assemblyName));
                discovered.TryAdd(assemblyName, loaded);
            }
        }

        return [.. discovered.OrderBy(static pair => pair.Key, StringComparer.OrdinalIgnoreCase).Select(static pair => pair.Value)];
    }

    private static bool IsCandidateProductAssemblyName(string? assemblyName) =>
        !string.IsNullOrWhiteSpace(assemblyName)
        && assemblyName.StartsWith(ProductAssemblyPrefix, StringComparison.Ordinal)
        && !assemblyName.EndsWith(".Contracts", StringComparison.OrdinalIgnoreCase)
        && !assemblyName.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
        && !assemblyName.EndsWith(".resources", StringComparison.OrdinalIgnoreCase);

    private static List<ICadenceProductModule> DiscoverModules(IEnumerable<Assembly> assemblies)
    {
        var moduleTypes = new HashSet<Type>();
        foreach (Assembly assembly in assemblies)
        {
            if (assembly is null)
            {
                continue;
            }

            foreach (Type type in GetLoadableTypes(assembly))
            {
                if (type is { IsClass: true, IsAbstract: false, IsPublic: true }
                    && typeof(ICadenceProductModule).IsAssignableFrom(type)
                    && type.GetConstructor(Type.EmptyTypes) is not null)
                {
                    moduleTypes.Add(type);
                }
            }
        }

        return moduleTypes
            .Select(static type => (ICadenceProductModule)Activator.CreateInstance(type)!)
            .OrderBy(static module => module.ModuleName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static module => module.GetType().FullName, StringComparer.Ordinal)
            .ToList();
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

    private static ICoreGxPCapabilityRegistrar[] DiscoverCoreCapabilityRegistrars()
    {
        Assembly coreAssembly = typeof(CadenceCoreGxPServiceCollectionExtensions).Assembly;
        return GetLoadableTypes(coreAssembly)
            .Where(static type =>
                type is { IsClass: true, IsAbstract: false }
                && typeof(ICoreGxPCapabilityRegistrar).IsAssignableFrom(type)
                && type.GetConstructor(Type.EmptyTypes) is not null)
            .Select(static type => (ICoreGxPCapabilityRegistrar)Activator.CreateInstance(type)!)
            .OrderBy(static registrar => registrar.Order)
            .ThenBy(static registrar => registrar.GetType().FullName, StringComparer.Ordinal)
            .ToArray();
    }

    private static GxPModuleRegistry GetOrAddRegistry(IServiceCollection services)
    {
        ServiceDescriptor? existing = services.FirstOrDefault(
            static d => d.ServiceType == typeof(GxPModuleRegistry) && d.ImplementationInstance is GxPModuleRegistry);
        if (existing?.ImplementationInstance is GxPModuleRegistry registry)
        {
            return registry;
        }

        var created = new GxPModuleRegistry();
        services.AddSingleton(created);
        return created;
    }
}
