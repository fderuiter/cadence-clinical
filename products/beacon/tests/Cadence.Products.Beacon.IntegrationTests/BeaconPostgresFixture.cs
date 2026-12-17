using System;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Products.Beacon.Persistence;
using Cadence.TestSupport.Database;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// Isolated PostgreSQL fixture for Cadence Beacon integration tests.
/// Provisions a throwaway database, migrates only the <c>beacon</c> schema, creates a
/// <c>NOSUPERUSER NOBYPASSRLS</c> application role, and records <c>beacon.database.txt</c> GxP evidence.
/// </summary>
public sealed class BeaconPostgresFixture : IAsyncLifetime
{
    private readonly ThrowawayPostgresDatabaseCore _database = new();

    public string? ConnectionString => _database.ConnectionString;

    public string? AdminDatabaseConnectionString => _database.AdminDatabaseConnectionString;

    public string? RlsConnectionString { get; private set; }

    public string? RlsRoleName { get; private set; }

    public void SkipIfUnavailable() =>
        Assert.SkipWhen(!_database.IsAvailable, ThrowawayPostgresDatabaseCore.UnavailableSkipReason);

    public async ValueTask InitializeAsync()
    {
        await _database.InitializeAsync().ConfigureAwait(false);
        if (_database.AdminDatabaseConnectionString is null)
        {
            return;
        }

        string adminConn = _database.AdminDatabaseConnectionString;

        // Ensure kernel.current_tenant_id() exists for Beacon RLS policies.
        await using (var setupConn = new NpgsqlConnection(adminConn))
        {
            await setupConn.OpenAsync().ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand(
                """
                CREATE SCHEMA IF NOT EXISTS "kernel";
                CREATE OR REPLACE FUNCTION "kernel".current_tenant_id() RETURNS uuid
                    LANGUAGE sql STABLE
                    AS $$ SELECT NULLIF(current_setting('cadence.current_tenant_id', true), '')::uuid $$;
                """,
                setupConn);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        DbContextOptions<BeaconDbContext> migrateOptions = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseNpgsql(adminConn, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName))
            .Options;

        await using (var migrateCtx = new BeaconDbContext(migrateOptions))
        {
            await migrateCtx.Database.MigrateAsync().ConfigureAwait(false);
        }

        string roleName = $"beacon_epro_rls_{Guid.NewGuid():N}"[..30];
        string rolePassword = RandomNumberGenerator.GetHexString(32, lowercase: true);
        await using (var grantConn = new NpgsqlConnection(adminConn))
        {
            await grantConn.OpenAsync().ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand(
                $"""
                CREATE ROLE "{roleName}" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{rolePassword}';
                GRANT USAGE ON SCHEMA "kernel" TO "{roleName}";
                GRANT EXECUTE ON FUNCTION "kernel".current_tenant_id() TO "{roleName}";
                GRANT USAGE ON SCHEMA "beacon" TO "{roleName}";
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "beacon" TO "{roleName}";
                """,
                grantConn);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        RlsRoleName = roleName;
        RlsConnectionString = new NpgsqlConnectionStringBuilder(adminConn)
        {
            Username = roleName,
            Password = rolePassword,
        }.ConnectionString;

        await PostgresTestEvidence.VerifyAndRecordAsync(
            "beacon",
            _database.ServerKind,
            adminConn,
            $"\"{BeaconDbContext.BeaconSchemaName}\".\"__EFMigrationsHistory\"",
            roleName).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (!string.IsNullOrWhiteSpace(RlsConnectionString))
        {
            using var conn = new NpgsqlConnection(RlsConnectionString);
            NpgsqlConnection.ClearPool(conn);
        }

        await _database.DisposeAsync().ConfigureAwait(false);
    }
}
