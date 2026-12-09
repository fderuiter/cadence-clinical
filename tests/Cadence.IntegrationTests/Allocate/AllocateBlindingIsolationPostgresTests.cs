using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Database;
using Cadence.Products.Allocate.Persistence;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Allocate;

/// <summary>
/// Real PostgreSQL blinding isolation proof for Cadence Allocate (K-AUTH-4, K-SCOPE-1):
/// verifies <c>FORCE ROW LEVEL SECURITY</c>, dedicated <c>cadence_allocate_role</c> (<c>NOSUPERUSER NOBYPASSRLS</c>),
/// <c>42501</c> denial for every non-Allocate role (Folio, Atlas, Beacon, Assure, Workspace, Platform),
/// dual-gate <c>RESTRICTIVE</c> RLS (<c>cadence.tenant_id</c> AND <c>cadence.blinding_scope = 'allocate'</c>),
/// and insert-only immutability triggers (<c>23000</c>).
/// </summary>
[Trait("Category", "Integration")]
public sealed class AllocateBlindingIsolationPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private static readonly string[] AllAllocateTables =
    [
        "audit_log_entries",
        "allocate_randomization_schemes",
        "allocate_treatment_arms",
        "allocate_randomization_allocations",
        "allocate_unblinding_events",
        "allocate_unblinding_attempts",
        "allocate_unblinding_notifications",
        "allocate_supply_kits",
    ];

    private static readonly string[] BlindingProtectedTables =
    [
        "allocate_treatment_arms",
        "allocate_randomization_allocations",
        "allocate_unblinding_events",
        "allocate_unblinding_attempts",
        "allocate_unblinding_notifications",
    ];

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-SCOPE-1")]
    public async Task AllocateSchema_EnforcesDedicatedBlindingRole_RestrictiveRls_AndImmutabilityTriggers_InPostgres()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string adminCs = database.AdminDatabaseConnectionString!;

        // 1. Migrate AllocateDbContext using admin connection (creates cadence_allocate_role + forced RLS + barriers).
        DbContextOptions<AllocateDbContext> options = new DbContextOptionsBuilder<AllocateDbContext>()
            .UseNpgsql(adminCs)
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using (var db = new AllocateDbContext(options))
        {
            await db.Database.MigrateAsync(ct);
        }

        // Verify FORCE ROW LEVEL SECURITY on all 6 allocate.* tables and cadence_allocate_role attributes.
        await using (var adminConn = new NpgsqlConnection(adminCs))
        {
            await adminConn.OpenAsync(ct);

            foreach (string table in AllAllocateTables)
            {
                await using var cmd = new NpgsqlCommand(
                    """
                    SELECT c.relrowsecurity AND c.relforcerowsecurity
                    FROM pg_class c
                    JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = 'allocate' AND c.relname = @table
                    """,
                    adminConn);
                cmd.Parameters.AddWithValue("table", table);
                bool forcedRls = (bool)(await cmd.ExecuteScalarAsync(ct))!;
                forcedRls.Should().BeTrue("allocate.{0} must enable and FORCE ROW LEVEL SECURITY", table);
            }

            await using var roleCmd = new NpgsqlCommand(
                "SELECT rolsuper OR rolbypassrls FROM pg_roles WHERE rolname = @role",
                adminConn);
            roleCmd.Parameters.AddWithValue("role", AllocateBlindingIsolationSql.AllocateRoleName);
            bool privileged = (bool)(await roleCmd.ExecuteScalarAsync(ct))!;
            privileged.Should().BeFalse("cadence_allocate_role must be NOSUPERUSER NOBYPASSRLS");
        }

        // 2. Create per-test suffixed login roles for all non-Allocate products + 1 authorized Allocate member.
        string suffix = Guid.NewGuid().ToString("N")[..12];
        string password = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20));
        string[] nonAllocateRoles =
        [
            $"cadence_it_folio_{suffix}",
            $"cadence_it_atlas_{suffix}",
            $"cadence_it_beacon_{suffix}",
            $"cadence_it_assure_{suffix}",
            $"cadence_it_workspace_{suffix}",
            $"cadence_it_platform_{suffix}",
            $"cadence_it_blueprint_{suffix}",
            $"cadence_it_vigil_{suffix}",
            $"cadence_it_lens_{suffix}",
        ];
        string allocateMemberRole = $"cadence_it_alloc_{suffix}";
        var createdRoles = new List<string>(nonAllocateRoles) { allocateMemberRole };
        var roleConnectionStrings = new List<string>();

        try
        {
            await using (var adminConn = new NpgsqlConnection(adminCs))
            {
                await adminConn.OpenAsync(ct);
                foreach (string role in nonAllocateRoles)
                {
                    await ExecuteNonQueryAsync(
                        adminConn,
                        $"CREATE ROLE \"{role}\" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{password}';",
                        ct);
                }

                await ExecuteNonQueryAsync(
                    adminConn,
                    $"""
                    CREATE ROLE "{allocateMemberRole}" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE IN ROLE "{AllocateBlindingIsolationSql.AllocateRoleName}" PASSWORD '{password}';
                    GRANT USAGE ON SCHEMA "kernel" TO "{allocateMemberRole}";
                    GRANT EXECUTE ON FUNCTION "kernel".current_tenant_id() TO "{allocateMemberRole}";
                    """,
                    ct);
            }

            string allocMemberCs = BuildRoleConnectionString(adminCs, allocateMemberRole, password);
            roleConnectionStrings.Add(allocMemberCs);

            Guid tenantA = Guid.CreateVersion7();
            Guid tenantB = Guid.CreateVersion7();
            Guid studyId = Guid.CreateVersion7();
            Guid schemeId = Guid.CreateVersion7();
            Guid armId = Guid.CreateVersion7();
            Guid allocationId = Guid.CreateVersion7();
            Guid participantId = Guid.CreateVersion7();

            // 3. Seed scheme, treatment arm, and allocation as cadence_it_alloc_{s} with tenant_id + blinding_scope.
            await using (var allocConn = new NpgsqlConnection(allocMemberCs))
            {
                await allocConn.OpenAsync(ct);
                await SetSessionScopeAsync(allocConn, tenantA.ToString("D"), AllocateBlindingIsolationSql.BlindingScopeValue, ct);

                await ExecuteNonQueryAsync(
                    allocConn,
                    $"""
                    INSERT INTO "allocate"."allocate_randomization_schemes"
                        ("Id", tenant_id, study_key, "SchemeCode", "BlockSize", "AuditBlockHash", "RegisteredAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
                    VALUES
                        ('{schemeId:D}', '{tenantA:D}', '{studyId:D}', 'PG-SCHEME-01', 4, 'hash-scheme', NOW(), NOW(), 'alloc-seeder', 'Seed scheme', 1);
                    """,
                    ct);

                await ExecuteNonQueryAsync(
                    allocConn,
                    $"""
                    INSERT INTO "allocate"."allocate_treatment_arms"
                        ("Id", tenant_id, study_key, scheme_id, "ArmCode", "ArmLabel", "AllocationRatio", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
                    VALUES
                        ('{armId:D}', '{tenantA:D}', '{studyId:D}', '{schemeId:D}', 'ARM-PG-ACTIVE', 'Active 100mg', 1, NOW(), 'alloc-seeder', 'Seed arm', 1);
                    """,
                    ct);

                await ExecuteNonQueryAsync(
                    allocConn,
                    $"""
                    INSERT INTO "allocate"."allocate_randomization_allocations"
                        ("Id", tenant_id, study_key, scheme_id, treatment_arm_id, participant_key, "StratumKey", "KitReference", "SequenceNumber", "AuditBlockHash", "AllocatedAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
                    VALUES
                        ('{allocationId:D}', '{tenantA:D}', '{studyId:D}', '{schemeId:D}', '{armId:D}', '{participantId:D}', 'STRAT-1', 'KIT-PG-1', 1, 'hash-alloc', NOW(), NOW(), 'alloc-seeder', 'Seed allocation', 1);
                    """,
                    ct);
            }

            // 4. Assert EVERY non-Allocate role gets PostgreSQL 42501 on SELECT/INSERT/UPDATE/DELETE against blinding tables.
            foreach (string role in nonAllocateRoles)
            {
                string roleCs = BuildRoleConnectionString(adminCs, role, password);
                roleConnectionStrings.Add(roleCs);

                await using var roleConn = new NpgsqlConnection(roleCs);
                await roleConn.OpenAsync(ct);
                await SetSessionScopeAsync(roleConn, tenantA.ToString("D"), AllocateBlindingIsolationSql.BlindingScopeValue, ct);

                foreach (string table in BlindingProtectedTables)
                {
                    await AssertInsufficientPrivilegeAsync(roleConn, $"SELECT count(*) FROM \"allocate\".\"{table}\";", role, table, "SELECT", ct);
                    await AssertInsufficientPrivilegeAsync(roleConn, $"DELETE FROM \"allocate\".\"{table}\";", role, table, "DELETE", ct);
                    await AssertInsufficientPrivilegeAsync(roleConn, $"UPDATE \"allocate\".\"{table}\" SET \"VersionIndex\" = 2;", role, table, "UPDATE", ct);
                    await AssertInsufficientPrivilegeAsync(roleConn, $"INSERT INTO \"allocate\".\"{table}\" DEFAULT VALUES;", role, table, "INSERT", ct);
                }
            }

            // 5. Assert cadence_it_alloc_{s} reads own tenant ONLY when BOTH tenant_id AND blinding_scope match,
            //    sees 0 rows without blinding_scope or with different tenant, and cannot UPDATE/DELETE immutable allocation rows (23000).
            await using (var allocConn = new NpgsqlConnection(allocMemberCs))
            {
                await allocConn.OpenAsync(ct);

                // Both tenantA and blinding_scope='allocate' -> sees 1 arm and 1 allocation.
                await SetSessionScopeAsync(allocConn, tenantA.ToString("D"), AllocateBlindingIsolationSql.BlindingScopeValue, ct);
                (await CountAsync(allocConn, "allocate_treatment_arms", ct)).Should().Be(1);
                (await CountAsync(allocConn, "allocate_randomization_allocations", ct)).Should().Be(1);

                // Missing blinding_scope -> RESTRICTIVE policy yields 0 rows.
                await SetSessionScopeAsync(allocConn, tenantA.ToString("D"), string.Empty, ct);
                (await CountAsync(allocConn, "allocate_treatment_arms", ct)).Should().Be(0);
                (await CountAsync(allocConn, "allocate_randomization_allocations", ct)).Should().Be(0);

                // Different tenant B with blinding_scope='allocate' -> tenant RLS yields 0 rows.
                await SetSessionScopeAsync(allocConn, tenantB.ToString("D"), AllocateBlindingIsolationSql.BlindingScopeValue, ct);
                (await CountAsync(allocConn, "allocate_treatment_arms", ct)).Should().Be(0);
                (await CountAsync(allocConn, "allocate_randomization_allocations", ct)).Should().Be(0);

                // Restore tenantA + blinding_scope and verify insert-only immutability trigger rejects UPDATE and DELETE with 23000.
                await SetSessionScopeAsync(allocConn, tenantA.ToString("D"), AllocateBlindingIsolationSql.BlindingScopeValue, ct);
                Func<Task> updateAct = () => ExecuteNonQueryAsync(
                    allocConn,
                    $"UPDATE \"allocate\".\"allocate_randomization_allocations\" SET \"KitReference\" = 'TAMPERED' WHERE \"Id\" = '{allocationId:D}';",
                    ct);
                PostgresException updateEx = (await updateAct.Should().ThrowAsync<PostgresException>()).Which;
                updateEx.SqlState.Should().Be("23000");

                Func<Task> deleteAct = () => ExecuteNonQueryAsync(
                    allocConn,
                    $"DELETE FROM \"allocate\".\"allocate_randomization_allocations\" WHERE \"Id\" = '{allocationId:D}';",
                    ct);
                PostgresException deleteEx = (await deleteAct.Should().ThrowAsync<PostgresException>()).Which;
                deleteEx.SqlState.Should().Be("23000");

                // Insert an append-only unblinding attempt and verify UPDATE/DELETE are rejected with 23000.
                Guid attemptId = Guid.CreateVersion7();
                await ExecuteNonQueryAsync(
                    allocConn,
                    $"""
                    INSERT INTO "allocate"."allocate_unblinding_attempts"
                        ("Id", tenant_id, study_code, allocation_id, subject_code, actor_id, decision, failure_reason, attestation_token_hash, clinical_justification, policy_version, attempted_at_utc, "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
                    VALUES
                        ('{attemptId:D}', '{tenantA:D}', 'STUDY-PG-01', '{allocationId:D}', 'SUBJ-PG-01', 'med-monitor-1', 'DENIED_AUTHORITY', 'No grant', NULL, NULL, 'v1', NOW(), NOW(), 'med-monitor-1', 'Attempt test', 1);
                    """,
                    ct);

                Func<Task> attemptUpdateAct = () => ExecuteNonQueryAsync(
                    allocConn,
                    $"UPDATE \"allocate\".\"allocate_unblinding_attempts\" SET decision = 'GRANTED' WHERE \"Id\" = '{attemptId:D}';",
                    ct);
                PostgresException attemptUpdateEx = (await attemptUpdateAct.Should().ThrowAsync<PostgresException>()).Which;
                attemptUpdateEx.SqlState.Should().Be("23000");

                Func<Task> attemptDeleteAct = () => ExecuteNonQueryAsync(
                    allocConn,
                    $"DELETE FROM \"allocate\".\"allocate_unblinding_attempts\" WHERE \"Id\" = '{attemptId:D}';",
                    ct);
                PostgresException attemptDeleteEx = (await attemptDeleteAct.Should().ThrowAsync<PostgresException>()).Which;
                attemptDeleteEx.SqlState.Should().Be("23000");
            }
        }
        finally
        {
            foreach (string cs in roleConnectionStrings)
            {
                using var conn = new NpgsqlConnection(cs);
                NpgsqlConnection.ClearPool(conn);
            }

            await using var cleanupConn = new NpgsqlConnection(adminCs);
            await cleanupConn.OpenAsync(ct);
            foreach (string role in createdRoles)
            {
                await ExecuteNonQueryAsync(
                    cleanupConn,
                    $"""
                    REVOKE EXECUTE ON FUNCTION "kernel".current_tenant_id() FROM "{role}";
                    REVOKE USAGE ON SCHEMA "kernel" FROM "{role}";
                    DROP ROLE IF EXISTS "{role}";
                    """,
                    ct);
            }
        }
    }

    private static string BuildRoleConnectionString(string adminCs, string roleName, string password) =>
        new NpgsqlConnectionStringBuilder(adminCs)
        {
            Username = roleName,
            Password = password,
        }.ConnectionString;

    private static async Task SetSessionScopeAsync(NpgsqlConnection conn, string tenantId, string blindingScope, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            """
            SELECT set_config('cadence.tenant_id', @tenant, false),
                   set_config('cadence.blinding_scope', @scope, false);
            """,
            conn);
        cmd.Parameters.AddWithValue("tenant", tenantId);
        cmd.Parameters.AddWithValue("scope", blindingScope);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<long> CountAsync(NpgsqlConnection conn, string table, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"SELECT count(*) FROM \"allocate\".\"{table}\";", conn);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static async Task ExecuteNonQueryAsync(NpgsqlConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task AssertInsufficientPrivilegeAsync(
        NpgsqlConnection conn,
        string sql,
        string role,
        string table,
        string operation,
        CancellationToken ct)
    {
        Func<Task> act = () => ExecuteNonQueryAsync(conn, sql, ct);
        PostgresException ex = (await act.Should().ThrowAsync<PostgresException>(
            "{0} must be denied {1} on allocate.{2}", role, operation, table)).Which;
        ex.SqlState.Should().Be("42501", "{0} {1} on allocate.{2} must fail with insufficient_privilege", role, operation, table);
    }
}
