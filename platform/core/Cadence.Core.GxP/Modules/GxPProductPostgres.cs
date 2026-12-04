using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Persistence;
using Cadence.Database;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Modules;

/// <summary>Registers and writes product-owned PostgreSQL persistence through the shared tenant and audit controls.</summary>
public static class GxPProductPostgres
{
    /// <summary>Resolves the migration owner's configured connection and restricts its search path to the product schema.</summary>
    public static string ResolveDesignTimeConnectionString(string[] args, string schema) =>
        CadenceDatabaseExtensions.WithModuleSchema(
            CadenceDatabaseExtensions.ResolveDesignTimeConnectionString(args), schema);

    /// <summary>Registers the scoped product context with tenant binding, optimistic concurrency, and audit interception.</summary>
    public static IServiceCollection AddGxPProductPostgres<TContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        string schema,
        Action<DbContextOptionsBuilder>? configureOptions = null)
        where TContext : GxPModuleDbContext =>
        services.RegisterCadencePostgresDbContext<TContext>(
            configuration,
            environment: null,
            schema: schema,
            configureOptions: (_, options) => configureOptions?.Invoke(options));

    /// <summary>Runs the full staged write inside a retryable transaction with audited persistence.</summary>
    public static Task<TResult> ExecuteGxPProductWriteAsync<TResult>(
        this GxPModuleDbContext context,
        Func<CancellationToken, Task<TResult>> stageChanges,
        CancellationToken cancellationToken = default) =>
        GxPProductWriteTransaction.PersistAuditedChangesAsync(context, stageChanges, cancellationToken);
}
