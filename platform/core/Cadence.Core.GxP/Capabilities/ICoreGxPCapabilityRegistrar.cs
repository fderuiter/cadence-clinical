using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cadence.Core.GxP.Capabilities;

/// <summary>
/// Modular dependency injection registrar for a cohesive <c>Cadence.Core.GxP</c> capability domain.
/// Implementations are discovered deterministically by <c>AddCadenceCoreGxP()</c> in ascending
/// <see cref="Order"/> order.
/// </summary>
public interface ICoreGxPCapabilityRegistrar
{
    /// <summary>Deterministic registration order key (lower values execute first).</summary>
    int Order { get; }

    /// <summary>Registers services for this Core GxP capability into <paramref name="services"/>.</summary>
    /// <param name="services">Target service collection.</param>
    void RegisterServices(IServiceCollection services);
}

/// <summary>
/// Configuration- and environment-aware host capability registrar for <c>Cadence.Platform.Host</c>
/// durable stores, kernel bridges, and runtime governance services.
/// Implementations are discovered deterministically in ascending <see cref="Order"/> order.
/// </summary>
public interface ICoreGxPHostCapabilityRegistrar
{
    /// <summary>Deterministic registration order key (lower values execute first).</summary>
    int Order { get; }

    /// <summary>
    /// Registers host-level Core GxP services into <paramref name="services"/> using
    /// <paramref name="configuration"/> and <paramref name="environment"/>.
    /// </summary>
    /// <param name="services">Host service collection.</param>
    /// <param name="configuration">Host configuration.</param>
    /// <param name="environment">Host environment.</param>
    void RegisterServices(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment);
}
