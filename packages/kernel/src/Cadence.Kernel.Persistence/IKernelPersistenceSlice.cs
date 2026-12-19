using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Persistence;

/// <summary>
/// Self-registering persistence slice discovered by <see cref="KernelPersistenceServiceCollectionExtensions.AddKernelPersistence"/>.
/// Slices register bounded-context repositories, read models, transaction commit participants, K-TX-1 multi-aggregate
/// rules, and SQL error classifiers without adding central registration lists to
/// <see cref="KernelPersistenceServiceCollectionExtensions"/>.
/// </summary>
public interface IKernelPersistenceSlice
{
    /// <summary>Deterministic registration order (lower runs first).</summary>
    int Order => 0;

    /// <summary>Registers this slice's persistence services into <paramref name="services"/>.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">The <c>cadence</c> database connection string for the application role.</param>
    void Register(IServiceCollection services, string connectionString);
}
