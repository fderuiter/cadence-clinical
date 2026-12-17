using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Atlas;
using Cadence.Products.Atlas.Persistence;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.Products.Atlas.IntegrationTests;

/// <summary>
/// Isolated PostgreSQL fixture for Cadence Atlas integration tests.
/// Provisions a throwaway database, migrates only the <c>atlas</c> schema, creates a
/// <c>NOSUPERUSER NOBYPASSRLS</c> application role, and records <c>atlas.database.txt</c> GxP evidence.
/// </summary>
public sealed class AtlasPostgresFixture : IAsyncLifetime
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

        string adminConnectionString = _database.AdminDatabaseConnectionString;

        string atlasMigrationConn = CadenceDatabaseExtensions.WithModuleSchema(adminConnectionString, AtlasDbContext.AtlasSchemaName);
        DbContextOptions<AtlasDbContext> migrateOptions = new DbContextOptionsBuilder<AtlasDbContext>()
            .UseNpgsql(atlasMigrationConn, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", AtlasDbContext.AtlasSchemaName))
            .Options;

        await using (var migrationDb = new AtlasDbContext(migrateOptions))
        {
            await migrationDb.Database.MigrateAsync().ConfigureAwait(false);
        }

        string rlsRole = $"atlas_rls_{Guid.NewGuid():N}"[..24];
        string rlsPassword = RandomNumberGenerator.GetHexString(32, lowercase: true);
        await using (var adminConn = new NpgsqlConnection(adminConnectionString))
        {
            await adminConn.OpenAsync().ConfigureAwait(false);
            await using var cmd = adminConn.CreateCommand();
            cmd.CommandText = $"""
                CREATE ROLE "{rlsRole}" LOGIN PASSWORD '{rlsPassword}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
                GRANT USAGE ON SCHEMA atlas TO "{rlsRole}";
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA atlas TO "{rlsRole}";
                """;
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        RlsRoleName = rlsRole;
        RlsConnectionString = new NpgsqlConnectionStringBuilder(adminConnectionString)
        {
            Username = rlsRole,
            Password = rlsPassword,
        }.ConnectionString;

        await PostgresTestEvidence.VerifyAndRecordAsync(
            "atlas",
            _database.ServerKind,
            adminConnectionString,
            $"\"{AtlasDbContext.AtlasSchemaName}\".\"__EFMigrationsHistory\"",
            rlsRole).ConfigureAwait(false);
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

    public static ServiceProvider BuildServiceProvider(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)));
        services.AddCadenceCoreGxP();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = connectionString,
                ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            })
            .Build();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddCadenceProductModule<AtlasModule>(configuration);
        services.AddSingleton<IGxPClinicalWriteLock, AlwaysWritableClinicalLock>();
        return services.BuildServiceProvider();
    }

    private sealed class AlwaysWritableClinicalLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
