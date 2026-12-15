using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Database.Concurrency;
using Cadence.Database.Tenancy;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Beacon.Persistence;
using Cadence.Testing.Hosting;
using Cadence.Testing.Persistence;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Npgsql;

using Testcontainers.PostgreSql;

using Xunit;

namespace Cadence.E2ETests.E2E;

/// <summary>
/// WebApplicationFactory fixture for <see cref="Cadence.Platform.Host.Program"/>.
/// Uses <c>CADENCE_TEST_POSTGRES</c> or <c>CADENCE_TEST_DOCKER=1</c> when set; otherwise runs product DbContexts on EF Core InMemory.
/// </summary>
public class PlatformHostE2EFactory : WebApplicationFactory<Cadence.Platform.Host.Program>, IAsyncLifetime
{
    private const string SkipReason =
        "This E2E test writes through PostgreSQL; set CADENCE_TEST_POSTGRES=<connection string> or CADENCE_TEST_DOCKER=1.";

    private PostgreSqlContainer? _postgresContainer;
    private string? _adminConnectionString;
    private string? _databaseName;
    private string? _connectionString;
    private readonly string _inMemoryPrefix = $"e2e-platform-{Guid.NewGuid():N}";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <summary>True when the host runs against a real PostgreSQL database.</summary>
    public bool UsesPostgres => _connectionString is not null;

    /// <summary>Skips the calling test unless the host runs against PostgreSQL.</summary>
    public void SkipUnlessPostgres() => Assert.SkipWhen(!UsesPostgres, SkipReason);

