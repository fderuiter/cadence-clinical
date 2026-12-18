using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Products.Folio.Persistence;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Cadence.Products.Folio.IntegrationTests;

/// <summary>
/// Isolated PostgreSQL fixture for Cadence Folio integration tests.
/// Provisions a throwaway database, migrates the <c>folio</c> and supporting <c>core</c> schemas,
/// creates a <c>NOSUPERUSER NOBYPASSRLS</c> application role, and records <c>folio.database.txt</c> GxP evidence.
/// </summary>
public sealed class FolioPostgresFixture : ProductSchemaPostgresFixture<FolioDbContext>
{
    /// <summary>Canonical snake_case JSON serializer options matching <c>Cadence.Platform.Host</c>.</summary>
    public static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <inheritdoc />
    protected override string ProductName => "folio";

    /// <inheritdoc />
    protected override string SchemaName => FolioDbContext.FolioSchemaName;

    /// <inheritdoc />
    protected override string TenantSettingName => StandaloneTenantIsolationSql.TenantSetting;

    /// <inheritdoc />
    protected override bool GrantKernelSchemaUsage => true;

    /// <inheritdoc />
    protected override FolioDbContext CreateMigrationDbContext(DbContextOptions<FolioDbContext> options) =>
        new(options);

    /// <inheritdoc />
    protected override void ConfigureMigrationOptions(
        DbContextOptionsBuilder<FolioDbContext> optionsBuilder,
        string adminConnectionString)
    {
        base.ConfigureMigrationOptions(optionsBuilder, adminConnectionString);
        optionsBuilder.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
    }

    /// <inheritdoc />
    protected override async Task OnAfterMigrateAsync(
        string adminConnectionString,
        string rlsRoleName,
        CancellationToken cancellationToken)
    {
        await MigrateCoreSchemasAsync(adminConnectionString, cancellationToken).ConfigureAwait(false);

        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            $"""
            GRANT USAGE ON SCHEMA "core" TO "{rlsRoleName}";
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "core" TO "{rlsRoleName}";
            """,
            conn);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Migrates the supporting Core GxP schemas required by Folio durable host endpoints.</summary>
    public static async Task MigrateCoreSchemasAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using (var postgres = new NpgsqlConnection(connectionString))
        {
            await postgres.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS core;", postgres);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        DbContextOptions<CoreSignatureTokenDbContext> sigOptions = new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CoreSignatureTokenDbContext.CoreSchemaName))
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using (var sigContext = new CoreSignatureTokenDbContext(sigOptions))
        {
            await sigContext.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }

        DbContextOptions<CoreAuditDbContext> auditOptions = new DbContextOptionsBuilder<CoreAuditDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName))
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using (var auditContext = new CoreAuditDbContext(auditOptions))
        {
            await auditContext.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }

        DbContextOptions<CoreAuthorityDbContext> authorityOptions = new DbContextOptionsBuilder<CoreAuthorityDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName))
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using var authorityContext = new CoreAuthorityDbContext(authorityOptions);
        await authorityContext.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts a lightweight <see cref="SingleProductTestHost"/> wired with <see cref="FolioModule"/> and PostgreSQL persistence.</summary>
    public static Task<SingleProductTestHost> StartLiveHostAsync(
        string connectionString,
        Action<SingleProductTestHostBuilder>? configure = null,
        CancellationToken cancellationToken = default) =>
        SingleProductTestHost.StartAsync<FolioModule>(
            builder =>
            {
                builder.Clock = SystemClock.Instance;
                builder.GxPClock = LiveGxPClock.Instance;
                builder.UseConnectionString(connectionString);
                builder.ConfigureServices((services, configuration) =>
                {
                    services.AddCoreGxPDurableSignatureTokens(configuration);
                    services.AddCoreGxPDurableAudit(configuration);
                    services.AddCoreGxPDurableAuthority(configuration);
                });
                configure?.Invoke(builder);
            },
            cancellationToken);

    /// <summary>Registers a canonical tenant row in <c>kernel.tenants</c> for standalone Folio persistence tests.</summary>
    public static async Task RegisterCanonicalTenantAsync(
        string connectionString,
        ClinicalTenantId tenant,
        CancellationToken cancellationToken)
    {
        await using var postgres = new NpgsqlConnection(connectionString);
        await postgres.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO kernel.tenants (id, code, name, is_active)
            VALUES (@id, @code, 'Folio Postgres test tenant', true)
            ON CONFLICT (id) DO NOTHING
            """,
            postgres);
        insert.Parameters.AddWithValue("id", tenant.Value);
        insert.Parameters.AddWithValue("code", tenant.ToString());
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed class LiveGxPClock : IGxPClock
    {
        public static readonly LiveGxPClock Instance = new();

        public DateTimeOffset UtcNow => SystemClock.Instance.UtcNow;
    }
}
