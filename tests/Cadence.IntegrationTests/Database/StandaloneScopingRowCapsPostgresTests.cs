using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Ctms.Domain;
using Cadence.Apps.Ctms.Infrastructure.Persistence;
using Cadence.Core.GxP.Identity;
using Cadence.Database;
using Cadence.Database.Concurrency;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Time;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Subjects;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Database;

/// <summary>
/// Verifies against real PostgreSQL 18 (<c>cadence_app</c>, <c>NOSUPERUSER NOBYPASSRLS</c>) that <see cref="BeaconDbContext"/>
/// participant caps (including siteless subjects) and <see cref="CtmsDbContext"/>
/// distinct site caps serialize concurrent writes per tenant via <c>pg_advisory_xact_lock</c>, and that modifying
/// pre-existing out-of-scope entities fails closed even when <c>CountryCode</c> is unmodified.
/// </summary>
[Trait("Category", "Integration")]
public sealed class StandaloneScopingRowCapsPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    [GxPRequirement("PRD-SYS-192")]
    public async Task ConcurrentSitelessSubjectEnrollments_SerializeUnderPgAdvisoryXactLock_AndEnforcePerTenantParticipantCap()
    {
        database.SkipIfUnavailable();

        await MigrateAndGrantSchemaAsync<BeaconDbContext>(database, BeaconDbContext.BeaconSchemaName, Ct);

        string appConnString = BuildCadenceAppConnectionString(database.AdminDatabaseConnectionString!);
        string beaconConnString = CadenceDatabaseExtensions.WithModuleSchema(appConnString, BeaconDbContext.BeaconSchemaName);
        await using var resolver = new PostgresTenantCodeResolver(appConnString);
        await using var dataSource = NpgsqlDataSource.Create(beaconConnString);

        Guid alphaTenantId = (await resolver.ResolveTenantIdAsync("tenant-alpha", Ct))!.Value;
        Guid betaTenantId = (await resolver.ResolveTenantIdAsync("tenant-beta", Ct))!.Value;
        var scoping = new TenantScopingCaps("Phase I", 12, ["US"], SiteCount: 1, ParticipantCount: 1, ActiveStudyCount: 1);

        var accessor = new CurrentTenantAccessor(resolver, httpContextAccessor: null);
        var auditInterceptor = new GxPAuditInterceptor(() => "svc:scoping-postgres-test", SystemClock.Instance);

        DbContextOptions<BeaconDbContext> BuildBeaconOptions()
        {
            var builder = new DbContextOptionsBuilder<BeaconDbContext>();
            builder
                .UseNpgsql(dataSource, npgsql => npgsql.EnableRetryOnFailure())
                .UseCadenceStandaloneTenancy(accessor, isRelational: true)
                .AddInterceptors(
                    StandaloneTenantConnectionInterceptor.Instance,
                    auditInterceptor,
                    StandaloneTenantSaveChangesInterceptor.Instance,
                    StandaloneConcurrencyTokenInterceptor.Instance);
            return builder.Options;
        }

        // Fire 8 concurrent siteless subject enrollments in tenant-alpha under ParticipantCount = 1,
        // plus a concurrent siteless enrollment in tenant-beta to prove advisory locks are tenant-scoped.
        using var startGate = new ManualResetEventSlim(false);
        int readyWorkers = 0;
        const int alphaConcurrency = 8;

        Task<Exception?> SpawnEnrollmentTask(Guid tenantId, string subjectCode, int enrollmentIndex) =>
            Task.Run(async () =>
            {
                if (Interlocked.Increment(ref readyWorkers) == alphaConcurrency + 1)
                {
                    startGate.Set();
                }
                else
                {
                    startGate.Wait(TimeSpan.FromSeconds(5), Ct);
                }

                using var tenantBinding = accessor.Bind(tenantId);
                using var scopingBinding = accessor.BindScoping(scoping);
                await using var db = new BeaconDbContext(BuildBeaconOptions());

                return await db.Database.CreateExecutionStrategy().ExecuteAsync<Exception?>(async () =>
                {
                    await using var tx = await db.Database.BeginTransactionAsync(Ct);

                    var subject = ClinicalSubject.Create(
                        new ClinicalTenantId(tenantId),
                        new BeaconSubjectCode(subjectCode),
                        new BeaconStudyCode("STUDY-PG-CAP"),
                        siteCode: null,
                        enrollmentIndex: enrollmentIndex,
                        encryptedDemographics: null,
                        stratFactors: null);
                    subject.CreatedAt = SystemClock.Instance.UtcNow.UtcDateTime;
                    subject.CreatedBy = "svc:scoping-postgres-test";
                    subject.ReasonForChange = "Concurrent siteless participant cap test";

                    db.ClinicalSubjects.Add(subject);
                    try
                    {
                        await db.SaveChangesAsync(Ct);
                        await tx.CommitAsync(Ct);
                        return null;
                    }
                    catch (Exception ex)
                    {
                        await tx.RollbackAsync(Ct);
                        return ex;
                    }
                });
            }, Ct);

        var alphaTasks = Enumerable.Range(1, alphaConcurrency)
            .Select(i => SpawnEnrollmentTask(alphaTenantId, $"SUBJ-PG-A{i:D3}", i))
            .ToArray();
        var betaTask = SpawnEnrollmentTask(betaTenantId, "SUBJ-PG-B001", 1);

        Exception?[] alphaOutcomes = await Task.WhenAll(alphaTasks);
        Exception? betaOutcome = await betaTask;

        betaOutcome.Should().BeNull("tenant-beta has its own independent ParticipantCount=1 quota and advisory lock");
        alphaOutcomes.Count(ex => ex is null).Should().Be(1, "exactly one concurrent racer in tenant-alpha may commit under ParticipantCount=1");
        var alphaFailures = alphaOutcomes.Where(ex => ex is not null).ToList();
        alphaFailures.Should().HaveCount(alphaConcurrency - 1);
        foreach (Exception? failure in alphaFailures)
        {
            failure.Should().BeOfType<InvalidOperationException>()
                .Which.Message.Should().StartWith(CommercialErrors.ScopingCapExceeded.Code + ":");
        }

        // Confirm persisted row counts in PostgreSQL under RLS for both tenants.
        using (accessor.Bind(alphaTenantId))
        {
            await using var verifyAlpha = new BeaconDbContext(BuildBeaconOptions());
            int alphaCount = await verifyAlpha.ClinicalSubjects.CountAsync(Ct);
            alphaCount.Should().Be(1);
        }

        using (accessor.Bind(betaTenantId))
        {
            await using var verifyBeta = new BeaconDbContext(BuildBeaconOptions());
            int betaCount = await verifyBeta.ClinicalSubjects.CountAsync(Ct);
            betaCount.Should().Be(1);
        }
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    [GxPRequirement("PRD-SYS-192")]
    public async Task ConcurrentCtmsSiteCreations_SerializeUnderPgAdvisoryXactLock_AndUnmodifiedOutOfScopeGateFailsClosed()
    {
        database.SkipIfUnavailable();

        await MigrateAndGrantSchemaAsync<CtmsDbContext>(database, "ctms", Ct);

        string appConnString = BuildCadenceAppConnectionString(database.AdminDatabaseConnectionString!);
        string ctmsConnString = CadenceDatabaseExtensions.WithModuleSchema(appConnString, "ctms");
        await using var resolver = new PostgresTenantCodeResolver(appConnString);
        await using var dataSource = NpgsqlDataSource.Create(ctmsConnString);

        Guid alphaTenantId = (await resolver.ResolveTenantIdAsync("tenant-alpha", Ct))!.Value;
        var scoping = new TenantScopingCaps("Phase I", 12, ["US"], SiteCount: 1, ParticipantCount: 1, ActiveStudyCount: 1);
        var now = SystemClock.Instance.UtcNow;

        var accessor = new CurrentTenantAccessor(resolver, httpContextAccessor: null);
        var auditInterceptor = new GxPAuditInterceptor(() => "svc:scoping-postgres-test", SystemClock.Instance);

        DbContextOptions<CtmsDbContext> BuildCtmsOptions()
        {
            var builder = new DbContextOptionsBuilder<CtmsDbContext>();
            builder
                .UseNpgsql(dataSource, npgsql => npgsql.EnableRetryOnFailure())
                .UseCadenceStandaloneTenancy(accessor, isRelational: true)
                .AddInterceptors(
                    StandaloneTenantConnectionInterceptor.Instance,
                    auditInterceptor,
                    StandaloneTenantSaveChangesInterceptor.Instance,
                    StandaloneConcurrencyTokenInterceptor.Instance);
            return builder.Options;
        }

        // 1. Fire 8 concurrent CTMS milestone creations for distinct SiteId values under SiteCount = 1.
        using var startGate = new ManualResetEventSlim(false);
        int readyWorkers = 0;
        const int siteConcurrency = 8;

        var siteTasks = Enumerable.Range(1, siteConcurrency)
            .Select(i => Task.Run(async () =>
            {
                if (Interlocked.Increment(ref readyWorkers) == siteConcurrency)
                {
                    startGate.Set();
                }
                else
                {
                    startGate.Wait(TimeSpan.FromSeconds(5), Ct);
                }

                using var tenantBinding = accessor.Bind(alphaTenantId);
                using var scopingBinding = accessor.BindScoping(scoping);
                await using var db = new CtmsDbContext(BuildCtmsOptions());

                string siteCode = $"SITE-PG-CAP-{i:D2}";
                db.CtmsSiteMilestones.Add(new CtmsSiteMilestone($"ms-pg-{i:D2}", CtmsSiteMilestoneStatus.Planned)
                {
                    SiteId = siteCode,
                    StudyId = "STUDY-PG-CTMS",
                    MilestoneType = "IRB_APPROVAL",
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = "svc:scoping-postgres-test",
                    ReasonForChange = "Concurrent distinct site cap test",
                    VersionIndex = 1,
                });

                try
                {
                    await db.SaveChangesAsync(Ct);
                    return (Site: siteCode, Error: (Exception?)null);
                }
                catch (Exception ex)
                {
                    return (Site: siteCode, Error: (Exception?)ex);
                }
            }, Ct))
            .ToArray();

        var siteOutcomes = await Task.WhenAll(siteTasks);
        var winners = siteOutcomes.Where(o => o.Error is null).ToList();
        winners.Should().ContainSingle("exactly one distinct site may commit under SiteCount=1");
        string winningSite = winners[0].Site;

        foreach (var loser in siteOutcomes.Where(o => o.Error is not null))
        {
            loser.Error.Should().BeOfType<InvalidOperationException>()
                .Which.Message.Should().StartWith(CommercialErrors.ScopingCapExceeded.Code + ":");
        }

        // Adding a second milestone and a DOA task endorsement (KernelSiteCode + TenantId) on the SAME winning site succeed,
        // while a DOA task endorsement on a second distinct site fails closed.
        using (accessor.Bind(alphaTenantId))
        using (accessor.BindScoping(scoping))
        {
            await using var sameSiteDb = new CtmsDbContext(BuildCtmsOptions());
            sameSiteDb.CtmsSiteMilestones.Add(new CtmsSiteMilestone("ms-pg-followup", CtmsSiteMilestoneStatus.Planned)
            {
                SiteId = winningSite,
                StudyId = "STUDY-PG-CTMS",
                MilestoneType = "SITE_INITIATED",
                CreatedAt = now.UtcDateTime,
                CreatedBy = "svc:scoping-postgres-test",
                ReasonForChange = "Follow-up milestone on already-admitted site",
                VersionIndex = 1,
            });
            sameSiteDb.CtmsDoaTaskEndorsements.Add(new CtmsDoaTaskEndorsement("doa-pg-same-site")
            {
                StudyId = "STUDY-PG-CTMS",
                SiteId = winningSite,
                StaffUserId = "staff-pg-01",
                TaskCodes = "[\"EC_INFORMED_CONSENT\"]",
                StartDate = "2026-01-15",
                CreatedAt = now.UtcDateTime,
                CreatedBy = "svc:scoping-postgres-test",
                ReasonForChange = "DOA endorsement on already-admitted site",
                VersionIndex = 1,
            });
            await sameSiteDb.SaveChangesAsync(Ct);

            await using var overCapDoaDb = new CtmsDbContext(BuildCtmsOptions());
            overCapDoaDb.CtmsDoaTaskEndorsements.Add(new CtmsDoaTaskEndorsement("doa-pg-over-cap")
            {
                StudyId = "STUDY-PG-CTMS",
                SiteId = "SITE-PG-DOA-OVERCAP",
                StaffUserId = "staff-pg-02",
                TaskCodes = "[\"EC_INFORMED_CONSENT\"]",
                StartDate = "2026-01-15",
                CreatedAt = now.UtcDateTime,
                CreatedBy = "svc:scoping-postgres-test",
                ReasonForChange = "Attempt DOA endorsement on second distinct site",
                VersionIndex = 1,
            });
            Func<Task> overCapDoaAct = () => overCapDoaDb.SaveChangesAsync(Ct);
            (await overCapDoaAct.Should().ThrowAsync<InvalidOperationException>())
                .Which.Message.Should().StartWith(CommercialErrors.ScopingCapExceeded.Code + ":");
        }

        // 2. Seed a pre-existing greenlight gate on the winning site with CountryCode = "DE" while unscoped,
        //    then modify only OverallStatus/GreenlightToken under Countries = ["US"] (CountryCode unmodified).
        string gateId = "gate-pg-unmodified-de";
        using (accessor.Bind(alphaTenantId))
        {
            await using var seedGateDb = new CtmsDbContext(BuildCtmsOptions());
            seedGateDb.CtmsSiteGreenlightGates.Add(new CtmsSiteGreenlightGate(gateId)
            {
                StudyId = "STUDY-PG-CTMS",
                SiteId = winningSite,
                SiteName = "Pre-Scoped Berlin Site",
                CountryCode = "DE",
                ReadinessPercentage = 100,
                FacetRegulatoryIrb = true,
                FacetCtaBudget = true,
                FacetEisfBaseline = true,
                FacetDoaLog = true,
                FacetStaffTraining = true,
                FacetIpRelease = true,
                CreatedAt = now.UtcDateTime,
                CreatedBy = "svc:scoping-postgres-test",
                ReasonForChange = "Seed gate before scoping cap",
                VersionIndex = 1,
            });
            await seedGateDb.SaveChangesAsync(Ct);
        }

        using (accessor.Bind(alphaTenantId))
        using (accessor.BindScoping(scoping))
        {
            await using var updateGateDb = new CtmsDbContext(BuildCtmsOptions());
            var gate = await updateGateDb.CtmsSiteGreenlightGates.SingleAsync(g => g.Id == gateId, Ct);
            gate.Approve("svc:scoping-postgres-test", now, "tok-de-blocked");
            gate.ReasonForChange = "Attempt certification without modifying CountryCode";
            updateGateDb.Entry(gate).Property(g => g.CountryCode).IsModified.Should().BeFalse();

            Func<Task> act = () => updateGateDb.SaveChangesAsync(Ct);
            (await act.Should().ThrowAsync<InvalidOperationException>())
                .Which.Message.Should().StartWith(CommercialErrors.ScopingCapExceeded.Code + ":")
                .And.Contain("DE");
        }
    }

    private static async Task MigrateAndGrantSchemaAsync<TContext>(
        ThrowawayPostgresDatabase database,
        string schema,
        CancellationToken ct)
        where TContext : DbContext
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Configuration[$"ConnectionStrings:{CadenceDatabaseExtensions.DefaultConnectionName}"] = database.ConnectionString;
        builder.Configuration["Database:MigrateOnStartup"] = "true";
        builder.Configuration["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey;
        builder.Services.AddSingleton(TestFieldProtection.CreateEncryptor());
        builder.AddCadencePostgresDbContext<TContext>(schema);

        await using var app = builder.Build();
        var migrator = app.Services.GetServices<IHostedService>().OfType<CadenceMigrationHostedService<TContext>>().Single();
        await migrator.StartingAsync(ct).ConfigureAwait(false);

        await using var adminConn = new NpgsqlConnection(database.AdminDatabaseConnectionString);
        await adminConn.OpenAsync(ct).ConfigureAwait(false);
        await using var grantCmd = adminConn.CreateCommand();
        grantCmd.CommandText = StandaloneTenantIsolationSql.GrantAppRoleSql(schema, "cadence_app");
        await grantCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static string BuildCadenceAppConnectionString(string adminDbConnectionString) =>
        new NpgsqlConnectionStringBuilder(adminDbConnectionString)
        {
            Username = "cadence_app",
            Password = "cadence_app", // pragma: allowlist secret
        }.ConnectionString;
}
