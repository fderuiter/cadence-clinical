using System;
using System.Linq;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Domain.Bitemporal;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Bitemporal;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Applies the kernel migrations to a real PostgreSQL server and checks the schema itself: tables, bitemporal guards,
/// database constraints and the K-TX-2 write guard. Commands are covered by <see cref="KernelCommandPipelinePostgresTests"/>.
/// Skipped unless <c>CADENCE_TEST_POSTGRES</c> or <c>CADENCE_TEST_DOCKER=1</c> is set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelSchemaPostgresTests(KernelPostgresFixture fixture) : IClassFixture<KernelPostgresFixture>
{
    private const string Reason = "Integration test setup";

    /// <summary>
    /// Validates that the kernel migrations apply cleanly, leave nothing pending, and create every table plus the
    /// migrations history inside the <c>kernel</c> schema (ADR-2247).
    /// </summary>
    [Fact(DisplayName = "KernelMigrations_ApplyToPostgres_CreatingEveryTableInKernelSchema")]
    public async Task KernelMigrationsApplyToPostgresCreatingEveryTableInKernelSchema()
    {
        fixture.SkipIfUnavailable();
        await using var context = fixture.CreateAdminContext();

        (await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();

        var tables = await context.Database
            .SqlQuery<string>($"SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = {KernelDbContext.Schema}")
            .ToListAsync(TestContext.Current.CancellationToken);
        tables.Should().BeEquivalentTo(
            "__ef_migrations_history", "tenants", "organizations", "people", "sites", "studies", "study_sites",
            "provenance_activities", "domain_events", "audit_entries", "audit_chain_heads", "outbox_messages", "outbox_quarantine_messages",
            "idempotency_records", "audit_chain_seals", "tenant_memberships",
            "code_systems", "code_system_versions", "code_system_entries", "concepts", "concept_revisions", "concept_mappings",
            "standard_versions", "standard_datasets", "standard_variables", "standard_value_level_definitions",
            "standard_terminology", "library_items", "study_standards_profiles",
            "protocol_versions", "attestations", "participants", "enrollments", "enrollment_status_periods",
            "lineage_nodes", "lineage_edges", "activity_entries", "artifacts", "artifact_versions", "roles", "grants",
            "grant_periods", "work_queue_definitions", "validation_runs", "validation_run_packs", "validation_run_datasets",
            "validation_run_inputs", "validation_detections", "validation_findings", "effectivities", "effectivity_status_periods",
            "qualifications", "qualification_periods", "qualification_requirements", "qualification_requirement_periods", "proposals",
            "form_version_snapshots", "observations", "observation_revisions", "assertions", "lock_certificates", "collection_instances",
            "collection_instance_members", "subscriptions", "subscription_periods", "product_entitlements",
            "biostat_export_audit_logs", "recovery_epochs", "product_write_receipts",
            "clinical_notification_subscriptions", "eligible_notification_deliveries",
            "legal_holds", "disposition_decisions",
            "configuration_revisions", "release_promotions", "operational_incidents", "operation_family_latch_events",
            "identifier_types", "patient_moved_links",
            "authority_revocations", "privileged_session_activities", "refresh_token_families", "refresh_token_generations",
            "export_signature_sidecars", "account_security_records");
    }

    /// <summary>
    /// Validates that every bitemporal table the kernel maps carries the K-TIME-2 exclusion constraint and the K-TIME-1
    /// append-only triggers, so a migration that forgets <c>CreateBitemporalGuards</c> fails here.
    /// </summary>
    [Fact(DisplayName = "KernelBitemporalTables_AllCarryExclusionConstraint_AndAppendOnlyTriggers")]
    [KernelRule("K-TIME-1")]
    [KernelRule("K-TIME-2")]
    public async Task KernelBitemporalTablesAllCarryExclusionConstraintAndAppendOnlyTriggers()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        await using var context = fixture.CreateAdminContext();

        var bitemporalTables = context.Model.GetEntityTypes()
            .Where(e => typeof(IBitemporalEntity).IsAssignableFrom(e.ClrType))
            .Select(e => e.GetTableName()!)
            .ToList();

        foreach (var table in bitemporalTables)
        {
            await BitemporalGuardAssertions.AssertGuardedAsync(context, table, ct);
        }
    }

    /// <summary>
    /// Validates that a tenant → organization → site → study → study-site graph round-trips strongly-typed IDs and
    /// foreign keys through PostgreSQL.
    /// </summary>
    [Fact(DisplayName = "KernelIdentityGraph_Persists_WithTypedIdsAndForeignKeys")]
    public async Task KernelIdentityGraphPersistsWithTypedIdsAndForeignKeys()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var graph = NewGraph();

        await fixture.SeedAsync(graph.Tenant, graph.Sponsor, graph.Institution, graph.Site, graph.Study, graph.StudySite);

        await using var read = fixture.CreateAdminContext();
        var studySite = await read.StudySites.AsNoTracking().SingleAsync(s => s.Id == graph.StudySite.Id, ct);
        studySite.StudyId.Should().Be(graph.Study.Id);
        studySite.SiteId.Should().Be(graph.Site.Id);
        studySite.TenantId.Should().Be(graph.Tenant.Id);
        studySite.CreatedBy.Should().Be(KernelPostgresFixture.ActorId);
    }

    /// <summary>
    /// Validates the K-TX-2 write guard: a kernel context refuses <c>SaveChanges</c> outside the command pipeline, so
    /// no code path can change kernel state without provenance, an event and an audit link.
    /// </summary>
    [Fact(DisplayName = "KernelDbContext_SaveOutsidePipeline_IsRefused")]
    [KernelRule("K-TX-2")]
    public async Task KernelDbContextSaveOutsidePipelineIsRefused()
    {
        fixture.SkipIfUnavailable();
        await using var context = fixture.CreateAdminContext();
        context.Add(NewGraph().Tenant);

        var act = () => context.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage("K-TX-2*");
    }

    /// <summary>
    /// Validates that the database, not only the model, enforces tenant-code uniqueness and study-site foreign keys.
    /// </summary>
    [Fact(DisplayName = "KernelConstraints_RejectDuplicateTenantCode_AndDanglingStudySite")]
    public async Task KernelConstraintsRejectDuplicateTenantCodeAndDanglingStudySite()
    {
        fixture.SkipIfUnavailable();
        var graph = NewGraph();

        await fixture.SeedAsync(graph.Tenant);

        var duplicate = () => fixture.SeedAsync(
            new Tenant(TenantId.New(), graph.Tenant.Code, "Duplicate", KernelPostgresFixture.ActorId, Reason));
        (await duplicate.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>().Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);

        var dangling = () => fixture.SeedAsync(new StudySite(
            StudySiteId.New(), graph.Tenant.Id, StudyId.New(), SiteId.New(), "Selected", KernelPostgresFixture.ActorId, Reason));
        (await dangling.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>().Which.SqlState.Should().Be(PostgresErrorCodes.ForeignKeyViolation);
    }

    /// <summary>
    /// Validates that <see cref="KernelDatabase.GrantAppRoleSql"/> and <see cref="KernelDatabase.GrantAppRoleSqlForQuotedRole"/>
    /// execute cleanly for both ordinary roles and quoted roles containing dollar-quote delimiters (<c>$$</c>), both when
    /// every insert-only table exists (revoking <c>UPDATE</c>) and when an insert-only table is absent.
    /// </summary>
    [Fact(DisplayName = "GrantAppRoleSql_RevokesInsertOnlyUpdate_ForOrdinaryAndDollarQuotedRoles_WhenTablePresentOrAbsent")]
    public async Task GrantAppRoleSqlRevokesInsertOnlyUpdateForOrdinaryAndDollarQuotedRolesWhenTablePresentOrAbsent()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tempDbName = $"cadence_grant_test_{suffix}";
        var ordinaryRole = $"cadence_ord_{suffix}";
        var dollarRoleName = $"cadence$$role_{suffix}";
        var quotedDollarRole = $"\"{dollarRoleName}\"";

        var serverAdminBuilder = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString!) { Database = "postgres" };
        var tempDbBuilder = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString!) { Database = tempDbName };

        await using (var serverConn = new NpgsqlConnection(serverAdminBuilder.ConnectionString))
        {
            await serverConn.OpenAsync(ct);
            await using (var createDb = new NpgsqlCommand($"CREATE DATABASE \"{tempDbName}\";", serverConn))
            {
                await createDb.ExecuteNonQueryAsync(ct);
            }

            await using var createRoles = new NpgsqlCommand(
                $"""
                CREATE ROLE "{ordinaryRole}" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
                CREATE ROLE {quotedDollarRole} LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
                """,
                serverConn);
            await createRoles.ExecuteNonQueryAsync(ct);
        }

        try
        {
            await KernelDatabase.MigrateAsync(tempDbBuilder.ConnectionString, ct);

            await using var dbConn = new NpgsqlConnection(tempDbBuilder.ConnectionString);
            await dbConn.OpenAsync(ct);

            // 1. Insert-only tables present: both ordinary and dollar-sign roles succeed and have UPDATE revoked.
            await using (var grantOrdinary = new NpgsqlCommand(KernelDatabase.GrantAppRoleSql(ordinaryRole), dbConn))
            {
                await grantOrdinary.ExecuteNonQueryAsync(ct);
            }

            await using (var grantDollar = new NpgsqlCommand(KernelDatabase.GrantAppRoleSqlForQuotedRole(quotedDollarRole), dbConn))
            {
                await grantDollar.ExecuteNonQueryAsync(ct);
            }

            foreach (var roleName in new[] { ordinaryRole, dollarRoleName })
            {
                await using var checkCmd = new NpgsqlCommand(
                    "SELECT has_table_privilege(@role, 'kernel.audit_entries', 'UPDATE'), has_table_privilege(@role, 'kernel.audit_entries', 'INSERT'), has_table_privilege(@role, 'kernel.studies', 'UPDATE');",
                    dbConn);
                checkCmd.Parameters.AddWithValue("role", roleName);
                await using var reader = await checkCmd.ExecuteReaderAsync(ct);
                (await reader.ReadAsync(ct)).Should().BeTrue();
                reader.GetBoolean(0).Should().BeFalse($"UPDATE on insert-only kernel.audit_entries must be revoked for {roleName}");
                reader.GetBoolean(1).Should().BeTrue($"INSERT on kernel.audit_entries must remain granted for {roleName}");
                reader.GetBoolean(2).Should().BeTrue($"UPDATE on mutable kernel.studies must remain granted for {roleName}");
            }

            // 2. Insert-only table absent: drop one insert-only table and verify both grant scripts still succeed cleanly
            //    while still revoking UPDATE on remaining insert-only tables.
            await using (var dropCmd = new NpgsqlCommand("DROP TABLE kernel.recovery_epochs CASCADE;", dbConn))
            {
                await dropCmd.ExecuteNonQueryAsync(ct);
            }

            await using (var regrantOrdinary = new NpgsqlCommand(KernelDatabase.GrantAppRoleSql(ordinaryRole), dbConn))
            {
                await regrantOrdinary.ExecuteNonQueryAsync(ct);
            }

            await using (var regrantDollar = new NpgsqlCommand(KernelDatabase.GrantAppRoleSqlForQuotedRole(quotedDollarRole), dbConn))
            {
                await regrantDollar.ExecuteNonQueryAsync(ct);
            }

            foreach (var roleName in new[] { ordinaryRole, dollarRoleName })
            {
                await using var checkCmd = new NpgsqlCommand(
                    "SELECT has_table_privilege(@role, 'kernel.audit_entries', 'UPDATE');",
                    dbConn);
                checkCmd.Parameters.AddWithValue("role", roleName);
                ((bool)(await checkCmd.ExecuteScalarAsync(ct))!).Should().BeFalse(
                    $"UPDATE on remaining insert-only kernel.audit_entries must stay revoked for {roleName} when another insert-only table is absent");
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var cleanupConn = new NpgsqlConnection(serverAdminBuilder.ConnectionString);
            await cleanupConn.OpenAsync(ct);
            await using (var terminateCmd = new NpgsqlCommand(
                $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{tempDbName}' AND pid <> pg_backend_pid();",
                cleanupConn))
            {
                await terminateCmd.ExecuteNonQueryAsync(ct);
            }

            await using (var dropDbCmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{tempDbName}\";", cleanupConn))
            {
                await dropDbCmd.ExecuteNonQueryAsync(ct);
            }

            await using var dropRolesCmd = new NpgsqlCommand(
                $"""
                DROP ROLE IF EXISTS "{ordinaryRole}";
                DROP ROLE IF EXISTS {quotedDollarRole};
                """,
                cleanupConn);
            await dropRolesCmd.ExecuteNonQueryAsync(ct);
        }
    }

    internal static (Tenant Tenant, Organization Sponsor, Organization Institution, Site Site, Study Study, StudySite StudySite) NewGraph()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        const string actor = KernelPostgresFixture.ActorId;
        var tenant = new Tenant(TenantId.New(), $"T-{suffix}", "Integration tenant", actor, Reason);
        var sponsor = new Organization(OrganizationId.New(), tenant.Id, $"SP-{suffix}", "Sponsor", OrganizationKind.Sponsor, actor, Reason);
        var institution = new Organization(OrganizationId.New(), tenant.Id, $"IN-{suffix}", "Hospital", OrganizationKind.SiteInstitution, actor, Reason);
        var site = new Site(SiteId.New(), tenant.Id, institution.Id, $"S-{suffix}", "Site 101", "US", actor, Reason);
        var study = new Study(StudyId.New(), tenant.Id, sponsor.Id, $"ST-{suffix}", "Integration study", "Phase II", actor, Reason);
        var studySite = new StudySite(StudySiteId.New(), tenant.Id, study.Id, site.Id, "Selected", actor, Reason);
        return (tenant, sponsor, institution, site, study, studySite);
    }
}
