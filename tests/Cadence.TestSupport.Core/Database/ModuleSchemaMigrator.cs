using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

namespace Cadence.TestSupport.Database;

/// <summary>
/// Composable descriptor for migrating a single product or platform PostgreSQL schema inside a multi-module
/// integration fixture without hard-coding sibling product DbContexts.
/// </summary>
public sealed partial class ModuleSchemaMigrator
{
    private readonly Func<string, CancellationToken, Task> _migrateAsync;

    /// <summary>Initializes a new migrator for <paramref name="schemaName"/>.</summary>
    /// <param name="schemaName">PostgreSQL schema identifier (lowercase letters, digits, underscores).</param>
    /// <param name="migrateAsync">Async callback that migrates the schema given an admin connection string.</param>
    public ModuleSchemaMigrator(string schemaName, Func<string, CancellationToken, Task> migrateAsync)
    {
        ValidateSchemaName(schemaName);
        ArgumentNullException.ThrowIfNull(migrateAsync);

        SchemaName = schemaName;
        _migrateAsync = migrateAsync;
    }

    /// <summary>Dedicated PostgreSQL schema migrated by this descriptor.</summary>
    public string SchemaName { get; }

    /// <summary>Creates the schema if missing and executes the configured migration callback.</summary>
    public async Task MigrateAsync(string adminConnectionString, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adminConnectionString);

        await PostgresTestServer.ExecuteAdminDdlAsync(
            adminConnectionString,
            $"CREATE SCHEMA IF NOT EXISTS \"{SchemaName}\"",
            cancellationToken).ConfigureAwait(false);

        await _migrateAsync(adminConnectionString, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates a <see cref="ModuleSchemaMigrator"/> that instantiates <typeparamref name="TDbContext"/> via
    /// <paramref name="createDbContext"/> and runs EF Core <c>Database.MigrateAsync</c>.
    /// </summary>
    public static ModuleSchemaMigrator ForDbContext<TDbContext>(
        string schemaName,
        Func<string, TDbContext> createDbContext)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(createDbContext);

        return new ModuleSchemaMigrator(
            schemaName,
            async (connectionString, ct) =>
            {
                await using TDbContext dbContext = createDbContext(connectionString);
                await dbContext.Database.MigrateAsync(ct).ConfigureAwait(false);
            });
    }

    /// <summary>Validates that <paramref name="schemaName"/> is a safe PostgreSQL schema identifier.</summary>
    public static void ValidateSchemaName(string schemaName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaName);
        if (!SafePostgresIdentifier().IsMatch(schemaName))
        {
            throw new ArgumentException(
                $"PostgreSQL schema name '{schemaName}' must match ^[a-z][a-z0-9_]*$.",
                nameof(schemaName));
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SafePostgresIdentifier();
}
