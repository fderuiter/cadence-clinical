using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Database;
using Cadence.Testing;

using FluentAssertions;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Vigil;

[Trait("Category", "Integration")]
public sealed class VigilRowSecurityPostgresTests(ThrowawayPostgresDatabase database) : IClassFixture<ThrowawayPostgresDatabase>
{
    private static readonly string[] TenantTables = ["audit_log_entries", "safety_cases", "sae_reconciliations", "cec_dossiers"];

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task VigilSchema_ForcesTenantIsolationWithNonBypassRole()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string admin = database.AdminDatabaseConnectionString!;
        await VigilHostTests.MigrateAsync(admin, ct);
        await using var conn = new NpgsqlConnection(admin);
        await conn.OpenAsync(ct);

        foreach (string table in TenantTables)
        {
            await using var metadata = new NpgsqlCommand(
                """
                SELECT c.relrowsecurity AND c.relforcerowsecurity
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'vigil' AND c.relname = @table
                """, conn);
            metadata.Parameters.AddWithValue("table", table);
            (await metadata.ExecuteScalarAsync(ct)).Should().Be(true, "tenant RLS is mandatory for vigil.{0}", table);
        }

        string role = $"cadence_it_vigil_{Guid.NewGuid():N}";
        Guid tenant = Guid.CreateVersion7();
        string insert = """
            INSERT INTO vigil.safety_cases
                ("Id", tenant_id, "StudyKey", "SiteKey", "ParticipantKey", "EventCode", "ReportedTerm", "OnsetDate", "IsSerious", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
            VALUES (gen_random_uuid(), @tenant, gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), 'EVT-1',
                'Synthetic event', DATE '2026-11-30', true, CURRENT_TIMESTAMP, 'vigil-proof', 'Seed isolated test case', 1)
            """;
        await ExecuteAsync(conn, $"""
            CREATE ROLE "{role}" NOLOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
            GRANT USAGE ON SCHEMA vigil, kernel TO "{role}";
            GRANT EXECUTE ON FUNCTION kernel.current_tenant_id() TO "{role}";
            GRANT SELECT ON ALL TABLES IN SCHEMA vigil TO "{role}";
            GRANT INSERT ON vigil.safety_cases TO "{role}";
            """, ct);

        try
        {
            await using (var seed = new NpgsqlCommand(insert, conn))
            {
                seed.Parameters.AddWithValue("tenant", tenant);
                await seed.ExecuteNonQueryAsync(ct);
            }

            await ExecuteAsync(conn, $"SET ROLE \"{role}\"", ct);
            (await CountCasesAsync(conn, ct)).Should().Be(0L);
            await SetTenantAsync(conn, Guid.CreateVersion7(), ct);
            (await CountCasesAsync(conn, ct)).Should().Be(0L);

            await using (var rejected = new NpgsqlCommand(insert, conn))
            {
                rejected.Parameters.AddWithValue("tenant", tenant);
                Func<Task> attempt = async () => { await rejected.ExecuteNonQueryAsync(ct); };
                (await attempt.Should().ThrowAsync<PostgresException>()).Which.SqlState
                    .Should().Be(PostgresErrorCodes.InsufficientPrivilege);
            }

            await SetTenantAsync(conn, tenant, ct);
            (await CountCasesAsync(conn, ct)).Should().Be(1L);
        }
        finally
        {
            await ExecuteAsync(conn, $"RESET ROLE; DROP OWNED BY \"{role}\"; DROP ROLE \"{role}\";", CancellationToken.None);
        }
    }

    private static async Task<long> CountCasesAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("SELECT COUNT(*) FROM vigil.safety_cases", conn);
        return (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    private static async Task SetTenantAsync(NpgsqlConnection conn, Guid tenant, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("SELECT set_config('cadence.tenant_id', @tenant, false)", conn);
        command.Parameters.AddWithValue("tenant", tenant.ToString("D"));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task ExecuteAsync(NpgsqlConnection conn, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, conn);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
