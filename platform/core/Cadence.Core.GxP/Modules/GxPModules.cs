using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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

    internal void Register(ICadenceProductModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (_modules.Any(m => string.Equals(m.ModuleName, module.ModuleName, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _modules.Add(module);
        _descriptors.Add(new GxPModuleDescriptor(module.ModuleName, module.SchemaName, module.RoutePrefix));
    }
}

/// <summary>Dependency injection and endpoint composition extensions for <c>Cadence.Core.GxP</c>.</summary>
public static class CadenceCoreGxPServiceCollectionExtensions
{
    /// <summary>Registers canonical GxP clock, scope guard, authority evaluator, Merkle audit, e-signature, command pipeline, and module registry.</summary>
    /// <param name="services">Host service collection.</param>
    public static IServiceCollection AddCadenceCoreGxP(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IGxPClock>(sp =>
        {
            IClock inner = sp.GetService<IClock>() ?? SystemClock.Instance;
            return new KernelClockAdapter(inner);
        });
        services.TryAddSingleton<IGxPAuthorityStore, InMemoryGxPAuthorityStore>();
        services.TryAddSingleton<IGxPScopeGuard, DefaultGxPScopeGuard>();
        services.TryAddSingleton<IGxPClinicalWriteLock, UnavailableClinicalWriteLock>();
        services.TryAddSingleton<IGxPAuthorityEvaluator, DefaultGxPAuthorityEvaluator>();
        services.TryAddSingleton<IGxPMerkleAuditService, InMemoryGxPMerkleAuditService>();
        services.TryAddSingleton<IGxPESignatureService, GxPESignatureService>();
        services.TryAddSingleton<GxPCommandIdempotencyStore>();
        services.TryAddScoped<IGxPCommandDispatcher, GxPCommandDispatcher>();
        services.TryAddSingleton<IGxPEnrollmentService, InMemoryGxPEnrollmentService>();
        services.TryAddScoped<IGxPCommandHandler<ScreenEnrollmentCommand, GxPEnrollmentRecord>, ScreenEnrollmentCommandHandler>();
        services.TryAddScoped<IGxPCommandHandler<ChangeEnrollmentStatusCommand, GxPEnrollmentRecord>, ChangeEnrollmentStatusCommandHandler>();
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
        GxPModuleRegistry registry = GetOrAddRegistry(services);
        registry.Register(module);
        module.RegisterServices(services, configuration);
        return services;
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
            module.MapEndpoints(endpoints);
        }

        return endpoints;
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
