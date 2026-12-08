using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Beacon.Persistence;
using Cadence.Testing.Persistence;
using Cadence.TestSupport.Database;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Testcontainers.PostgreSql;

using Xunit;

namespace Cadence.IntegrationTests.PlatformHost;

/// <summary>
/// PostgreSQL integration fixture migrating <c>beacon</c>, <c>atlas</c>, and <c>allocate</c> schemas alongside kernel tenant helpers.
/// </summary>
public sealed class PlatformHostPostgresFixture : IAsyncLifetime
{
    private const string SkipReason =
        "PostgreSQL integration tests need CADENCE_TEST_POSTGRES=<connection string> or CADENCE_TEST_DOCKER=1.";

    private PostgreSqlContainer? _container;
    private string? _adminConnectionString;
    private string? _databaseName;

    public string? ConnectionString { get; private set; }

    public void SkipIfUnavailable() => Assert.SkipWhen(ConnectionString is null, SkipReason);

    public async ValueTask InitializeAsync()
    {
        string? external = Environment.GetEnvironmentVariable("CADENCE_TEST_POSTGRES");
        if (!string.IsNullOrWhiteSpace(external))
        {
            await CreateThrowawayDatabaseAsync(external).ConfigureAwait(false);
        }
        else if (Environment.GetEnvironmentVariable("CADENCE_TEST_DOCKER") == "1")
        {
            await StartContainerAsync().ConfigureAwait(false);
        }
        else
        {
            return;
        }

        await ApplyMigrationsAsync(ConnectionString!).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_databaseName is not null && _adminConnectionString is not null)
        {
            if (!string.IsNullOrWhiteSpace(ConnectionString))
            {
                using var conn = new NpgsqlConnection(ConnectionString);
                NpgsqlConnection.ClearPool(conn);
                foreach (string schema in new[] { BeaconDbContext.BeaconSchemaName, AtlasDbContext.AtlasSchemaName, AllocateDbContext.AllocateSchemaName })
                {
                    using var scopedConn = new NpgsqlConnection(CadenceDatabaseExtensions.WithModuleSchema(ConnectionString, schema));
                    NpgsqlConnection.ClearPool(scopedConn);
                }
            }

            await PostgresTestServer.ExecuteAdminDdlAsync(
                _adminConnectionString,
                $"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)").ConfigureAwait(false);
        }

        if (_container is not null)
        {
            await _container.DisposeAsync().ConfigureAwait(false);
            _container = null;
        }
    }

    private async Task CreateThrowawayDatabaseAsync(string externalConnectionString)
    {
        _adminConnectionString = externalConnectionString;
        _databaseName = $"cadence_platform_it_{Guid.NewGuid():N}";
        await PostgresTestServer.ExecuteAdminDdlAsync(
            externalConnectionString,
            $"CREATE DATABASE \"{_databaseName}\"").ConfigureAwait(false);
        ConnectionString = new NpgsqlConnectionStringBuilder(externalConnectionString)
        {
            Database = _databaseName,
        }.ConnectionString;
    }

    private async Task StartContainerAsync()
    {
        string userSocket = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".docker/run/docker.sock");
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOCKER_HOST")) && File.Exists(userSocket))
        {
            Environment.SetEnvironmentVariable("DOCKER_HOST", $"unix://{userSocket}");
        }

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TESTCONTAINERS_RYUK_DISABLED")))
        {
            Environment.SetEnvironmentVariable("TESTCONTAINERS_RYUK_DISABLED", "true");
        }

        _container = new PostgreSqlBuilder(PostgresTestImage.Image).Build();
        await _container.StartAsync().ConfigureAwait(false);
        ConnectionString = _container.GetConnectionString();
    }

    private static async Task ApplyMigrationsAsync(string connectionString, CancellationToken ct = default)
    {
        await using (var conn = new NpgsqlConnection(connectionString))
        {
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using NpgsqlCommand cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE SCHEMA IF NOT EXISTS "kernel";
                CREATE OR REPLACE FUNCTION "kernel".current_tenant_id() RETURNS uuid
                LANGUAGE sql STABLE PARALLEL SAFE AS $fn$
                    SELECT NULLIF(pg_catalog.current_setting('cadence.tenant_id', true), '')::uuid
                $fn$;
                """;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        string[] designTimeArgs = ["--connection", connectionString];
        await using (BeaconDbContext beacon = new BeaconDbContextDesignTimeFactory().CreateDbContext(designTimeArgs))
        {
            await beacon.Database.ExecuteSqlRawAsync($"CREATE SCHEMA IF NOT EXISTS \"{BeaconDbContext.BeaconSchemaName}\"", ct).ConfigureAwait(false);
            await beacon.Database.MigrateAsync(ct).ConfigureAwait(false);
        }

        await using (AtlasDbContext atlas = new AtlasDbContextDesignTimeFactory().CreateDbContext(designTimeArgs))
        {
            await atlas.Database.ExecuteSqlRawAsync($"CREATE SCHEMA IF NOT EXISTS \"{AtlasDbContext.AtlasSchemaName}\"", ct).ConfigureAwait(false);
            await atlas.Database.MigrateAsync(ct).ConfigureAwait(false);
        }

        await using AllocateDbContext allocate = new AllocateDbContextDesignTimeFactory().CreateDbContext(designTimeArgs);
        await allocate.Database.ExecuteSqlRawAsync($"CREATE SCHEMA IF NOT EXISTS \"{AllocateDbContext.AllocateSchemaName}\"", ct).ConfigureAwait(false);
        await allocate.Database.MigrateAsync(ct).ConfigureAwait(false);
    }
}
