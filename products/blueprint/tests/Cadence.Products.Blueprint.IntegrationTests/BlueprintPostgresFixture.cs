using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Ddf;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;
using Cadence.Products.Blueprint.Persistence;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

namespace Cadence.Products.Blueprint.IntegrationTests;

/// <summary>
/// Isolated PostgreSQL fixture for Cadence Blueprint integration tests.
/// Provisions a throwaway database, migrates the <c>blueprint</c> and supporting <c>core</c> schemas,
/// creates a <c>NOSUPERUSER NOBYPASSRLS</c> application role, and records <c>blueprint.database.txt</c> GxP evidence.
/// </summary>
public sealed class BlueprintPostgresFixture : ProductSchemaPostgresFixture<BlueprintDbContext>
{
    /// <summary>Canonical snake_case JSON serializer options matching <c>Cadence.Platform.Host</c>.</summary>
    public static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <inheritdoc />
    protected override string ProductName => "blueprint";

    /// <inheritdoc />
    protected override string SchemaName => BlueprintDbContext.BlueprintSchemaName;

    /// <inheritdoc />
    protected override string TenantSettingName => StandaloneTenantIsolationSql.TenantSetting;

    /// <inheritdoc />
    protected override bool UseModuleSchemaOnMigrationConnection => true;

    /// <inheritdoc />
    protected override BlueprintDbContext CreateMigrationDbContext(DbContextOptions<BlueprintDbContext> options) =>
        new(options);

    /// <inheritdoc />
    protected override void ConfigureMigrationOptions(
        DbContextOptionsBuilder<BlueprintDbContext> optionsBuilder,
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

    /// <summary>Migrates the supporting Core GxP schemas required by Blueprint durable host endpoints.</summary>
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

    /// <summary>Starts a lightweight <see cref="SingleProductTestHost"/> wired with <see cref="BlueprintModule"/> and PostgreSQL persistence.</summary>
    public static Task<SingleProductTestHost> StartLiveHostAsync(
        string connectionString,
        Action<SingleProductTestHostBuilder>? configure = null,
        CancellationToken cancellationToken = default) =>
        SingleProductTestHost.StartAsync<BlueprintModule>(
            builder =>
            {
                builder.UseConnectionString(connectionString);
                builder.ConfigureServices((services, configuration) =>
                {
                    services.AddCoreGxPDurableSignatureTokens(configuration);
                    services.AddCoreGxPDurableAudit(configuration);
                    services.AddCoreGxPDurableAuthority(configuration);
                    services.TryAddSingleton<IProtocolDesignImporter, ProtocolDesignImporterService>();
                    services.TryAddSingleton<IProtocolFormCompiler, ProtocolFormCompiler>();
                    services.Configure<Microsoft.AspNetCore.Http.ProblemDetailsOptions>(o =>
                        o.CustomizeProblemDetails = ctx =>
                        {
                            if (ctx.Exception is not null)
                            {
                                ctx.ProblemDetails.Detail = ctx.Exception.ToString();
                            }
                        });
                });
                // This host has no Kernel lock ledger, and without one every study reads as locked. Tests of the lock
                // itself replace this again.
                builder.ConfigureServices(static services =>
                    services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, WritableStudies>()));
                configure?.Invoke(builder);
            },
            cancellationToken);

    /// <summary>Reports every study as open for clinical writes.</summary>
    internal sealed class WritableStudies : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    /// <summary>Grants all Blueprint read/write/amendment capabilities for <paramref name="studyKey"/>.</summary>
    public static void GrantBlueprintAuthorities(
        IServiceProvider services,
        ClinicalTenantId tenantKey,
        string userId,
        ClinicalStudyId studyKey)
    {
        IGxPAuthorityStore authorityStore = services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantKey, userId, "blueprint.compilations.write", studyKey.ToString());
        authorityStore.Grant(tenantKey, userId, "blueprint.compilations.read");
        authorityStore.Grant(tenantKey, userId, "blueprint.compilations.read", studyKey.ToString());
        authorityStore.Grant(tenantKey, userId, "blueprint.compilations.promote");
        authorityStore.Grant(tenantKey, userId, "blueprint.compilations.promote", studyKey.ToString());
        authorityStore.Grant(tenantKey, userId, "blueprint.amendments.analyze", studyKey.ToString());
        authorityStore.Grant(tenantKey, userId, "blueprint.amendments.read", studyKey.ToString());
    }

    /// <summary>Registers a canonical tenant row in <c>kernel.tenants</c> for standalone Blueprint persistence tests.</summary>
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
            VALUES (@id, @code, 'Blueprint Postgres test tenant', true)
            ON CONFLICT (id) DO NOTHING
            """,
            postgres);
        insert.Parameters.AddWithValue("id", tenant.Value);
        insert.Parameters.AddWithValue("code", tenant.ToString());
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
