using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Application.Commands;

/// <summary>
/// Self-registering kernel command slice discovered automatically by
/// <see cref="KernelApplicationServiceCollectionExtensions.AddKernelCommandPipeline"/>.
/// Each bounded domain slice implements this contract to register its command handlers, validators,
/// subscription scoping rules, legacy hash providers, and target resolvers without editing
/// <see cref="KernelCommandPipeline"/>.
/// </summary>
public interface IKernelCommandSlice
{
    /// <summary>Registers this slice's command pipeline services into <paramref name="services"/>.</summary>
    void Register(IServiceCollection services);
}
