using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

using Npgsql;

namespace Cadence.TestSupport.Database;

/// <summary>
/// The Core <c>core</c> schema that a product host needs for durable e-signatures, audit, authority and enrollments.
/// </summary>
public static class CoreGxPSchema
{
    /// <summary>Migrates the tables and lets <paramref name="runtimeRole"/> use them. Safe to call again.</summary>
    /// <param name="adminConnectionString">Superuser connection to the test database.</param>
    /// <param name="runtimeRole">Role the product under test connects as.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task MigrateAsync(string adminConnectionString, string runtimeRole, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adminConnectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeRole);

        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, "CREATE SCHEMA IF NOT EXISTS core;", cancellationToken).ConfigureAwait(false);

        await using (var signatures = new CoreSignatureTokenDbContext(
            CreateOptions<CoreSignatureTokenDbContext>(adminConnectionString, "__EFMigrationsHistory")))
        {
            await signatures.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var audit = new CoreAuditDbContext(
            CreateOptions<CoreAuditDbContext>(adminConnectionString, CoreAuditDbContext.MigrationsHistoryTableName)))
        {
            await audit.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var authority = new CoreAuthorityDbContext(
            CreateOptions<CoreAuthorityDbContext>(adminConnectionString, CoreAuthorityDbContext.MigrationsHistoryTableName)))
        {
            await authority.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }

        await ExecuteAsync(
            connection,
            $"""
            GRANT USAGE ON SCHEMA core TO "{runtimeRole}";
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA core TO "{runtimeRole}";
            """,
            cancellationToken).ConfigureAwait(false);
    }

    private static DbContextOptions<TContext> CreateOptions<TContext>(string connectionString, string historyTable)
        where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(historyTable, CoreAuditDbContext.CoreSchemaName))
            .ConfigureWarnings(static warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
