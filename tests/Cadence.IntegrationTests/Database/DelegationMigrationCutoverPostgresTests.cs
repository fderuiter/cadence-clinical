using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Ctms.Application;
using Cadence.Apps.Ctms.Application.Services;
using Cadence.Apps.Ctms.Endpoints;
using Cadence.Apps.Ctms.Infrastructure.Kernel;
using Cadence.Apps.Ctms.Infrastructure.Persistence;
using Cadence.Apps.Knowledge.Application;
using Cadence.Apps.Knowledge.Endpoints;
using Cadence.Apps.Knowledge.Infrastructure;
using Cadence.Apps.Knowledge.Infrastructure.Persistence;
using Cadence.Database;
using Cadence.Database.Temporal;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Database;

/// <summary>
/// Verifies that upgrading populated <c>ctms</c> and <c>knowledge</c> schemas across the standalone delegation
/// retirement migrations (<c>20261128061949_RetireStandaloneDoaTables</c> and
/// <c>20261128062100_ConsolidateTrainingAndRetireDelegations</c>) fails closed with SQLSTATE <c>KD001</c> if
/// backfill reconciliation is incomplete, and preserves all historical assignments, sign-off hashes, and bitemporal
/// period ranges under <c>NOSUPERUSER NOBYPASSRLS</c> row-level security.
/// </summary>
public sealed class DelegationMigrationCutoverPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private const string CtmsCutoverMigrationSuffix = "_RetireStandaloneDoaTables";
    private const string KnowledgeCutoverMigrationSuffix = "_ConsolidateTrainingAndRetireDelegations";
    private const string ReconciliationFailureSqlState = "KD001";

    private static readonly Guid TenantAlphaId = DeterministicTenantCodeResolver.ComputeDeterministicGuid("tenant-alpha");
    private static readonly Guid TenantBetaId = DeterministicTenantCodeResolver.ComputeDeterministicGuid("tenant-beta");

    private static readonly DateTimeOffset T0 = new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T1 = new(2026, 10, 10, 14, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T2 = new(2026, 10, 20, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CtmsRetireStandaloneDoaTables_FailsClosedWithKd001WhenIncomplete_ThenUpgradesPopulatedDatabasePreservingBitemporalHistory()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        await using var host = BuildServiceHost<CtmsDbContext>(database.ConnectionString!, "ctms");
        await MigrateBeforeAsync<CtmsDbContext>(host.Services, CtmsCutoverMigrationSuffix, ct);

        await SeedLegacyCtmsDelegationsAsync(database.ConnectionString!, ct);

        // 1. Prove fail-closed cutover guard (KD001): simulate an incomplete period backfill and verify full rollback.
        await InstallBackfillSabotageEventTriggerAsync(
            database.AdminDatabaseConnectionString!,
            schema: "ctms",
            table: "ctms_doa_task_endorsement_periods",
            skippedStaffUserId: "staff-crc-1",
            eventTriggerName: "trg_sabotage_ctms_doa_cutover",
            ct);

        try
        {
            Func<Task> act = () => MigrateToAsync<CtmsDbContext>(host.Services, targetMigration: null, ct);
            var ex = await act.Should().ThrowAsync<PostgresException>();
            ex.Which.SqlState.Should().Be(ReconciliationFailureSqlState);
        }
        finally
        {
            await DropSabotageEventTriggerAsync(
                database.AdminDatabaseConnectionString!,
                schema: "ctms",
                eventTriggerName: "trg_sabotage_ctms_doa_cutover",
                ct);
        }

        // Legacy tables and rows must remain completely intact after the failed cutover rolls back.
        (await TableExistsAsync(database.ConnectionString!, "ctms", "ctms_delegations", ct)).Should().BeTrue();
        (await TableExistsAsync(database.ConnectionString!, "ctms", "doa_delegation_records", ct)).Should().BeTrue();
        (await CountTenantRowsAsync(database.ConnectionString!, "ctms", "ctms_delegations", TenantAlphaId, ct)).Should().Be(1L);
        (await CountTenantRowsAsync(database.ConnectionString!, "ctms", "doa_delegation_records", TenantAlphaId, ct)).Should().Be(3L);
        (await CountTenantRowsAsync(database.ConnectionString!, "ctms", "ctms_delegations", TenantBetaId, ct)).Should().Be(1L);

        // 2. Run the real upgrade on the populated multi-tenant database and verify full reconciliation.
        await MigrateToAsync<CtmsDbContext>(host.Services, targetMigration: null, ct);

        (await TableExistsAsync(database.ConnectionString!, "ctms", "ctms_delegations", ct)).Should().BeFalse();
        (await TableExistsAsync(database.ConnectionString!, "ctms", "ctms_delegation_periods", ct)).Should().BeFalse();
        (await TableExistsAsync(database.ConnectionString!, "ctms", "doa_delegation_records", ct)).Should().BeFalse();
        (await TableExistsAsync(database.ConnectionString!, "ctms", "doa_delegation_periods", ct)).Should().BeFalse();

        // Tenant isolation: tenant-alpha sees its 4 endorsements and 9 period slices (5 + 2 + 2 synthesized); tenant-beta sees its 1 endorsement and 1 period.
        (await CountTenantRowsAsync(database.ConnectionString!, "ctms", "ctms_doa_task_endorsements", TenantAlphaId, ct)).Should().Be(4L);
        (await CountTenantRowsAsync(database.ConnectionString!, "ctms", "ctms_doa_task_endorsement_periods", TenantAlphaId, ct)).Should().Be(9L);
        (await CountTenantRowsAsync(database.ConnectionString!, "ctms", "ctms_doa_task_endorsements", TenantBetaId, ct)).Should().Be(1L);
        (await CountTenantRowsAsync(database.ConnectionString!, "ctms", "ctms_doa_task_endorsement_periods", TenantBetaId, ct)).Should().Be(1L);

        // KT001 bitemporal immutability holds on migrated period rows.
        await AssertSqlStateForTenantCommandAsync(
            database.ConnectionString!,
            TenantAlphaId,
            """DELETE FROM "ctms"."ctms_doa_task_endorsement_periods";""",
            StandaloneTemporalSql.AppendOnlyViolationSqlState,
            ct);

        // 3. Query through DoaQueryAndExportService on PostgreSQL across current and bitemporal as_of instants.
        var clock = new FakeClock(T2.AddDays(5));
        var kernelTrust = new InMemoryCtmsKernelTrustClient(clock);
        using var _ = host.Services.GetRequiredService<ITenantScope>().Bind(TenantAlphaId);
        await using var queryScope = host.Services.CreateAsyncScope();
        var queryDb = queryScope.ServiceProvider.GetRequiredService<CtmsDbContext>();
        var siteScope = new CtmsSiteScopeService(queryDb);
        var queryService = new DoaQueryAndExportService(queryDb, new CtmsUnitOfWork(queryDb), siteScope, clock, kernelTrust);
        var caller = CreateCaller("tenant-alpha", ["CARDIO-2026"], ["SITE-101"]);

        // Current snapshot: del-1 (ctms_delegations) is revoked; disambiguated doa:del-1 is active & signed off with
        // resolved StudyId CARDIO-2026; doa-unperioded-1 is active; soft-deleted doa-deleted-1 is excluded.
        var currentRes = await queryService.GetSiteDoaLogAsync("SITE-101", caller, ct, studyId: "CARDIO-2026");
        var currentLog = currentRes.Should().BeOfType<Ok<DoaLogResponseDto>>().Which.Value!.DelegatedStaff;
        currentLog.Should().HaveCount(3);
        currentLog.Should().ContainSingle(d => d.RecordId == "del-1" && !d.IsActive && d.SignedOff);
        currentLog.Should().ContainSingle(d => d.RecordId.StartsWith("doa:del-1", StringComparison.Ordinal) && d.IsActive && d.SignedOff);
        currentLog.Should().ContainSingle(d => d.RecordId == "doa-unperioded-1" && d.IsActive && !d.SignedOff);
        currentLog.Should().NotContain(d => d.RecordId == "doa-deleted-1");

        // Preserved PI signature hash and resolved StudyId on migrated doa_delegation_records row.
        var migratedDoaRow = await queryDb.CtmsDoaTaskEndorsements.AsNoTracking()
            .SingleAsync(d => d.LegacySourceTable == "doa_delegation_records" && d.LegacySourceId == "del-1", ct);
        migratedDoaRow.StudyId.Raw.Should().Be("CARDIO-2026");
        migratedDoaRow.PiSignatureHash.Should().Be("sha256-pi-seal-001");
        migratedDoaRow.SignedOffAt.Should().Be(T1);

        // Historical as_of at T0 + 1h (before PI sign-off at T1): both del-1 and doa:del-1 were active and unsigned.
        var t0Snapshot = (await queryService.GetSiteDoaLogAsync(
                "SITE-101",
                caller,
                ct,
                studyId: "CARDIO-2026",
                validAt: T0.AddHours(1),
                knownAt: T0.AddHours(1)))
            .Should().BeOfType<Ok<DoaLogResponseDto>>().Which.Value!.DelegatedStaff;
        t0Snapshot.Should().ContainSingle(d => d.RecordId == "del-1" && d.IsActive && !d.SignedOff);
        t0Snapshot.Should().ContainSingle(d => d.RecordId.StartsWith("doa:del-1", StringComparison.Ordinal) && d.IsActive && !d.SignedOff);

        // Historical as_of at T1 + 1h (after PI sign-off at T1, before revocation at T2): del-1 was active and signed off.
        var t1Snapshot = (await queryService.GetSiteDoaLogAsync(
                "SITE-101",
                caller,
                ct,
                studyId: "CARDIO-2026",
                validAt: T1.AddHours(1),
                knownAt: T1.AddHours(1)))
            .Should().BeOfType<Ok<DoaLogResponseDto>>().Which.Value!.DelegatedStaff;
        t1Snapshot.Should().ContainSingle(d => d.RecordId == "del-1" && d.IsActive && d.SignedOff);
        t1Snapshot.Should().ContainSingle(d => d.RecordId.StartsWith("doa:del-1", StringComparison.Ordinal) && d.IsActive && d.SignedOff);
    }

    [Fact]
    public async Task KnowledgeConsolidateTrainingAndRetireDelegations_FailsClosedWithKd001WhenIncomplete_ThenArchivesRecordsAndPeriodsQueryably()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        await using var host = BuildServiceHost<KnowledgeDbContext>(database.ConnectionString!, "knowledge");
        await MigrateBeforeAsync<KnowledgeDbContext>(host.Services, KnowledgeCutoverMigrationSuffix, ct);

        await SeedLegacyKnowledgeDelegationsAsync(database.ConnectionString!, ct);

        // 1. Prove fail-closed archive guard (KD001): simulate an incomplete period archive and verify full rollback.
        await InstallBackfillSabotageEventTriggerAsync(
            database.AdminDatabaseConnectionString!,
            schema: "knowledge",
            table: "archived_duty_endorsement_periods",
            skippedStaffUserId: "staff-rn-1",
            eventTriggerName: "trg_sabotage_knowledge_archive",
            ct);

        try
        {
            Func<Task> act = () => MigrateToAsync<KnowledgeDbContext>(host.Services, targetMigration: null, ct);
            var ex = await act.Should().ThrowAsync<PostgresException>();
            ex.Which.SqlState.Should().Be(ReconciliationFailureSqlState);
        }
        finally
        {
            await DropSabotageEventTriggerAsync(
                database.AdminDatabaseConnectionString!,
                schema: "knowledge",
                eventTriggerName: "trg_sabotage_knowledge_archive",
                ct);
        }

        (await TableExistsAsync(database.ConnectionString!, "knowledge", "DelegationRecords", ct)).Should().BeTrue();
        (await TableExistsAsync(database.ConnectionString!, "knowledge", "delegation_record_periods", ct)).Should().BeTrue();
        (await CountTenantRowsAsync(database.ConnectionString!, "knowledge", "DelegationRecords", TenantAlphaId, ct)).Should().Be(2L);
        (await CountTenantRowsAsync(database.ConnectionString!, "knowledge", "DelegationRecords", TenantBetaId, ct)).Should().Be(1L);

        // 2. Run the real upgrade and verify the retained archive + KA001/KT001/RLS invariants.
        await MigrateToAsync<KnowledgeDbContext>(host.Services, targetMigration: null, ct);

        (await TableExistsAsync(database.ConnectionString!, "knowledge", "DelegationRecords", ct)).Should().BeFalse();
        (await TableExistsAsync(database.ConnectionString!, "knowledge", "delegation_record_periods", ct)).Should().BeFalse();
        (await CountTenantRowsAsync(database.ConnectionString!, "knowledge", "archived_duty_endorsements", TenantAlphaId, ct)).Should().Be(2L);
        (await CountTenantRowsAsync(database.ConnectionString!, "knowledge", "archived_duty_endorsement_periods", TenantAlphaId, ct)).Should().Be(4L);
        (await CountTenantRowsAsync(database.ConnectionString!, "knowledge", "archived_duty_endorsements", TenantBetaId, ct)).Should().Be(1L);

        await AssertSqlStateForTenantCommandAsync(
            database.ConnectionString!,
            TenantAlphaId,
            """UPDATE "knowledge"."archived_duty_endorsements" SET "Status" = 'TAMPERED';""",
            StandaloneInsertOnlySql.ViolationSqlState,
            ct);
        await AssertSqlStateForTenantCommandAsync(
            database.ConnectionString!,
            TenantAlphaId,
            """DELETE FROM "knowledge"."archived_duty_endorsement_periods";""",
            StandaloneTemporalSql.AppendOnlyViolationSqlState,
            ct);

        // 3. Query retained archive through TrainingCurriculumService across current and bitemporal as_of instants.
        var clock = new FakeClock(T2.AddDays(5));
        using var _ = host.Services.GetRequiredService<ITenantScope>().Bind(TenantAlphaId);
        await using var queryScope = host.Services.CreateAsyncScope();
        var queryDb = queryScope.ServiceProvider.GetRequiredService<KnowledgeDbContext>();
        var service = new TrainingCurriculumService(
            queryDb,
            new KnowledgeUnitOfWork(queryDb),
            new InMemoryKnowledgeKernelTrustClient(),
            new InMemoryEtmfTrainingIngestClient(),
            clock);
        var caller = CreateCaller("tenant-alpha", ["ONCO-2026"], ["SITE-202"]);

        var currentArchive = (await service.ListArchivedDutyEndorsementsAsync(
                studyId: "ONCO-2026",
                siteId: "SITE-202",
                status: null,
                validAt: null,
                knownAt: null,
                caller,
                ct))
            .Should().BeOfType<Ok<List<ArchivedDutyEndorsementDto>>>().Which.Value!;

        currentArchive.Should().HaveCount(2);
        currentArchive.Should().ContainSingle(a =>
            a.Id == "know-del-1"
            && a.SignedOff
            && a.Status == "SIGNED_OFF"
            && a.PiSignatureHash == "sha256-know-pi-777"
            && a.PiApprovedAt == T1
            && a.BatchTransactionId == "batch-001");
        currentArchive.Should().ContainSingle(a => a.Id == "know-unperioded-2" && !a.SignedOff && a.Status == "PENDING");

        // Historical as_of at T0 + 1h (before PI sign-off at T1): know-del-1 was PENDING and unsigned.
        var preSignOffArchive = (await service.ListArchivedDutyEndorsementsAsync(
                studyId: "ONCO-2026",
                siteId: "SITE-202",
                status: null,
                validAt: T0.AddHours(1),
                knownAt: T0.AddHours(1),
                caller,
                ct))
            .Should().BeOfType<Ok<List<ArchivedDutyEndorsementDto>>>().Which.Value!;
        preSignOffArchive.Should().ContainSingle(a => a.Id == "know-del-1" && !a.SignedOff && a.Status == "PENDING" && a.PiSignatureHash == null);

        // Historical as_of at T1 + 1h (after PI sign-off at T1): know-del-1 is SIGNED_OFF with preserved signature hash.
        var postSignOffArchive = (await service.ListArchivedDutyEndorsementsAsync(
                studyId: "ONCO-2026",
                siteId: "SITE-202",
                status: null,
                validAt: T1.AddHours(1),
                knownAt: T1.AddHours(1),
                caller,
                ct))
            .Should().BeOfType<Ok<List<ArchivedDutyEndorsementDto>>>().Which.Value!;
        postSignOffArchive.Should().ContainSingle(a =>
            a.Id == "know-del-1"
            && a.SignedOff
            && a.Status == "SIGNED_OFF"
            && a.PiSignatureHash == "sha256-know-pi-777");
    }

    private static WebApplication BuildServiceHost<TContext>(string connectionString, string schema)
        where TContext : DbContext
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Configuration[$"ConnectionStrings:{CadenceDatabaseExtensions.DefaultConnectionName}"] = connectionString;
        builder.Configuration["Database:MigrateOnStartup"] = "false";
        builder.AddCadencePostgresDbContext<TContext>(schema);
        return builder.Build();
    }

    private static async Task MigrateBeforeAsync<TContext>(
        IServiceProvider services,
        string cutoverMigrationSuffix,
        CancellationToken ct)
        where TContext : DbContext
    {
        string preCutoverMigration;
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TContext>();
            var orderedMigrations = db.GetService<IMigrationsAssembly>()
                .Migrations.Keys
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
            int cutoverIndex = orderedMigrations.FindIndex(
                id => id.EndsWith(cutoverMigrationSuffix, StringComparison.Ordinal));
            cutoverIndex.Should().BeGreaterThan(0, $"migration ending with '{cutoverMigrationSuffix}' must have a predecessor");
            preCutoverMigration = orderedMigrations[cutoverIndex - 1];
        }

        await MigrateToAsync<TContext>(services, preCutoverMigration, ct);
    }

    private static async Task MigrateToAsync<TContext>(IServiceProvider services, string? targetMigration, CancellationToken ct)
        where TContext : DbContext
    {
        await using var scope = services.CreateAsyncScope();
        using var _ = scope.ServiceProvider.GetService<ITenantScope>()?.Suppress();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        string? connectionString = db.Database.GetConnectionString();
        if (!string.IsNullOrWhiteSpace(connectionString)
            && new NpgsqlConnectionStringBuilder(connectionString).SearchPath?.Split(',')[0].Trim() is { Length: > 0 } schema)
        {
            var dataSource = scope.ServiceProvider.GetRequiredKeyedService<NpgsqlDataSource>(typeof(TContext));
            await using var conn = await dataSource.OpenConnectionAsync(ct);
            await using var createSchema = new NpgsqlCommand($"CREATE SCHEMA IF NOT EXISTS \"{schema}\";", conn);
            await createSchema.ExecuteNonQueryAsync(ct);
        }

        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(targetMigration, ct);
    }

    private static DefaultHttpContext CreateCaller(string tenantCode, string[] studies, string[] sites)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers[GatewayHeaders.TenantId] = tenantCode;
        httpContext.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
        {
            UserId = "auditor-1",
            TenantId = tenantCode,
            Roles = [RoleNormalization.ROLE_CRA],
            RawRoles = [RoleNormalization.ROLE_CRA],
            AssignedStudies = studies,
            AssignedSites = sites,
        };
        return httpContext;
    }

    private static async Task SeedLegacyCtmsDelegationsAsync(string connectionString, CancellationToken ct)
    {
        // Tenant Alpha: greenlight gate mapping SITE-101 -> CARDIO-2026, 3-stage bitemporal ctms_delegations history,
        // PK-colliding doa_delegation_records with PI signature hash + periods, unperioded row, and soft-deleted row.
        await ExecuteForTenantAsync(
            connectionString,
            TenantAlphaId,
            $"""
            INSERT INTO "ctms"."ctms_site_greenlight_gates" (
                "Id", "StudyId", "SiteId", "SiteName", "CountryCode", "OverallStatus",
                "ReadinessPercentage", "FacetRegulatoryIrb", "FacetCtaBudget", "FacetEisfBaseline",
                "FacetDoaLog", "FacetStaffTraining", "FacetIpRelease", "IsOverridden",
                "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex", tenant_id
            ) VALUES (
                'gate-101', 'CARDIO-2026', 'SITE-101', 'Metro Cardiology', 'US', 'Pending',
                50, TRUE, TRUE, TRUE, FALSE, FALSE, FALSE, FALSE,
                '{T0:O}', 'sysadmin-1', 'Seed site scope for upgrade test', 1, '{TenantAlphaId}'
            );

            INSERT INTO "ctms"."ctms_delegations" (
                "Id", "StudyId", "SiteId", "StaffUserId", "TaskCodes", "StartDate", "EndDate",
                "IsActive", "SignedOff", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex", tenant_id
            ) VALUES (
                'del-1', 'CARDIO-2026', 'SITE-101', 'staff-crc-1', '["CONSENT_ADMIN","VITAL_SIGNS"]'::jsonb,
                '2026-10-01', '2026-10-20', FALSE, TRUE, '{T0:O}', 'pi-1', 'Revoked upon site transfer', 3, '{TenantAlphaId}'
            );

            INSERT INTO "ctms"."ctms_delegation_periods" (
                "Id", "DelegationId", "StudyCode", "SiteCode", "StaffUserId", "TaskCodes",
                "StartDate", "EndDate", "IsActive", "SignedOff", "CreatedBy", "ReasonForChange",
                valid_period, recorded_period, tenant_id, _version
            ) VALUES
            (
                'cp-1', 'del-1', 'CARDIO-2026', 'SITE-101', 'staff-crc-1', '["CONSENT_ADMIN","VITAL_SIGNS"]'::jsonb,
                '2026-10-01', NULL, TRUE, FALSE, 'crc-lead-1', 'Initial delegation',
                tstzrange('{T0:O}', NULL, '[)'), tstzrange('{T0:O}', '{T1:O}', '[)'), '{TenantAlphaId}', 1
            ),
            (
                'cp-2', 'del-1', 'CARDIO-2026', 'SITE-101', 'staff-crc-1', '["CONSENT_ADMIN","VITAL_SIGNS"]'::jsonb,
                '2026-10-01', NULL, TRUE, FALSE, 'crc-lead-1', 'Initial delegation prior to sign-off',
                tstzrange('{T0:O}', '{T1:O}', '[)'), tstzrange('{T1:O}', NULL, '[)'), '{TenantAlphaId}', 0
            ),
            (
                'cp-3', 'del-1', 'CARDIO-2026', 'SITE-101', 'staff-crc-1', '["CONSENT_ADMIN","VITAL_SIGNS"]'::jsonb,
                '2026-10-01', NULL, TRUE, TRUE, 'pi-1', 'PI electronic sign-off',
                tstzrange('{T1:O}', NULL, '[)'), tstzrange('{T1:O}', '{T2:O}', '[)'), '{TenantAlphaId}', 1
            ),
            (
                'cp-4', 'del-1', 'CARDIO-2026', 'SITE-101', 'staff-crc-1', '["CONSENT_ADMIN","VITAL_SIGNS"]'::jsonb,
                '2026-10-01', NULL, TRUE, TRUE, 'pi-1', 'Active signed-off slice prior to revocation',
                tstzrange('{T1:O}', '{T2:O}', '[)'), tstzrange('{T2:O}', NULL, '[)'), '{TenantAlphaId}', 0
            ),
            (
                'cp-5', 'del-1', 'CARDIO-2026', 'SITE-101', 'staff-crc-1', '["CONSENT_ADMIN","VITAL_SIGNS"]'::jsonb,
                '2026-10-01', '2026-10-20', FALSE, TRUE, 'pi-1', 'Revoked upon site transfer',
                tstzrange('{T2:O}', NULL, '[)'), tstzrange('{T2:O}', NULL, '[)'), '{TenantAlphaId}', 0
            );

            INSERT INTO "ctms"."doa_delegation_records" (
                "Id", "SiteId", "StaffUserId", "TaskCode", "StartDate", "EndDate",
                "Status", "PiSignatureHash", "PiApprovedAt", "IsActive", "IsDeleted",
                "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex", tenant_id
            ) VALUES
            (
                'del-1', 'SITE-101', 'staff-subinv-1', 'ECGs', '{T0:O}', NULL,
                'ACTIVE', 'sha256-pi-seal-001', '{T1:O}', TRUE, FALSE,
                '{T0:O}', 'pi-1', 'PI signed ECG duty', 2, '{TenantAlphaId}'
            ),
            (
                'doa-unperioded-1', 'SITE-101', 'staff-pharm-1', 'IP_DISPENSING', '{T0:O}', NULL,
                'PENDING_SIGNOFF', NULL, NULL, TRUE, FALSE,
                '{T0:O}', 'crc-lead-1', 'Pre-temporal row without explicit period slice', 1, '{TenantAlphaId}'
            ),
            (
                'doa-deleted-1', 'SITE-101', 'staff-old-1', 'LAB_PROCESSING', '{T0:O}', '{T1:O}',
                'REVOKED', NULL, NULL, FALSE, TRUE,
                '{T0:O}', 'pi-1', 'Soft-deleted legacy draft', 1, '{TenantAlphaId}'
            );

            INSERT INTO "ctms"."doa_delegation_periods" (
                "Id", "DelegationRecordId", "SiteCode", "StaffUserId", "TaskCode",
                "StartDate", "EndDate", "Status", "PiSignatureHash", "PiApprovedAt",
                "IsActive", "CreatedBy", "ReasonForChange", valid_period, recorded_period, tenant_id, _version
            ) VALUES
            (
                'dp-1', 'del-1', 'SITE-101', 'staff-subinv-1', 'ECGs',
                '{T0:O}', NULL, 'PENDING_SIGNOFF', NULL, NULL,
                TRUE, 'crc-lead-1', 'Draft ECG assignment',
                tstzrange('{T0:O}', '{T1:O}', '[)'), tstzrange('{T0:O}', NULL, '[)'), '{TenantAlphaId}', 0
            ),
            (
                'dp-2', 'del-1', 'SITE-101', 'staff-subinv-1', 'ECGs',
                '{T0:O}', NULL, 'ACTIVE', 'sha256-pi-seal-001', '{T1:O}',
                TRUE, 'pi-1', 'PI signed ECG assignment',
                tstzrange('{T1:O}', NULL, '[)'), tstzrange('{T1:O}', NULL, '[)'), '{TenantAlphaId}', 0
            );
            """,
            ct);

        await ExecuteForTenantAsync(
            connectionString,
            TenantBetaId,
            $"""
            INSERT INTO "ctms"."ctms_delegations" (
                "Id", "StudyId", "SiteId", "StaffUserId", "TaskCodes", "StartDate", "EndDate",
                "IsActive", "SignedOff", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex", tenant_id
            ) VALUES (
                'del-beta-1', 'NEURO-2026', 'SITE-999', 'staff-beta-1', '["LAB_DRAW"]'::jsonb,
                '2026-10-01', NULL, TRUE, TRUE, '{T0:O}', 'pi-beta', 'Beta tenant delegation', 1, '{TenantBetaId}'
            );

            INSERT INTO "ctms"."ctms_delegation_periods" (
                "Id", "DelegationId", "StudyCode", "SiteCode", "StaffUserId", "TaskCodes",
                "StartDate", "EndDate", "IsActive", "SignedOff", "CreatedBy", "ReasonForChange",
                valid_period, recorded_period, tenant_id, _version
            ) VALUES (
                'cp-beta-1', 'del-beta-1', 'NEURO-2026', 'SITE-999', 'staff-beta-1', '["LAB_DRAW"]'::jsonb,
                '2026-10-01', NULL, TRUE, TRUE, 'pi-beta', 'Beta tenant delegation',
                tstzrange('{T0:O}', NULL, '[)'), tstzrange('{T0:O}', NULL, '[)'), '{TenantBetaId}', 0
            );
            """,
            ct);
    }

    private static async Task SeedLegacyKnowledgeDelegationsAsync(string connectionString, CancellationToken ct)
    {
        await ExecuteForTenantAsync(
            connectionString,
            TenantAlphaId,
            $"""
            INSERT INTO "knowledge"."DelegationRecords" (
                "Id", "StudyId", "SiteId", "StaffUserId", "StaffName", "Role", "TaskCode", "Duties",
                "Status", "SignedOff", "PiSignatureHash", "PiApprovedAt", "BatchTransactionId",
                "CreatedAt", "CreatedBy", tenant_id, _version
            ) VALUES
            (
                'know-del-1', 'ONCO-2026', 'SITE-202', 'staff-rn-1', 'Alex Rivera, RN', 'research_nurse',
                'INFUSION_MON', 'Administer investigational infusion and record post-dose vitals',
                'SIGNED_OFF', TRUE, 'sha256-know-pi-777', '{T1:O}', 'batch-001',
                '{T0:O}', 'dm-lead-1', '{TenantAlphaId}', 2
            ),
            (
                'know-unperioded-2', 'ONCO-2026', 'SITE-202', 'staff-crc-2', 'Jordan Chen', 'clinical_research_coordinator',
                'ECRF_ENTRY', 'Transcribe source vitals into eCRF',
                'PENDING', FALSE, NULL, NULL, 'batch-001',
                '{T0:O}', 'dm-lead-1', '{TenantAlphaId}', 1
            );

            INSERT INTO "knowledge"."delegation_record_periods" (
                "Id", "DelegationRecordId", "StudyCode", "SiteCode", "StaffUserId", "StaffName",
                "Role", "TaskCode", "Duties", "Status", "SignedOff", "PiSignatureHash", "PiApprovedAt",
                "BatchTransactionId", "CreatedBy", "ReasonForChange", valid_period, recorded_period, tenant_id, _version
            ) VALUES
            (
                'kp-1', 'know-del-1', 'ONCO-2026', 'SITE-202', 'staff-rn-1', 'Alex Rivera, RN',
                'research_nurse', 'INFUSION_MON', 'Administer investigational infusion and record post-dose vitals',
                'PENDING', FALSE, NULL, NULL, 'batch-001', 'dm-lead-1', 'Initial batch delegation',
                tstzrange('{T0:O}', NULL, '[)'), tstzrange('{T0:O}', '{T1:O}', '[)'), '{TenantAlphaId}', 1
            ),
            (
                'kp-2', 'know-del-1', 'ONCO-2026', 'SITE-202', 'staff-rn-1', 'Alex Rivera, RN',
                'research_nurse', 'INFUSION_MON', 'Administer investigational infusion and record post-dose vitals',
                'PENDING', FALSE, NULL, NULL, 'batch-001', 'dm-lead-1', 'Pending window prior to PI approval',
                tstzrange('{T0:O}', '{T1:O}', '[)'), tstzrange('{T1:O}', NULL, '[)'), '{TenantAlphaId}', 0
            ),
            (
                'kp-3', 'know-del-1', 'ONCO-2026', 'SITE-202', 'staff-rn-1', 'Alex Rivera, RN',
                'research_nurse', 'INFUSION_MON', 'Administer investigational infusion and record post-dose vitals',
                'SIGNED_OFF', TRUE, 'sha256-know-pi-777', '{T1:O}', 'batch-001', 'pi-onco-1', 'PI Part 11 bulk sign-off',
                tstzrange('{T1:O}', NULL, '[)'), tstzrange('{T1:O}', NULL, '[)'), '{TenantAlphaId}', 0
            );
            """,
            ct);

        await ExecuteForTenantAsync(
            connectionString,
            TenantBetaId,
            $"""
            INSERT INTO "knowledge"."DelegationRecords" (
                "Id", "StudyId", "SiteId", "StaffUserId", "StaffName", "Role", "TaskCode", "Duties",
                "Status", "SignedOff", "PiSignatureHash", "PiApprovedAt", "BatchTransactionId",
                "CreatedAt", "CreatedBy", tenant_id, _version
            ) VALUES (
                'know-beta-1', 'DERM-2026', 'SITE-888', 'staff-beta-2', 'Sam Patel', 'sub_investigator',
                'LESION_SCORE', 'Perform PASI lesion scoring',
                'SIGNED_OFF', TRUE, 'sha256-beta-888', '{T1:O}', NULL,
                '{T0:O}', 'pi-beta', '{TenantBetaId}', 1
            );
            """,
            ct);
    }

    private static async Task InstallBackfillSabotageEventTriggerAsync(
        string adminConnectionString,
        string schema,
        string table,
        string skippedStaffUserId,
        string eventTriggerName,
        CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $$"""
            CREATE OR REPLACE FUNCTION public.{{eventTriggerName}}_row_fn() RETURNS trigger
            LANGUAGE plpgsql AS $row$
            BEGIN
                IF NEW."StaffUserId" = '{{skippedStaffUserId}}' THEN
                    RETURN NULL;
                END IF;
                RETURN NEW;
            END;
            $row$;

            CREATE OR REPLACE FUNCTION public.{{eventTriggerName}}_ddl_fn() RETURNS event_trigger
            LANGUAGE plpgsql SECURITY DEFINER AS $ddl$
            DECLARE
                obj record;
            BEGIN
                FOR obj IN SELECT * FROM pg_event_trigger_ddl_commands()
                LOOP
                    IF obj.object_identity = '{{schema}}.{{table}}'
                       OR obj.object_identity = '"{{schema}}"."{{table}}"'
                       OR obj.object_identity = '{{schema}}."{{table}}"' THEN
                        EXECUTE 'DROP TRIGGER IF EXISTS trg_sabotage_skip_row ON "{{schema}}"."{{table}}"';
                        EXECUTE 'CREATE TRIGGER trg_sabotage_skip_row BEFORE INSERT ON "{{schema}}"."{{table}}" FOR EACH ROW EXECUTE FUNCTION public.{{eventTriggerName}}_row_fn()';
                    END IF;
                END LOOP;
            END;
            $ddl$;

            DROP EVENT TRIGGER IF EXISTS {{eventTriggerName}};
            CREATE EVENT TRIGGER {{eventTriggerName}} ON ddl_command_end
                WHEN TAG IN ('CREATE TABLE')
                EXECUTE FUNCTION public.{{eventTriggerName}}_ddl_fn();
            """;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task DropSabotageEventTriggerAsync(
        string adminConnectionString,
        string schema,
        string eventTriggerName,
        CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            DROP EVENT TRIGGER IF EXISTS {eventTriggerName};
            DROP FUNCTION IF EXISTS public.{eventTriggerName}_ddl_fn();
            DROP FUNCTION IF EXISTS public.{eventTriggerName}_row_fn() CASCADE;
            """;
        _ = schema;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task ExecuteForTenantAsync(string connectionString, Guid tenantId, string sql, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var setCmd = new NpgsqlCommand($"SELECT set_config('cadence.tenant_id', '{tenantId}', true);", conn, tx))
        {
            await setCmd.ExecuteNonQueryAsync(ct);
        }

        await using (var cmd = new NpgsqlCommand(sql, conn, tx))
        {
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    private static async Task<bool> TableExistsAsync(string connectionString, string schema, string table, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = @s AND table_name = @t);",
            conn);
        cmd.Parameters.AddWithValue("s", schema);
        cmd.Parameters.AddWithValue("t", table);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static async Task<long> CountTenantRowsAsync(string connectionString, string schema, string table, Guid tenantId, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var setCmd = new NpgsqlCommand($"SELECT set_config('cadence.tenant_id', '{tenantId}', true);", conn, tx))
        {
            await setCmd.ExecuteNonQueryAsync(ct);
        }

        await using var countCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM \"{schema}\".\"{table}\";", conn, tx);
        long count = (long)(await countCmd.ExecuteScalarAsync(ct))!;
        await tx.CommitAsync(ct);
        return count;
    }

    private static async Task AssertSqlStateForTenantCommandAsync(
        string connectionString,
        Guid tenantId,
        string sql,
        string expectedSqlState,
        CancellationToken ct)
    {
        Func<Task> act = () => ExecuteForTenantAsync(connectionString, tenantId, sql, ct);
        var ex = await act.Should().ThrowAsync<PostgresException>();
        ex.Which.SqlState.Should().Be(expectedSqlState);
    }
}
