using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Background;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Outbox;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Persistence;

/// <summary>
/// Registers kernel persistence. Called by the kernel API host only; application modules must not call it (K-XS-2).
/// </summary>
public static class KernelPersistenceServiceCollectionExtensions
{
    private static readonly KernelTenantConnectionInterceptor TenantInterceptor = new();

    private static readonly IReadOnlyList<IKernelPersistenceSlice> BuiltInSlices = DiscoverBuiltInSlices();

    /// <summary>
    /// Registers the kernel <see cref="DbContext"/> against PostgreSQL, the unit of work the command pipeline commits
    /// through (<see cref="IKernelUnitOfWorkFactory"/>), and every self-registering <see cref="IKernelPersistenceSlice"/>
    /// in this assembly. Each command gets its own context and transaction; audit fields, provenance, events and the
    /// audit chain are written by that transaction, not by an interceptor.
    /// </summary>
    /// <remarks>
    /// No automatic retry strategy is configured: a command's transaction is not safely re-runnable by EF Core. Callers
    /// retry the whole command with the same idempotency key instead (K-TX-3).
    /// <para>
    /// Every connection is scoped to one tenant by PostgreSQL Row-Level Security (K-ID-2, ADR-2250): the pipeline
    /// binds each command's context to the command's tenant, and a context without a tenant cannot connect. Connect
    /// as the application role (<see cref="KernelDatabase.GrantAppRoleSql"/>), not as the schema owner, and apply
    /// migrations separately with <see cref="KernelDatabase.MigrateAsync"/>.
    /// </para>
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">The <c>cadence</c> database connection string for the application role.</param>
    public static IServiceCollection AddKernelPersistence(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContextFactory<KernelDbContext>(options =>
        {
            KernelDatabase.UseKernelNpgsql(options, connectionString);
            options.AddInterceptors(TenantInterceptor);
        });
        services.TryAddSingleton(new KernelConnectionString(connectionString));
        services.TryAddSingleton<KernelTenantDbContextFactory>();
        services.TryAddSingleton<KernelUnitOfWorkFactory>();
        services.TryAddSingleton<IKernelUnitOfWorkFactory>(sp => sp.GetRequiredService<KernelUnitOfWorkFactory>());

        foreach (var slice in BuiltInSlices)
        {
            slice.Register(services, connectionString);
        }

        return services;
    }

    /// <summary>
    /// Runs the kernel's background jobs in the host: the outbox relay (delivers events to the host's
    /// <see cref="Application.Events.IKernelEventPublisher"/>), the hourly verify-and-seal pass over every tenant's
    /// audit chain and the hourly K-LIN-1 lineage check (reported to <see cref="Cadence.Kernel.Lineage.ILineageOrphanSink"/>). Call
    /// after <see cref="AddKernelPersistence"/>. Each pass takes a PostgreSQL leader lock, so with several replicas
    /// exactly one runs each job at a time (ADR-2601).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional configuration callback for <see cref="KernelBackgroundOptions"/>.</param>
    public static IServiceCollection AddKernelBackgroundJobs(
        this IServiceCollection services, Action<KernelBackgroundOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new KernelBackgroundOptions();
        configure?.Invoke(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.RelayBatchSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.ActivityBatchSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.NotificationDispatchBatchSize);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.ActivityLookBack, TimeSpan.Zero);

        services.RemoveAll<KernelBackgroundOptions>();
        services.AddSingleton(options);
        services.TryAddSingleton<KernelLeaderLock>();
        services.TryAddSingleton<IKernelLeaderLock>(sp => sp.GetRequiredService<KernelLeaderLock>());
        services.TryAddSingleton<KernelOutboxRelay>();
        services.AddHostedService<KernelOutboxRelayService>();
        services.AddHostedService<KernelNotificationDispatchService>();
        services.AddHostedService<KernelAuditSealingService>();
        services.AddHostedService<KernelLineageCheckService>();
        return services;
    }

    /// <summary>
    /// Registers only the periodic leader-elected <see cref="KernelAuditSealingService"/> (<c>"audit-sealing"</c>)
    /// for hosts such as <c>Cadence.Platform.Host</c> that manage outbox/lineage separately (<c>PLAT-FEAT-703</c> Req 5).
    /// </summary>
    public static IServiceCollection AddKernelAuditSealingBackgroundJob(
        this IServiceCollection services, Action<KernelBackgroundOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new KernelBackgroundOptions();
        configure?.Invoke(options);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.SealInterval, TimeSpan.Zero);

        services.TryAddSingleton(options);
        services.TryAddSingleton<KernelLeaderLock>();
        services.TryAddSingleton<IKernelLeaderLock>(sp => sp.GetRequiredService<KernelLeaderLock>());
        services.AddHostedService<KernelAuditSealingService>();
        return services;
    }

    private static IReadOnlyList<IKernelPersistenceSlice> DiscoverBuiltInSlices() =>
        typeof(KernelPersistenceServiceCollectionExtensions).Assembly
            .GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface && typeof(IKernelPersistenceSlice).IsAssignableFrom(t))
            .Select(t => (IKernelPersistenceSlice)Activator.CreateInstance(t)!)
            .OrderBy(s => s.Order)
            .ThenBy(s => s.GetType().FullName, StringComparer.Ordinal)
            .ToArray();
}
