using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Recovery;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Kernel.Recovery;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Core.GxP.Modules;

/// <summary>Registers and writes product-owned PostgreSQL persistence through the shared tenant and audit controls.</summary>
public static class GxPProductPostgres
{
    /// <summary>Resolves the migration owner's configured connection and restricts its search path to the product schema.</summary>
    public static string ResolveDesignTimeConnectionString(string[] args, string schema) =>
        CadenceDatabaseExtensions.WithModuleSchema(
            CadenceDatabaseExtensions.ResolveDesignTimeConnectionString(args), schema);

    /// <summary>
    /// Registers the scoped product context with tenant binding, optimistic concurrency, audit interception,
    /// schema-bound <see cref="IGxPMerkleAuditService{TContext}"/>, and optionally the default self-registering
    /// <see cref="IGxPProductAuditVerifier"/>.
    /// </summary>
    /// <typeparam name="TContext">Product module database context type.</typeparam>
    /// <param name="services">Host service collection.</param>
    /// <param name="configuration">Host configuration.</param>
    /// <param name="schema">Dedicated PostgreSQL schema owned by the product module.</param>
    /// <param name="configureOptions">Optional <see cref="DbContextOptionsBuilder"/> customization callback.</param>
    /// <param name="migrationsHistoryTable">Optional EF Core migrations history table name override.</param>
    /// <param name="registerDefaultAuditVerifier">
    /// When <c>true</c> (default), registers <see cref="PostgresGxPProductAuditVerifier{TContext}"/>;
    /// pass <c>false</c> when the product registers a custom <see cref="IGxPProductAuditVerifier"/>.
    /// </param>
    public static IServiceCollection AddGxPProductPostgres<TContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        string schema,
        Action<DbContextOptionsBuilder>? configureOptions = null,
        string? migrationsHistoryTable = null,
        bool registerDefaultAuditVerifier = true)
        where TContext : GxPModuleDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        string normalizedSchema = schema.Trim();
        services.RegisterCadencePostgresDbContext<TContext>(
            configuration,
            environment: null,
            schema: normalizedSchema,
            configureOptions: (_, options) => configureOptions?.Invoke(options),
            migrationsHistoryTable: migrationsHistoryTable);

        services.Replace(ServiceDescriptor.Singleton<IGxPMerkleAuditService<TContext>, PostgresGxPMerkleAuditService<TContext>>());
        services.TryAddSingleton(new GxPProductAuditSchema<TContext>(normalizedSchema));
        if (registerDefaultAuditVerifier)
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IGxPProductAuditVerifier, PostgresGxPProductAuditVerifier<TContext>>());
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRecoverySchemaParticipant, PostgresGxPRecoverySchemaParticipant<TContext>>());

        return services;
    }

    /// <summary>
    /// Registers Core's dedicated <see cref="CoreAuditDbContext"/> (<c>core.audit_log_entries</c>), binds the host-level
    /// <see cref="IGxPMerkleAuditService"/> (used by Core-only callers) and <see cref="IGxPMerkleAuditService{CoreAuditDbContext}"/>
    /// to it when PostgreSQL is configured, and self-registers Core's <see cref="IGxPProductAuditVerifier"/>.
    /// Falls back to <c>InMemoryGxPMerkleAuditService</c> when no PostgreSQL connection string is configured.
    /// </summary>
    public static IServiceCollection AddCoreGxPDurableAudit(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        string? configuredConnectionString = configuration.GetConnectionString("cadence")
            ?? configuration["POSTGRES_CONNECTION_STRING"];
        if (string.IsNullOrWhiteSpace(configuredConnectionString))
        {
            return services;
        }

        services.AddGxPProductPostgres<CoreAuditDbContext>(
            configuration,
            CoreAuditDbContext.CoreSchemaName,
            migrationsHistoryTable: CoreAuditDbContext.MigrationsHistoryTableName);

        services.Replace(ServiceDescriptor.Singleton<IGxPMerkleAuditService, CoreGxPMerkleAuditBridge>());
        return services;
    }

    /// <summary>
    /// Registers Core's dedicated <see cref="CoreAuthorityDbContext"/> (<c>core.authority_grants</c>,
    /// <c>core.enrollments</c>, <c>core.study_enrollment_sequences</c>) and binds <see cref="IGxPAuthorityStore"/>
    /// and <see cref="IGxPEnrollmentService"/> to PostgreSQL-backed implementations when PostgreSQL is configured.
    /// Falls back to process-local in-memory stores only for database-free unit tests (CORE-NFR-703).
    /// </summary>
    public static IServiceCollection AddCoreGxPDurableAuthority(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        string? configuredConnectionString = configuration.GetConnectionString("cadence")
            ?? configuration["POSTGRES_CONNECTION_STRING"];
        if (string.IsNullOrWhiteSpace(configuredConnectionString))
        {
            return services;
        }

        services.RegisterCadencePostgresDbContext<CoreAuthorityDbContext>(
            configuration,
            environment: null,
            schema: CoreAuthorityDbContext.CoreSchemaName,
            migrationsHistoryTable: CoreAuthorityDbContext.MigrationsHistoryTableName);

        services.Replace(ServiceDescriptor.Singleton<IGxPAuthorityStore, PostgresGxPAuthorityStore>());
        services.Replace(ServiceDescriptor.Singleton<IGxPEnrollmentService>(static sp => new PostgresGxPEnrollmentService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<IGxPClock>(),
            sp.GetRequiredService<IGxPMerkleAuditService>())));
        return services;
    }

    /// <summary>Runs the full staged write inside a retryable transaction with audited persistence.</summary>
    public static Task<TResult> ExecuteGxPProductWriteAsync<TResult>(
        this GxPModuleDbContext context,
        Func<CancellationToken, Task<TResult>> stageChanges,
        CancellationToken cancellationToken = default) =>
        GxPProductWriteTransaction.PersistAuditedChangesAsync(context, stageChanges, cancellationToken);
}
