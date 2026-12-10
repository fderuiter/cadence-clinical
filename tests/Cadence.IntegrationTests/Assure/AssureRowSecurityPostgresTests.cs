using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Database;
using Cadence.Testing;

using FluentAssertions;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Assure;

[Trait("Category", "Integration")]
public sealed class AssureRowSecurityPostgresTests(ThrowawayPostgresDatabase database) : IClassFixture<ThrowawayPostgresDatabase>
{
    private static readonly string[] TenantTables =
    [
        "audit_log_entries",
        "assure_ctq_factors",
        "assure_capa_records",
        "assure_lock_readiness_snapshots",
        "assure_idempotency_records",
        "assure_kri_policies",
        "assure_kri_measure_mappings",
        "assure_kri_signal_evaluations",
        "assure_kri_signal_reviews",
        "assure_release_dispositions",
        "inspection_binders",
    ];

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task AssureSchema_ForcesTenantIsolationWithNonBypassRole()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string admin = database.AdminDatabaseConnectionString!;
        await AssureModuleIntegrationTests.MigrateAsync(admin, ct);
        await using var conn = new NpgsqlConnection(admin);
        await conn.OpenAsync(ct);

        foreach (string table in TenantTables)
        {
            await using var metadata = new NpgsqlCommand(
                """
                SELECT c.relrowsecurity AND c.relforcerowsecurity
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'assure' AND c.relname = @table
                """,
                conn);
            metadata.Parameters.AddWithValue("table", table);
            (await metadata.ExecuteScalarAsync(ct)).Should().Be(true, "forced tenant RLS is mandatory for assure.{0}", table);
        }

        string role = $"cadence_it_assure_{Guid.NewGuid():N}";
        Guid tenant = Guid.CreateVersion7();
        string insert = """
            INSERT INTO assure.assure_ctq_factors
                ("Id", tenant_id, study_key, "FactorCode", "Title", "RiskLevel", "ToleranceLimit", "AuditBlockHash", "RegisteredAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
            VALUES (gen_random_uuid(), @tenant, gen_random_uuid(), 'CTQ-RLS-1', 'RLS Isolation Proof', 'Critical', '0%', 'hash', CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, 'assure-proof', 'Seed isolated CtQ', 1)
            """;

        await ExecuteAsync(conn, $"""
            CREATE ROLE "{role}" NOLOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
            GRANT USAGE ON SCHEMA assure, kernel TO "{role}";
            GRANT EXECUTE ON FUNCTION kernel.current_tenant_id() TO "{role}";
            GRANT SELECT ON ALL TABLES IN SCHEMA assure TO "{role}";
            GRANT INSERT ON assure.assure_ctq_factors TO "{role}";
            """, ct);

        try
        {
            await using (var seed = new NpgsqlCommand(insert, conn))
            {
                seed.Parameters.AddWithValue("tenant", tenant);
                await seed.ExecuteNonQueryAsync(ct);
            }

            await ExecuteAsync(conn, $"SET ROLE \"{role}\"", ct);
            (await CountFactorsAsync(conn, ct)).Should().Be(0L);
            await SetTenantAsync(conn, Guid.CreateVersion7(), ct);
            (await CountFactorsAsync(conn, ct)).Should().Be(0L);

            await using (var rejected = new NpgsqlCommand(insert, conn))
            {
                rejected.Parameters.AddWithValue("tenant", tenant);
                Func<Task> attempt = async () => { await rejected.ExecuteNonQueryAsync(ct); };
                (await attempt.Should().ThrowAsync<PostgresException>()).Which.SqlState
                    .Should().Be(PostgresErrorCodes.InsufficientPrivilege);
            }

            await SetTenantAsync(conn, tenant, ct);
            (await CountFactorsAsync(conn, ct)).Should().Be(1L);
        }
        finally
        {
            await ExecuteAsync(conn, $"RESET ROLE; DROP OWNED BY \"{role}\"; DROP ROLE \"{role}\";", CancellationToken.None);
        }
    }

    private static async Task<long> CountFactorsAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("SELECT COUNT(*) FROM assure.assure_ctq_factors", conn);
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