    public async ValueTask InitializeAsync()
    {
        string? external = Environment.GetEnvironmentVariable("CADENCE_TEST_POSTGRES");
        if (!string.IsNullOrWhiteSpace(external))
        {
            _adminConnectionString = external;
            _databaseName = $"cadence_e2e_{Guid.NewGuid():N}";
            await PostgresTestServer.ExecuteAdminDdlAsync(
                external,
                $"CREATE DATABASE \"{_databaseName}\"").ConfigureAwait(false);
            _connectionString = new NpgsqlConnectionStringBuilder(external) { Database = _databaseName }.ConnectionString;
        }
        else if (Environment.GetEnvironmentVariable("CADENCE_TEST_DOCKER") == "1")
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

            _postgresContainer = new PostgreSqlBuilder(PostgresTestImage.Image).Build();
            await _postgresContainer.StartAsync().ConfigureAwait(false);
            _connectionString = _postgresContainer.GetConnectionString();
        }
    }

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync().ConfigureAwait(false);

        if (_databaseName is not null && _adminConnectionString is not null)
        {
            if (!string.IsNullOrWhiteSpace(_connectionString))
            {
                using var conn = new NpgsqlConnection(_connectionString);
                NpgsqlConnection.ClearPool(conn);
                foreach (string schema in new[] { AtlasDbContext.AtlasSchemaName, BeaconDbContext.BeaconSchemaName, CoreAuditDbContext.CoreSchemaName })
                {
                    using var scopedConn = new NpgsqlConnection(CadenceDatabaseExtensions.WithModuleSchema(_connectionString, schema));
                    NpgsqlConnection.ClearPool(scopedConn);
                }
            }

            await PostgresTestServer.ExecuteAdminDdlAsync(
                _adminConnectionString,
                $"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)").ConfigureAwait(false);
        }

        if (_postgresContainer is not null)
        {
            await _postgresContainer.DisposeAsync().ConfigureAwait(false);
            _postgresContainer = null;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseTestPlatformHostSettings(_connectionString ?? TestHostSettings.PostgresConnectionString);
        builder.UseTestGatewaySecret().UseTestDemographicsKey().UseTestRandomizationKey().UseTestCgtBarcodeKey().UseTestBiometricLivenessKey().UseTestBeaconComprehensionKey();
        if (_connectionString is null)
        {
            builder.UseTestPostgresConnectionString();
        }

        builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, WritableClinicalWriteLock>());
            services.Replace(ServiceDescriptor.Singleton<IGxPIdentityResidencyPort, AlwaysInRegionResidencyPort>());
            if (_connectionString is not null)
            {
                services.RemoveAll<ITenantCodeResolver>();
                services.AddCadencePostgresTenancy(_connectionString);
                ConfigurePostgresContext<AtlasDbContext>(services, AtlasDbContext.AtlasSchemaName);
                ConfigurePostgresContext<BeaconDbContext>(services, BeaconDbContext.BeaconSchemaName);
                ConfigurePostgresContext<CoreAuditDbContext>(services, CoreAuditDbContext.CoreSchemaName, CoreAuditDbContext.MigrationsHistoryTableName);
                ConfigurePostgresContext<CoreAuthorityDbContext>(services, CoreAuthorityDbContext.CoreSchemaName, CoreAuthorityDbContext.MigrationsHistoryTableName);
            }
            else
            {
                ServiceProvider inMemoryServices = new ServiceCollection()
                    .AddEntityFrameworkInMemoryDatabase()
                    .BuildServiceProvider();

                ConfigureInMemoryContext<AtlasDbContext>(services, inMemoryServices, $"{_inMemoryPrefix}-atlas");
                ConfigureInMemoryContext<BeaconDbContext>(services, inMemoryServices, $"{_inMemoryPrefix}-beacon");
                ConfigureInMemoryContext<CoreAuditDbContext>(services, inMemoryServices, $"{_inMemoryPrefix}-core-audit");
                ConfigureInMemoryContext<CoreAuthorityDbContext>(services, inMemoryServices, $"{_inMemoryPrefix}-core-authority");

                services.AddLogging(logging =>
                {
                    logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
                    logging.AddFilter("MassTransit", LogLevel.None);
                });
            }
        });

        base.ConfigureWebHost(builder);
    }

    protected override Microsoft.Extensions.Hosting.IHost CreateHost(Microsoft.Extensions.Hosting.IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using IServiceScope scope = host.Services.CreateScope();
        var atlasDb = scope.ServiceProvider.GetRequiredService<AtlasDbContext>();
        var beaconDb = scope.ServiceProvider.GetRequiredService<BeaconDbContext>();
        var coreAuditDb = scope.ServiceProvider.GetRequiredService<CoreAuditDbContext>();

        if (UsesPostgres)
        {
            BootstrapE2ETenantDirectory(_connectionString!);
            using var _ = scope.ServiceProvider.GetService<ITenantScope>()?.Suppress();
            atlasDb.Database.ExecuteSqlRaw($"CREATE SCHEMA IF NOT EXISTS \"{AtlasDbContext.AtlasSchemaName}\"");
            atlasDb.Database.Migrate();
            beaconDb.Database.ExecuteSqlRaw($"CREATE SCHEMA IF NOT EXISTS \"{BeaconDbContext.BeaconSchemaName}\"");
            beaconDb.Database.Migrate();
            coreAuditDb.Database.ExecuteSqlRaw($"CREATE SCHEMA IF NOT EXISTS \"{CoreAuditDbContext.CoreSchemaName}\"");
            coreAuditDb.Database.Migrate();
            var coreAuthorityDb = scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>();
            coreAuthorityDb.Database.Migrate();
        }
        else
        {
            atlasDb.Database.EnsureCreated();
            beaconDb.Database.EnsureCreated();
            coreAuditDb.Database.EnsureCreated();
            scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>().Database.EnsureCreated();
        }

        IGxPAuthorityStore? authorityStore = scope.ServiceProvider.GetService<IGxPAuthorityStore>();
        if (authorityStore is not null)
        {
            var tenantId = new ClinicalTenantId(
                DeterministicTenantCodeResolver.ComputeDeterministicGuid(TestSecurityContext.TenantCode));
            string defaultActor = TestSecurityContext.DefaultIdentity.UserId;
            foreach (string capability in new[]
                     {
                         "atlas.startup.read",
                         "atlas.startup.write",
                         "atlas.webhooks.etmf",
                         "beacon.subjects.read",
                         "beacon.subjects.write",
                         "beacon.subjects.pii.reveal",
                         "beacon.consent.write",
                     })
            {
                authorityStore.Grant(tenantId, defaultActor, capability);
            }
        }

        return host;
    }

    private void ConfigurePostgresContext<TContext>(IServiceCollection services, string schema, string? migrationsHistoryTable = null)
        where TContext : DbContext
    {
        string scopedConnection = CadenceDatabaseExtensions.WithModuleSchema(_connectionString!, schema);
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.AddDbContext<TContext>((sp, options) =>
        {
            options.UseNpgsql(scopedConnection, npgsql =>
            {
                if (!string.IsNullOrWhiteSpace(migrationsHistoryTable))
                {
                    npgsql.MigrationsHistoryTable(migrationsHistoryTable, schema);
                }
            });
            options.UseCadenceStandaloneTenancy(sp.GetService<ICurrentTenantAccessor>(), isRelational: true);
            options.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
            options.AddInterceptors(
                StandaloneTenantConnectionInterceptor.Instance,
                StandaloneTenantSaveChangesInterceptor.Instance,
                StandaloneConcurrencyTokenInterceptor.Instance);
            options.AddCadenceGxPAuditInterceptor(sp);
        });
    }

    private static void ConfigureInMemoryContext<TContext>(IServiceCollection services, IServiceProvider inMemoryServices, string dbName)
        where TContext : DbContext
    {
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.AddDbContext<TContext>((sp, options) =>
        {
            options.UseInMemoryDatabase(dbName);
            options.UseInternalServiceProvider(inMemoryServices);
            options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
            options.UseCadenceStandaloneTenancy(sp.GetService<ICurrentTenantAccessor>(), isRelational: false);
            options.AddInterceptors(
                StandaloneTenantSaveChangesInterceptor.Instance,
                StandaloneConcurrencyTokenInterceptor.Instance);
            options.AddCadenceGxPAuditInterceptor(sp);
        });
    }

    private static void BootstrapE2ETenantDirectory(string connectionString)
    {
        using var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        using (NpgsqlCommand cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE SCHEMA IF NOT EXISTS "kernel";
                CREATE TABLE IF NOT EXISTS "kernel"."tenants" (
                    id uuid PRIMARY KEY,
                    code text NOT NULL UNIQUE,
                    name text NOT NULL,
                    is_active boolean NOT NULL DEFAULT true
                );
                CREATE OR REPLACE FUNCTION "kernel".current_tenant_id() RETURNS uuid
                LANGUAGE sql STABLE PARALLEL SAFE AS $fn$
                    SELECT NULLIF(pg_catalog.current_setting('cadence.tenant_id', true), '')::uuid
                $fn$;
                CREATE OR REPLACE FUNCTION "kernel".tenant_id_by_code(tenant_code text) RETURNS uuid
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $fn$
                    SELECT t.id FROM "kernel"."tenants" t WHERE t.code = tenant_code AND t.is_active
                $fn$;
                CREATE OR REPLACE FUNCTION "kernel".tenant_ids() RETURNS SETOF uuid
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = pg_catalog, pg_temp
                AS $fn$
                    SELECT t.id FROM "kernel"."tenants" t WHERE t.is_active ORDER BY t.id
                $fn$;
                """;
            cmd.ExecuteNonQuery();
        }

        Guid testTenantId = DeterministicTenantCodeResolver.ComputeDeterministicGuid(TestSecurityContext.TenantCode);
        using NpgsqlCommand ins = conn.CreateCommand();
        ins.CommandText = """
            INSERT INTO "kernel"."tenants" (id, code, name, is_active)
            VALUES (@id, @code, @code, true)
            ON CONFLICT (code) DO NOTHING;
            """;
        ins.Parameters.AddWithValue("id", testTenantId);
        ins.Parameters.AddWithValue("code", TestSecurityContext.TenantCode);
        ins.ExecuteNonQuery();
    }

    private sealed class WritableClinicalWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            System.Threading.CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class AlwaysInRegionResidencyPort : IGxPIdentityResidencyPort
    {
        public Task<GxPResidencyCheckResult> EnsureResidencyAsync(
            Cadence.Core.GxP.Identity.ClinicalTenantId tenantId,
            System.Threading.CancellationToken cancellationToken) =>
            Task.FromResult(GxPResidencyCheckResult.Allowed("EU", "EU"));
    }
}
