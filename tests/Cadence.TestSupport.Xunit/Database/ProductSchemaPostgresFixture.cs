using System;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Database;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

namespace Cadence.TestSupport.Database;

/// <summary>
/// Reusable isolated single-schema PostgreSQL fixture base for co-located product integration test suites.
/// Provisions a throwaway database, ensures <c>kernel.current_tenant_id()</c> exists, migrates only the product's
/// schema via <typeparamref name="TDbContext"/>, creates a <c>NOSUPERUSER NOBYPASSRLS</c> application role, and
/// records <c>&lt;product&gt;.database.txt</c> GxP evidence via <see cref="PostgresTestEvidence.VerifyAndRecordAsync"/>.
/// </summary>
/// <typeparam name="TDbContext">The product's EF Core <see cref="DbContext"/> type.</typeparam>
public abstract partial class ProductSchemaPostgresFixture<TDbContext> : IAsyncLifetime
    where TDbContext : DbContext
{
    private readonly ThrowawayPostgresDatabaseCore _database = new();

    /// <summary>Canonical lowercase product name used for <c>&lt;product&gt;.database.txt</c> evidence.</summary>
    protected abstract string ProductName { get; }

    /// <summary>Dedicated PostgreSQL schema owned by the product.</summary>
    protected abstract string SchemaName { get; }

    /// <summary>Prefix for the generated <c>NOSUPERUSER NOBYPASSRLS</c> role name.</summary>
    protected virtual string RolePrefix => $"{ProductName}_rls_";

    /// <summary>PostgreSQL session setting read by <c>kernel.current_tenant_id()</c>.</summary>
    protected virtual string TenantSettingName => "cadence.current_tenant_id";

    /// <summary>
    /// When <see langword="true"/>, applies <see cref="CadenceDatabaseExtensions.WithModuleSchema"/> to the migration
    /// connection string before running <c>Database.MigrateAsync</c>.
    /// </summary>
    protected virtual bool UseModuleSchemaOnMigrationConnection => false;

    /// <summary>When <see langword="true"/> (default), grants <c>USAGE</c> on <c>kernel</c> and <c>EXECUTE</c> on <c>kernel.current_tenant_id()</c>.</summary>
    protected virtual bool GrantKernelSchemaUsage => true;

    /// <summary>EF Core migrations history table name inside <see cref="SchemaName"/>.</summary>
    protected virtual string MigrationsHistoryTableName => "__EFMigrationsHistory";

    /// <summary>Application-role connection string created by <see cref="ThrowawayPostgresDatabaseCore"/>.</summary>
    public string? ConnectionString => _database.ConnectionString;

    /// <summary>Superuser connection string to the throwaway database.</summary>
    public string? AdminDatabaseConnectionString => _database.AdminDatabaseConnectionString;

    /// <summary>Connection string authenticated as the <c>NOSUPERUSER NOBYPASSRLS</c> product role.</summary>
    public string? RlsConnectionString { get; private set; }

    /// <summary>Name of the <c>NOSUPERUSER NOBYPASSRLS</c> product role created for RLS enforcement.</summary>
    public string? RlsRoleName { get; private set; }

    /// <summary>Kind of PostgreSQL server backing this fixture.</summary>
    public PostgresTestServerKind ServerKind => _database.ServerKind;

    /// <summary>Skips the current xUnit test when neither <c>CADENCE_TEST_POSTGRES</c> nor <c>CADENCE_TEST_DOCKER=1</c> is configured.</summary>
    public void SkipIfUnavailable() =>
        Assert.SkipWhen(!_database.IsAvailable, ThrowawayPostgresDatabaseCore.UnavailableSkipReason);

    /// <summary>Instantiates <typeparamref name="TDbContext"/> with the configured migration options.</summary>
    protected abstract TDbContext CreateMigrationDbContext(DbContextOptions<TDbContext> options);

    /// <summary>Configures EF Core options used to migrate <see cref="SchemaName"/>.</summary>
    protected virtual void ConfigureMigrationOptions(
        DbContextOptionsBuilder<TDbContext> optionsBuilder,
        string adminConnectionString)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(adminConnectionString);

        string migrationConnection = UseModuleSchemaOnMigrationConnection
            ? CadenceDatabaseExtensions.WithModuleSchema(adminConnectionString, SchemaName)
            : adminConnectionString;

        optionsBuilder.UseNpgsql(
            migrationConnection,
            npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTableName, SchemaName));
    }

    /// <summary>Optional hook invoked after schema migration and RLS role grants, prior to recording GxP evidence.</summary>
    protected virtual Task OnAfterMigrateAsync(
        string adminConnectionString,
        string rlsRoleName,
        CancellationToken cancellationToken) =>
        Task.CompletedTask;

    /// <summary>Builds a bounded, valid PostgreSQL role identifier from <paramref name="prefix"/> and <paramref name="id"/>.</summary>
    public static string BuildRoleName(string prefix, Guid id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        if (!SafeRolePrefix().IsMatch(prefix))
        {
            throw new ArgumentException(
                $"Role prefix '{prefix}' must match ^[a-z][a-z0-9_]*$.",
                nameof(prefix));
        }

        string candidate = $"{prefix}{id:N}";
        return candidate.Length <= 30 ? candidate : candidate[..30];
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        ModuleSchemaMigrator.ValidateSchemaName(ProductName);
        ModuleSchemaMigrator.ValidateSchemaName(SchemaName);
        ValidateSettingName(TenantSettingName);

        await _database.InitializeAsync().ConfigureAwait(false);
        if (_database.AdminDatabaseConnectionString is null)
        {
            return;
        }

        string adminConn = _database.AdminDatabaseConnectionString;

        await using (var setupConn = new NpgsqlConnection(adminConn))
        {
            await setupConn.OpenAsync().ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand(
                $"""
                CREATE SCHEMA IF NOT EXISTS "kernel";
                CREATE OR REPLACE FUNCTION "kernel".current_tenant_id() RETURNS uuid
                    LANGUAGE sql STABLE
                    AS $$ SELECT NULLIF(current_setting('{TenantSettingName}', true), '')::uuid $$;
                """,
                setupConn);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var optionsBuilder = new DbContextOptionsBuilder<TDbContext>();
        ConfigureMigrationOptions(optionsBuilder, adminConn);

        await using (TDbContext migrateCtx = CreateMigrationDbContext(optionsBuilder.Options))
        {
            await migrateCtx.Database.MigrateAsync().ConfigureAwait(false);
        }

        string roleName = BuildRoleName(RolePrefix, Guid.NewGuid());
        string rolePassword = RandomNumberGenerator.GetHexString(32, lowercase: true);

        string kernelGrantSql = GrantKernelSchemaUsage
            ? $"""
               GRANT USAGE ON SCHEMA "kernel" TO "{roleName}";
               GRANT EXECUTE ON FUNCTION "kernel".current_tenant_id() TO "{roleName}";
               """
            : string.Empty;

        await using (var grantConn = new NpgsqlConnection(adminConn))
        {
            await grantConn.OpenAsync().ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand(
                $"""
                CREATE ROLE "{roleName}" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{rolePassword}';
                {kernelGrantSql}
                GRANT USAGE ON SCHEMA "{SchemaName}" TO "{roleName}";
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "{SchemaName}" TO "{roleName}";
                """,
                grantConn);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        await OnAfterMigrateAsync(adminConn, roleName, CancellationToken.None).ConfigureAwait(false);

        RlsRoleName = roleName;
        RlsConnectionString = new NpgsqlConnectionStringBuilder(adminConn)
        {
            Username = roleName,
            Password = rolePassword,
        }.ConnectionString;

        await PostgresTestEvidence.VerifyAndRecordAsync(
            ProductName,
            _database.ServerKind,
            adminConn,
            $"\"{SchemaName}\".\"{MigrationsHistoryTableName}\"",
            roleName).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (!string.IsNullOrWhiteSpace(RlsConnectionString))
        {
            using var conn = new NpgsqlConnection(RlsConnectionString);
            NpgsqlConnection.ClearPool(conn);
        }

        await _database.DisposeAsync().ConfigureAwait(false);
    }

    private static void ValidateSettingName(string settingName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingName);
        if (!SafeSettingName().IsMatch(settingName))
        {
            throw new ArgumentException(
                $"PostgreSQL setting name '{settingName}' must match ^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*$.",
                nameof(settingName));
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeRolePrefix();

    [GeneratedRegex("^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeSettingName();
}
