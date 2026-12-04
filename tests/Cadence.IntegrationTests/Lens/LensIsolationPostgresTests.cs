using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Database;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Lens.Persistence;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Lens;

[Trait("Category", "Integration")]
public sealed class LensIsolationPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-4")]
    public async Task LensRoleReadsOnlyItsTenantRowsAndCannotAccessAllocateTables()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string adminConnection = database.AdminDatabaseConnectionString!;
        Guid tenantOne = Guid.CreateVersion7();
        Guid tenantTwo = Guid.CreateVersion7();
        string role = $"cadence_it_lens_{Guid.NewGuid():N}";

        await MigrateAsync(adminConnection, ct);
        await using var conn = new NpgsqlConnection(adminConnection);
        await conn.OpenAsync(ct);

        string[] tables = ["reference_ranges", "lab_import_jobs", "lab_flags", "imaging_reviews", "telemetry_evidence", "audit_log_entries"];
        foreach (string table in tables)
        {
            await using var metadata = new NpgsqlCommand(
                """
                SELECT c.relrowsecurity AND c.relforcerowsecurity
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'lens' AND c.relname = @table
                """, conn);
            metadata.Parameters.AddWithValue("table", table);
            (await metadata.ExecuteScalarAsync(ct)).Should().Be(true, "lens.{0} must enforce tenant RLS", table);
        }

        await using (var seed = new NpgsqlCommand(
            """
            INSERT INTO lens.reference_ranges
                ("Id", tenant_id, study_key, "PayloadJson", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
            VALUES
                (gen_random_uuid(), @tenantOne, gen_random_uuid(), '{}', CURRENT_TIMESTAMP, 'fixture', 'RLS fixture', 1),
                (gen_random_uuid(), @tenantTwo, gen_random_uuid(), '{}', CURRENT_TIMESTAMP, 'fixture', 'RLS fixture', 1)
            """, conn))
        {
            seed.Parameters.AddWithValue("tenantOne", tenantOne);
            seed.Parameters.AddWithValue("tenantTwo", tenantTwo);
            await seed.ExecuteNonQueryAsync(ct);
        }

        await ExecuteAsync(conn, $"""
            CREATE ROLE "{role}" NOLOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
            GRANT USAGE ON SCHEMA lens, kernel TO "{role}";
            GRANT EXECUTE ON FUNCTION kernel.current_tenant_id() TO "{role}";
            GRANT SELECT ON ALL TABLES IN SCHEMA lens TO "{role}";
            """, ct);

        try
        {
            await ExecuteAsync(conn, $"SET ROLE \"{role}\"", ct);
            (await CountRangesAsync(conn, ct)).Should().Be(0L);
            await SetTenantAsync(conn, tenantOne, ct);
            (await CountRangesAsync(conn, ct)).Should().Be(1L);
            (await ScalarAsync(conn, "SELECT tenant_id FROM lens.reference_ranges", ct)).Should().Be(tenantOne);

            Func<Task> readAllocate = async () =>
                _ = await ScalarAsync(conn, "SELECT COUNT(*) FROM allocate.allocate_treatment_arms", ct);
            (await readAllocate.Should().ThrowAsync<PostgresException>()).Which.SqlState
                .Should().Be(PostgresErrorCodes.InsufficientPrivilege);
        }
        finally
        {
            await ExecuteAsync(conn, $"RESET ROLE; DROP OWNED BY \"{role}\"; DROP ROLE \"{role}\";", CancellationToken.None);
        }
    }

    private static async Task<long> CountRangesAsync(NpgsqlConnection conn, CancellationToken ct) =>
        (long)(await ScalarAsync(conn, "SELECT COUNT(*) FROM lens.reference_ranges", ct))!;

    private static async Task SetTenantAsync(NpgsqlConnection conn, Guid tenant, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("SELECT set_config('cadence.tenant_id', @tenant, false)", conn);
        command.Parameters.AddWithValue("tenant", tenant.ToString("D"));
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task MigrateAsync(string connection, CancellationToken ct)
    {
        DbContextOptions<LensDbContext> lensOptions = new DbContextOptionsBuilder<LensDbContext>()
            .UseNpgsql(connection, pg => pg.MigrationsHistoryTable("__EFMigrationsHistory", "lens"))
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using var lens = new LensDbContext(lensOptions);
        await lens.Database.MigrateAsync(ct);

        DbContextOptions<AllocateDbContext> allocateOptions = new DbContextOptionsBuilder<AllocateDbContext>()
            .UseNpgsql(connection, pg => pg.MigrationsHistoryTable("__EFMigrationsHistory", "allocate"))
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using var allocate = new AllocateDbContext(allocateOptions);
        await allocate.Database.MigrateAsync(ct);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(ct);
    }
}
