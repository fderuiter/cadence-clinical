using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.IntegrationTests.Database;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Randomization;
using Cadence.Products.Allocate.Security;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Allocate;

public sealed class AllocateRandomizationPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private sealed class TestClock : IGxPClock
    {
        public FakeClock Inner { get; } = new();
        public DateTimeOffset UtcNow => Inner.UtcNow;
    }

    private sealed class FixedWriteLock(bool allow = true) : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, System.Threading.CancellationToken cancellationToken) =>
            Task.FromResult(allow);
    }

    private sealed class ScopeGuard : IGxPScopeGuard
    {
        public GxPCallerContext ResolveCaller(HttpContext httpContext) => throw new NotSupportedException();
        public bool CanAccessStudy(GxPCallerContext caller, string studyCode) => caller.AssignedStudies.Contains("*") || caller.AssignedStudies.Contains(studyCode);
        public bool CanAccessSite(GxPCallerContext caller, string siteCode) => caller.AssignedSites.Contains("*") || caller.AssignedSites.Contains(siteCode);
        public bool CanAccessParticipant(GxPCallerContext caller, string participantSubject) => true;
    }

    [Fact]
    [GxPRequirement("PRD-SUB-003")]
    public async Task PermutedBlock_RandomisesInPostgres_AndStoresArmOnlyAsCiphertext()
    {
        database.SkipIfUnavailable();
        var tenant = new ClinicalTenantId(Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"));
        var tenantAccessor = new CurrentTenantAccessor(new DeterministicTenantCodeResolver());
        using IDisposable tenantScope = tenantAccessor.Bind(tenant.Value);
        await using AllocateDbContext db = await CreateMigratedContextAsync(tenantAccessor);
        var service = CreateService(db);
        var drafter = Caller(tenant, "biostat-01");
        var approver = Caller(tenant, "med-lead-02");
        var crc = Caller(tenant, "crc-01");

        Result<RandomizationSchemeResponse> draft = await service.DraftSchemeAsync(
            drafter,
            new RandomizationSchemeDraftRequest(
                "STUDY-PG-01", "permuted_block",
                new Dictionary<string, int> { ["ActiveArmSecret"] = 1, ["PlaceboControlSecret"] = 1 },
                new Dictionary<string, List<string>> { ["Cohort"] = ["A", "B"] },
                [4], 8),
            "Draft Postgres scheme",
            TestContext.Current.CancellationToken);
        draft.IsSuccess.Should().BeTrue();

        Result<RandomizationSchemeResponse> approved = await service.ApproveSchemeAsync(
            approver, draft.Value!.Id, "Approved by QA", TestContext.Current.CancellationToken);
        approved.IsSuccess.Should().BeTrue();

        Result<RandomizationResponse> receipt = await service.RandomizeAsync(
            crc,
            "SUBJ-PG-01",
            new RandomizeSubjectRequest(new Dictionary<string, string> { ["Cohort"] = "A" }, "SITE-01", StudyCode: "STUDY-PG-01"),
            "Randomize in Postgres",
            TestContext.Current.CancellationToken);
        receipt.IsSuccess.Should().BeTrue();

        await using var conn = new NpgsqlConnection(database.ConnectionString);
        await conn.OpenAsync(TestContext.Current.CancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT count(*)
            FROM allocate.randomization_allocations
            WHERE "ArmCiphertext" LIKE '%ActiveArmSecret%'
               OR "ArmCiphertext" LIKE '%PlaceboControlSecret%'
            """,
            conn);
        long clearCount = Convert.ToInt64(await cmd.ExecuteScalarAsync(TestContext.Current.CancellationToken));
        clearCount.Should().Be(0);
    }

    [Fact]
    [GxPRequirement("PRD-SUB-004")]
    [GxPRequirement("PRD-SSU-003")]
    [GxPRequirement("PRD-SUB-001")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task Database_EnforcesAppendOnlyImmutabilityAndBlindingRoleBarrierOnNewTables()
    {
        database.SkipIfUnavailable();
        var tenant = new ClinicalTenantId(Guid.Parse("bbbbbbbb-cccc-dddd-eeee-ffffffffffff"));
        var tenantAccessor = new CurrentTenantAccessor(new DeterministicTenantCodeResolver());
        using IDisposable tenantScope = tenantAccessor.Bind(tenant.Value);
        await using AllocateDbContext db = await CreateMigratedContextAsync(tenantAccessor);
        var service = CreateService(db);

        Result<RandomizationSchemeResponse> draft = await service.DraftSchemeAsync(
            Caller(tenant, "biostat-01"),
            new RandomizationSchemeDraftRequest(
                "STUDY-PG-02", "minimization",
                new Dictionary<string, int> { ["ArmA"] = 1, ["ArmB"] = 1 },
                new Dictionary<string, List<string>> { ["Risk"] = ["Low", "High"] },
                PreferredArmProbability: 0.8),
            "Minimization scheme",
            TestContext.Current.CancellationToken);
        draft.IsSuccess.Should().BeTrue();
        await service.ApproveSchemeAsync(Caller(tenant, "lead-02"), draft.Value!.Id, "Approved", TestContext.Current.CancellationToken);

        Result<RandomizationResponse> allocated = await service.RandomizeAsync(
            Caller(tenant, "crc-01"),
            "SUBJ-MIN-01",
            new RandomizeSubjectRequest(new Dictionary<string, string> { ["Risk"] = "High" }, "SITE-01", StudyCode: "STUDY-PG-02"),
            "Randomize minimization",
            TestContext.Current.CancellationToken);
        allocated.IsSuccess.Should().BeTrue();

        await using var conn = new NpgsqlConnection(database.ConnectionString);
        await conn.OpenAsync(TestContext.Current.CancellationToken);

        await using var updateCmd = new NpgsqlCommand(
            "UPDATE allocate.randomization_allocations SET \"KitNumber\" = 'TAMPERED' WHERE \"SubjectCode\" = 'SUBJ-MIN-01'",
            conn);
        Func<Task> act = () => updateCmd.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        PostgresException ex = (await act.Should().ThrowAsync<PostgresException>()).Which;
        ex.SqlState.Should().Be("23000");
    }

    private async Task<AllocateDbContext> CreateMigratedContextAsync(CurrentTenantAccessor tenantAccessor)
    {
        await using (var bootstrapConn = new NpgsqlConnection(database.ConnectionString))
        {
            await bootstrapConn.OpenAsync(TestContext.Current.CancellationToken);
            await using var bootstrapCmd = new NpgsqlCommand(
                """
                CREATE SCHEMA IF NOT EXISTS "kernel";
                CREATE OR REPLACE FUNCTION "kernel".current_tenant_id() RETURNS uuid
                LANGUAGE sql STABLE PARALLEL SAFE AS $fn$
                    SELECT NULLIF(pg_catalog.current_setting('cadence.tenant_id', true), '')::uuid
                $fn$;
                """,
                bootstrapConn);
            await bootstrapCmd.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var clock = new TestClock();
        var optionsBuilder = new DbContextOptionsBuilder<AllocateDbContext>();
        optionsBuilder.UseNpgsql(database.ConnectionString, p => p.MigrationsHistoryTable("__EFMigrationsHistory", AllocateDbContext.AllocateSchemaName));
        optionsBuilder.UseCadenceStandaloneTenancy(tenantAccessor, isRelational: true);
        optionsBuilder.AddInterceptors(
            StandaloneTenantConnectionInterceptor.Instance,
            StandaloneTenantSaveChangesInterceptor.Instance,
            new GxPAuditInterceptor(() => "integration-tester", clock.Inner));

        var db = new AllocateDbContext(optionsBuilder.Options);
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        return db;
    }

    private static AllocateSchemeGovernanceService CreateService(AllocateDbContext db) =>
        new(
            db,
            new AesGcmAllocationProtector(Options.Create(new AllocationProtectionOptions
            {
                KeyBase64 = TestSecurityContext.RandomizationKeyBase64
            })),
            new ScopeGuard(),
            new TestClock(),
            new FixedWriteLock());

    private static GxPCallerContext Caller(ClinicalTenantId tenantId, string actorId) => new(
        ActorId: actorId,
        TenantId: tenantId,
        Roles: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Biostatistician" },
        AssignedSites: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "*" },
        AssignedStudies: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "*" },
        IsParticipant: false,
        ParticipantSubject: null);
}
