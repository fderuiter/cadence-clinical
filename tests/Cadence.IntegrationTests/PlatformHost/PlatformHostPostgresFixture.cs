using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Database;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Beacon.Persistence;
using Cadence.Testing.Persistence;
using Cadence.TestSupport.Database;

using Npgsql;

using Testcontainers.PostgreSql;

using Xunit;

namespace Cadence.IntegrationTests.PlatformHost;

/// <summary>
/// Composable PostgreSQL integration fixture that provisions a throwaway database, creates the <c>kernel.current_tenant_id()</c>
/// helper, and migrates an explicit collection of <see cref="ModuleSchemaMigrator"/> descriptors.
/// The parameterless constructor preserves the default <c>beacon</c>, <c>atlas</c>, and <c>allocate</c> schema set for
/// existing multi-product <c>PlatformHost</c> suites.
/// </summary>
public class PlatformHostPostgresFixture : IAsyncLifetime
{
    private const string SkipReason =
        "PostgreSQL integration tests need CADENCE_TEST_POSTGRES=<connection string> or CADENCE_TEST_DOCKER=1.";

    private PostgreSqlContainer? _container;
    private string? _adminConnectionString;
    private string? _databaseName;

    /// <summary>Initializes the fixture with the default <c>beacon</c>, <c>atlas</c>, and <c>allocate</c> module schema migrators.</summary>
    public PlatformHostPostgresFixture()
        : this(CreateDefaultMigrators())
    {
    }

    /// <summary>Initializes the fixture with an explicit collection of module schema migrators.</summary>
    protected PlatformHostPostgresFixture(IEnumerable<ModuleSchemaMigrator> migrators)
    {
        ArgumentNullException.ThrowIfNull(migrators);

        List<ModuleSchemaMigrator> resolved = [.. migrators];
        if (resolved.Count == 0)
        {
            throw new ArgumentException("At least one module schema migrator must be provided.", nameof(migrators));
        }

        var seenSchemas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ModuleSchemaMigrator migrator in resolved)
        {
            ArgumentNullException.ThrowIfNull(migrator);
            if (!seenSchemas.Add(migrator.SchemaName))
            {
                throw new ArgumentException($"Duplicate module schema migrator '{migrator.SchemaName}'.", nameof(migrators));
            }
        }

        Migrators = resolved;
    }

    /// <summary>Creates a fixture instance configured with an explicit collection of module schema migrators.</summary>
    public static PlatformHostPostgresFixture Create(IEnumerable<ModuleSchemaMigrator> migrators) =>
        new(migrators);

    /// <summary>Ordered module schema migrators applied by this fixture.</summary>
    public IReadOnlyList<ModuleSchemaMigrator> Migrators { get; }

    public string? ConnectionString { get; private set; }

    public void SkipIfUnavailable() => Assert.SkipWhen(ConnectionString is null, SkipReason);

    /// <summary>Creates the default <c>beacon</c>, <c>atlas</c>, and <c>allocate</c> module schema migrators.</summary>
    public static IReadOnlyList<ModuleSchemaMigrator> CreateDefaultMigrators() =>
    [
        ModuleSchemaMigrator.ForDbContext(
            BeaconDbContext.BeaconSchemaName,
            static conn => new BeaconDbContextDesignTimeFactory().CreateDbContext(["--connection", conn])),
        ModuleSchemaMigrator.ForDbContext(
            AtlasDbContext.AtlasSchemaName,
            static conn => new AtlasDbContextDesignTimeFactory().CreateDbContext(["--connection", conn])),
        ModuleSchemaMigrator.ForDbContext(
            AllocateDbContext.AllocateSchemaName,
            static conn => new AllocateDbContextDesignTimeFactory().CreateDbContext(["--connection", conn])),
    ];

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
                foreach (string schema in Migrators.Select(static m => m.SchemaName))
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

    private async Task ApplyMigrationsAsync(string connectionString, CancellationToken ct = default)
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

        foreach (ModuleSchemaMigrator migrator in Migrators)
        {
            await migrator.MigrateAsync(connectionString, ct).ConfigureAwait(false);
        }
    }
}
