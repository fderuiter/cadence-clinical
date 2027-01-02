using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Application.Execution;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Migrations;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Proves the pre-upgrade data migration <see cref="BackfillActiveStudySitesWithEnrollments"/> on PostgreSQL 18
/// under forced Row-Level Security (<c>ADR-2250</c>):
/// <list type="bullet">
/// <item><description>Legacy <c>Selected</c> study sites that already hold enrollments are backfilled to <c>Active</c>
/// with an audited <c>reason_for_change</c> and incremented <c>version_index</c>, unblocking <see cref="RecordObservation"/>.</description></item>
/// <item><description><c>Selected</c> study sites without enrollments stay <c>Selected</c>.</description></item>
/// <item><description>Explicitly deactivated (<c>Suspended</c>) study sites with enrollments stay <c>Suspended</c> and remain blocked.</description></item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelSiteActivationBackfillMigrationPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>
{
    private const string PreUpgradeMigrationId = "20261230204947_AddExportSignatureSidecars"; // pragma: allowlist secret

    [Fact(DisplayName = "BackfillMigration_ActivatesSelectedSitesWithEnrollments_AndUnblocksObservationCapture")]
    [GxPRequirement("PRD-SSU-003")]
    [KernelRule("K-TRUTH-1")]
    public async Task BackfillMigrationActivatesSelectedSitesWithEnrollmentsAndUnblocksObservationCapture()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string suffix = Guid.NewGuid().ToString("N")[..12];
        string scratchDbName = $"cadence_site_backfill_{suffix}";
        string appRole = $"cadence_backfill_app_{suffix}";
        string appPassword = $"P{Guid.NewGuid():N}!"; // pragma: allowlist secret

        await using (var adminConn = new NpgsqlConnection(fixture.AdminConnectionString))
        {
            await adminConn.OpenAsync(ct);
            await ExecuteNonQueryAsync(adminConn, $"CREATE DATABASE \"{scratchDbName}\";", ct);
            await ExecuteNonQueryAsync(
                adminConn,
                $"CREATE ROLE \"{appRole}\" LOGIN PASSWORD '{appPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;",
                ct);
        }

        try
        {
            var scratchAdminConn = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString) { Database = scratchDbName }.ConnectionString;
            var scratchAppConn = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString)
            {
                Database = scratchDbName,
                Username = appRole,
                Password = appPassword,
            }.ConnectionString;

            // 1. Migrate scratch DB to the migration immediately preceding BackfillActiveStudySitesWithEnrollments.
            await using (var preDb = CreateAdminContext(scratchAdminConn))
            {
                IMigrator migrator = preDb.Database.GetService<IMigrator>();
                await migrator.MigrateAsync(PreUpgradeMigrationId, ct);
            }

            await using (var grantConn = new NpgsqlConnection(scratchAdminConn))
            {
                await grantConn.OpenAsync(ct);
                await ExecuteNonQueryAsync(grantConn, KernelDatabase.GrantAppRoleSql(appRole), ct);
            }

            // 2. Seed pre-upgrade data under tenant RLS:
            //    - Site A: Selected + existing enrollment (should be backfilled to Active)
            //    - Site B: Selected + no enrollment (must stay Selected)
            //    - Site C: Suspended + existing enrollment (must stay Suspended)
            var tenantId = TenantId.New();
            var sponsorId = OrganizationId.New();
            var studyId = StudyId.New();
            var siteA = SiteId.New();
            var siteB = SiteId.New();
            var siteC = SiteId.New();
            var studySiteA = StudySiteId.New();
            var studySiteB = StudySiteId.New();
            var studySiteC = StudySiteId.New();
            var participantA = ParticipantId.New();
            var participantC = ParticipantId.New();
            var enrollmentA = EnrollmentId.New();
            var enrollmentC = EnrollmentId.New();
            var clock = new FakeClock();
            DateTimeOffset seededAt = clock.UtcNow.AddDays(-1);

            await SeedPreUpgradeStateAsync(
                scratchAdminConn,
                tenantId,
                sponsorId,
                studyId,
                siteA,
                siteB,
                siteC,
                studySiteA,
                studySiteB,
                studySiteC,
                participantA,
                participantC,
                enrollmentA,
                enrollmentC,
                seededAt,
                ct);

            await using ServiceProvider sp = BuildKernelPipeline(scratchAppConn, clock);

            // 3. Before running the backfill migration, RecordObservation on Site A is refused with 409 StudySiteNotActive.
            using (IServiceScope beforeScope = sp.CreateScope())
            {
                IKernelCommandSender sender = beforeScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
                CommandResult<ObservationState> beforeRefused = await sender.SendAsync(
                    BuildRecordObservation(tenantId, enrollmentA, clock.UtcNow.AddMinutes(-5)),
                    cancellationToken: ct);
                beforeRefused.IsSuccess.Should().BeFalse();
                beforeRefused.Error!.Code.Should().Be(ExecutionErrors.StudySiteNotActive.Code);
                beforeRefused.Error.HttpStatus.Should().Be(409);
            }

            // 4. Apply the latest migrations (including BackfillActiveStudySitesWithEnrollments).
            await using (var postDb = CreateAdminContext(scratchAdminConn))
            {
                await postDb.Database.MigrateAsync(ct);
                postDb.Database.HasPendingModelChanges().Should().BeFalse();
            }

            // 5. Verify study_sites statuses, version indices, and audited reason_for_change under tenant RLS.
            using (IServiceScope verifyScope = sp.CreateScope())
            {
                KernelTenantDbContextFactory tenantFactory = verifyScope.ServiceProvider.GetRequiredService<KernelTenantDbContextFactory>();
                await using KernelDbContext verifyDb = tenantFactory.Create(tenantId);
                Dictionary<StudySiteId, StudySite> sites = await verifyDb.StudySites
                    .AsNoTracking()
                    .ToDictionaryAsync(s => s.Id, ct);

                sites[studySiteA].Status.Should().Be(ActivateStudySiteHandler.ActiveStatus);
                sites[studySiteA].VersionIndex.Should().Be(2);
                sites[studySiteA].ReasonForChange.Should().Be(BackfillActiveStudySitesWithEnrollments.BackfillReason);

                sites[studySiteB].Status.Should().Be("Selected");
                sites[studySiteB].VersionIndex.Should().Be(1);

                sites[studySiteC].Status.Should().Be("Suspended");
                sites[studySiteC].VersionIndex.Should().Be(1);
            }

            // 6. After migration: RecordObservation succeeds on backfilled Site A, while Suspended Site C remains refused.
            using (IServiceScope afterScope = sp.CreateScope())
            {
                IKernelCommandSender sender = afterScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
                CommandResult<ObservationState> afterAllowed = await sender.SendAsync(
                    BuildRecordObservation(tenantId, enrollmentA, clock.UtcNow.AddMinutes(-2)),
                    cancellationToken: ct);
                afterAllowed.IsSuccess.Should().BeTrue(
                    "backfilling pre-upgrade Selected study sites with enrollments must unblock observation capture");
                afterAllowed.Value!.EnrollmentId.Should().Be(enrollmentA);

                CommandResult<ObservationState> suspendedRefused = await sender.SendAsync(
                    BuildRecordObservation(tenantId, enrollmentC, clock.UtcNow.AddMinutes(-1)),
                    cancellationToken: ct);
                suspendedRefused.IsSuccess.Should().BeFalse();
                suspendedRefused.Error!.Code.Should().Be(ExecutionErrors.StudySiteNotActive.Code);
                suspendedRefused.Error.HttpStatus.Should().Be(409);
            }
        }
        finally
        {
            await using var cleanupConn = new NpgsqlConnection(fixture.AdminConnectionString);
            await cleanupConn.OpenAsync(ct);
            await ExecuteNonQueryAsync(
                cleanupConn,
                $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{scratchDbName}' AND pid <> pg_backend_pid();",
                ct);
            await ExecuteNonQueryAsync(cleanupConn, $"DROP DATABASE IF EXISTS \"{scratchDbName}\";", ct);
            await ExecuteNonQueryAsync(cleanupConn, $"DROP ROLE IF EXISTS \"{appRole}\";", ct);
        }
    }

    private static async Task SeedPreUpgradeStateAsync(
        string adminConnectionString,
        TenantId tenantId,
        OrganizationId sponsorId,
        StudyId studyId,
        SiteId siteA,
        SiteId siteB,
        SiteId siteC,
        StudySiteId studySiteA,
        StudySiteId studySiteB,
        StudySiteId studySiteC,
        ParticipantId participantA,
        ParticipantId participantC,
        EnrollmentId enrollmentA,
        EnrollmentId enrollmentC,
        DateTimeOffset seededAt,
        CancellationToken ct)
    {
        await using var db = CreateAdminContext(adminConnectionString);
        using var writes = db.PermitPipelineWrites();
        var tenant = new Tenant(tenantId, $"MIG-{tenantId.Value:N}"[..14], "Backfill Migration Tenant", KernelPostgresFixture.ActorId, "Seed");
        var sponsor = new Organization(sponsorId, tenantId, "SPONSOR", "Backfill Sponsor", OrganizationKind.Sponsor, KernelPostgresFixture.ActorId, "Seed");
        var study = new Study(studyId, tenantId, sponsorId, "MIG-STUDY-01", "Legacy Study", "Phase III", KernelPostgresFixture.ActorId, "Seed");
        var sA = new Site(siteA, tenantId, sponsorId, "MIG-SITE-A", "Legacy Site A", "US", KernelPostgresFixture.ActorId, "Seed");
        var sB = new Site(siteB, tenantId, sponsorId, "MIG-SITE-B", "Legacy Site B", "US", KernelPostgresFixture.ActorId, "Seed");
        var sC = new Site(siteC, tenantId, sponsorId, "MIG-SITE-C", "Legacy Site C", "US", KernelPostgresFixture.ActorId, "Seed");
        var ssA = new StudySite(studySiteA, tenantId, studyId, siteA, "Selected", KernelPostgresFixture.ActorId, "Pre-upgrade selected site with enrollment");
        var ssB = new StudySite(studySiteB, tenantId, studyId, siteB, "Selected", KernelPostgresFixture.ActorId, "Pre-upgrade selected site without enrollment");
        var ssC = new StudySite(studySiteC, tenantId, studyId, siteC, "Suspended", KernelPostgresFixture.ActorId, "Pre-upgrade suspended site with enrollment");
        var pA = Participant.Register(participantA, tenantId);
        pA.CreatedBy = KernelPostgresFixture.ActorId;
        pA.ReasonForChange = "Seed";
        var pC = Participant.Register(participantC, tenantId);
        pC.CreatedBy = KernelPostgresFixture.ActorId;
        pC.ReasonForChange = "Seed";

        Enrollment eA = Enrollment.Screen(enrollmentA, tenantId, participantA, studyId, studySiteA, SubjectCode.From("MIG-001"), seededAt, seededAt).Value!;
        eA.CreatedBy = KernelPostgresFixture.ActorId;
        eA.ReasonForChange = "Seed";

        Enrollment eC = Enrollment.Screen(enrollmentC, tenantId, participantC, studyId, studySiteC, SubjectCode.From("MIG-002"), seededAt, seededAt).Value!;
        eC.CreatedBy = KernelPostgresFixture.ActorId;
        eC.ReasonForChange = "Seed";

        db.AddRange(tenant, sponsor, study, sA, sB, sC, ssA, ssB, ssC, pA, pC, eA, eC);
        await db.SaveChangesAsync(ct);
    }

    private static RecordObservation BuildRecordObservation(
        TenantId tenantId,
        EnrollmentId enrollmentId,
        DateTimeOffset observedAt) =>
        new(
            tenantId,
            ObservationId.New(),
            enrollmentId,
            KernelObservationScenario.SystolicBloodPressure,
            KernelObservationScenario.Mmhg(122),
            observedAt,
            KernelProtocolScenario.Key(),
            "Post-upgrade observation capture");

    private static KernelDbContext CreateAdminContext(string connectionString)
    {
        var opts = new DbContextOptionsBuilder<KernelDbContext>();
        KernelDatabase.UseKernelNpgsql(opts, connectionString);
        return new KernelDbContext(opts.Options);
    }

    private static ServiceProvider BuildKernelPipeline(string appConnectionString, IClock clock)
    {
        var actor = new TestCurrentActor { Actor = Actor.Person(KernelPostgresFixture.ActorId) };
        var services = new ServiceCollection()
            .AddSingleton<IClock>(clock)
            .AddSingleton<ICurrentActor>(actor)
            .AddSingleton<IAuthorizer>(new TestAuthorizer())
            .AddSingleton<INodeVisibility>(new TestNodeVisibility())
            .AddSingleton<IKernelEventPublisher>(new TestEventPublisher())
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddKernelPersistence(appConnectionString)
            .AddKernelScopeGraph()
            .AddKernelCommandPipeline();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false });
    }

    private static async Task ExecuteNonQueryAsync(NpgsqlConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
