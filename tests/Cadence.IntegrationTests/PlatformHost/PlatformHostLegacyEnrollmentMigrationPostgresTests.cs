using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.IntegrationTests.Folio.Ecrf;
using Cadence.IntegrationTests.Kernel;
using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.References;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.PlatformHost;

/// <summary>
/// Live PostgreSQL 18 upgrade test proving that legacy enrollments seeded through
/// <see cref="PostgresGxPEnrollmentService"/> (<c>core.enrollments</c>) before the Kernel-first switch
/// are idempotently migrated into <c>kernel.enrollments</c> on <c>Cadence.Platform.Host</c> startup:
/// Folio's subject list still shows them, status transitions succeed on them, and newly enrolled subjects
/// continue numbering from the highest existing number rather than restarting at 1
/// (ADR-PLATFORM-20270102-canonical-kernel-first-enrollment-authority, ADR 2026-07-30).
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlatformHostLegacyEnrollmentMigrationPostgresTests(ExecutionFormModulePostgresFixture fixture)
    : IClassFixture<ExecutionFormModulePostgresFixture>
{
    private const string CrcActor = "crc-legacy-upgrade@kernel-enrollment.test";

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("FOLI-FEAT-704")]
    [GxPRequirement("FOLI-FEAT-719")]
    [GxPRequirement("FOLI-NFR-701")]
    [KernelRule("K-TRUTH-1")]
    public async Task LegacyCoreEnrollments_MigratedOnPlatformHostStartup_RemainVisibleTransitionableAndPreserveSequence()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        string adminConn = fixture.AdminConnectionString!;
        await MigrateProductSchemasAsync(adminConn, conn, Ct);

        var scenario = new KernelCollectionScenario(fixture);
        SeedContext seeded = await SeedStudyAsync(scenario, Ct);

        GxPEnrollmentRecord legacyEnrolled;
        GxPEnrollmentRecord legacyScreening;

        // 1. Previous wiring (PlatformHost on main: EnableKernelPersistence=true with PostgresGxPEnrollmentService):
        //    seed one Enrolled subject (EnrollmentNumber = 1) and one Screening subject into core.enrollments.
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> legacyHost = CreatePlatformHostFactory(
            conn,
            useLegacyPostgresEnrollmentService: true,
            keepEnrollmentBackfillHostedService: false))
        {
            using IServiceScope scope = legacyHost.Services.CreateScope();
            IGxPEnrollmentService legacyService = scope.ServiceProvider.GetRequiredService<IGxPEnrollmentService>();
            legacyService.Should().BeOfType<PostgresGxPEnrollmentService>();

            var caller = new GxPCallerContext(
                CrcActor,
                seeded.TenantKey,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "site_coordinator" },
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { seeded.StudyKey.ToString() },
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { seeded.SiteKey.ToString() },
                false,
                null);

            GxPEnrollmentRecord screened1 = await legacyService.ScreenAsync(
                caller,
                new GxPScreenEnrollmentRequest(
                    seeded.TenantKey,
                    seeded.StudyKey,
                    seeded.SiteKey,
                    ClinicalParticipantId.New(),
                    "LEG-001",
                    "Legacy screening 1"),
                Ct);
            legacyEnrolled = await legacyService.ChangeStatusAsync(
                caller,
                new GxPChangeEnrollmentStatusRequest(
                    seeded.TenantKey,
                    screened1.EnrollmentId,
                    GxPEnrollmentStatus.Enrolled,
                    "Legacy enroll 1"),
                Ct);
            legacyEnrolled.EnrollmentNumber.Should().Be(1);

            legacyScreening = await legacyService.ScreenAsync(
                caller,
                new GxPScreenEnrollmentRequest(
                    seeded.TenantKey,
                    seeded.StudyKey,
                    seeded.SiteKey,
                    ClinicalParticipantId.New(),
                    "LEG-002",
                    "Legacy screening 2"),
                Ct);
            legacyScreening.EnrollmentNumber.Should().BeNull();
        }

        // Confirm kernel.enrollments has zero rows for this study before the upgraded host starts.
        (await CountKernelStudyEnrollmentsAsync(adminConn, seeded.Tenant, seeded.Study, Ct)).Should().Be(0);

        // 2. New wiring (PlatformHost:EnableKernelPersistence=true -> KernelGxPEnrollmentService + startup backfill).
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> upgradedHost = CreatePlatformHostFactory(
            conn,
            useLegacyPostgresEnrollmentService: false,
            keepEnrollmentBackfillHostedService: true))
        {
            using HttpClient crc = CreatePlatformClient(upgradedHost, CrcActor, "site_coordinator", seeded);

            using (IServiceScope verifyScope = upgradedHost.Services.CreateScope())
            {
                verifyScope.ServiceProvider.GetRequiredService<IGxPEnrollmentService>()
                    .Should().BeOfType<KernelGxPEnrollmentService>();
            }

            // Assertion A: Folio's subject list still shows both legacy enrollments with original IDs and number.
            HttpResponseMessage listRes = await crc.GetAsync($"/api/v1/folio/subjects?studyKey={seeded.StudyKey.Value:D}", Ct);
            string listBody = await listRes.Content.ReadAsStringAsync(Ct);
            listRes.StatusCode.Should().Be(HttpStatusCode.OK, listBody);
            List<GxPEnrollmentRecord>? subjects = JsonSerializer.Deserialize<List<GxPEnrollmentRecord>>(listBody, WireJson);
            subjects.Should().NotBeNull();
            subjects!.Should().HaveCount(2);
            subjects.Should().ContainSingle(r =>
                r.EnrollmentId == legacyEnrolled.EnrollmentId
                && r.SubjectCode == "LEG-001"
                && r.Status == GxPEnrollmentStatus.Enrolled
                && r.EnrollmentNumber == 1);
            subjects.Should().ContainSingle(r =>
                r.EnrollmentId == legacyScreening.EnrollmentId
                && r.SubjectCode == "LEG-002"
                && r.Status == GxPEnrollmentStatus.Screening
                && r.EnrollmentNumber == null);

            // Assertion B: Status change on a previously seeded legacy subject succeeds and assigns number 2.
            HttpResponseMessage transitionRes = await crc.PostAsJsonAsync(
                "/api/v1/folio/subjects/status",
                new FolioTransitionSubjectStatusRequest(
                    seeded.TenantKey,
                    legacyScreening.EnrollmentId,
                    GxPEnrollmentStatus.Enrolled,
                    "Enroll migrated legacy subject"),
                WireJson,
                Ct);
            string transitionBody = await transitionRes.Content.ReadAsStringAsync(Ct);
            transitionRes.StatusCode.Should().Be(HttpStatusCode.OK, transitionBody);
            GxPEnrollmentRecord transitioned = JsonSerializer.Deserialize<GxPEnrollmentRecord>(transitionBody, WireJson)!;
            transitioned.EnrollmentId.Should().Be(legacyScreening.EnrollmentId);
            transitioned.Status.Should().Be(GxPEnrollmentStatus.Enrolled);
            transitioned.EnrollmentNumber.Should().Be(2);

            // Assertion C: Next newly screened & enrolled subject receives EnrollmentNumber = 3 (not 1).
            HttpResponseMessage newScreenRes = await crc.PostAsJsonAsync(
                "/api/v1/folio/subjects/screen",
                new FolioScreenSubjectRequest(
                    seeded.TenantKey,
                    seeded.StudyKey,
                    seeded.SiteKey,
                    ClinicalParticipantId.New(),
                    "NEW-003",
                    "Post-upgrade screening"),
                WireJson,
                Ct);
            string newScreenBody = await newScreenRes.Content.ReadAsStringAsync(Ct);
            newScreenRes.StatusCode.Should().Be(HttpStatusCode.OK, newScreenBody);
            GxPEnrollmentRecord newScreened = JsonSerializer.Deserialize<GxPEnrollmentRecord>(newScreenBody, WireJson)!;

            HttpResponseMessage newEnrollRes = await crc.PostAsJsonAsync(
                "/api/v1/folio/subjects/status",
                new FolioTransitionSubjectStatusRequest(
                    seeded.TenantKey,
                    newScreened.EnrollmentId,
                    GxPEnrollmentStatus.Enrolled,
                    "Post-upgrade enrollment"),
                WireJson,
                Ct);
            string newEnrollBody = await newEnrollRes.Content.ReadAsStringAsync(Ct);
            newEnrollRes.StatusCode.Should().Be(HttpStatusCode.OK, newEnrollBody);
            GxPEnrollmentRecord newEnrolled = JsonSerializer.Deserialize<GxPEnrollmentRecord>(newEnrollBody, WireJson)!;
            newEnrolled.EnrollmentNumber.Should().Be(3, "post-upgrade numbering must continue after legacy max number, never restart at 1");
        }

        // 3. Second host restart verifies startup backfill is idempotent.
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> restartedHost = CreatePlatformHostFactory(
            conn,
            useLegacyPostgresEnrollmentService: false,
            keepEnrollmentBackfillHostedService: true))
        {
            using HttpClient crcAfterRestart = CreatePlatformClient(restartedHost, CrcActor, "site_coordinator", seeded);
            HttpResponseMessage listAfterRestart = await crcAfterRestart.GetAsync(
                $"/api/v1/folio/subjects?studyKey={seeded.StudyKey.Value:D}",
                Ct);
            listAfterRestart.StatusCode.Should().Be(HttpStatusCode.OK);
            List<GxPEnrollmentRecord>? afterRestart = await listAfterRestart.Content.ReadFromJsonAsync<List<GxPEnrollmentRecord>>(WireJson, Ct);
            afterRestart.Should().HaveCount(3);
            afterRestart!.Select(r => r.EnrollmentNumber).Should().BeEquivalentTo([1, 2, 3]);
        }
    }

    private async Task<SeedContext> SeedStudyAsync(KernelCollectionScenario scenario, CancellationToken ct)
    {
        string tenantCode = $"T-LEG-{Guid.NewGuid():N}"[..16];
        TenantId tenant = TenantId.New();
        await scenario.Protocol.OkAsync(
            new ProvisionTenant(tenant, tenantCode, "Legacy Migration E2E Tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);

        (_, StudyId study) = await scenario.Protocol.NewStudyAsync(tenant, ct);
        await scenario.EffectiveVersionAsync(tenant, study, ct);

        StudySiteId studySite = await scenario.Observations.AddStudySiteAsync(tenant, study, ct);

        SiteId site;
        await using (KernelDbContext db = fixture.CreateContext(tenant))
        {
            site = await db.StudySites.AsNoTracking().Where(s => s.Id == studySite).Select(s => s.SiteId).SingleAsync(ct);
        }

        var catalog = new KernelCommandCatalog([typeof(ScreenParticipant).Assembly]);
        string screenCap = catalog.Find(typeof(ScreenParticipant))!.Capability.Token;
        string changeCap = catalog.Find(typeof(ChangeEnrollmentStatus))!.Capability.Token;
        string registerCap = catalog.Find(typeof(RegisterParticipant))!.Capability.Token;

        foreach (string cap in new[] { "folio.subjects.read", "folio.subjects.write", "core.enrollments.write", screenCap, changeCap })
        {
            await scenario.Protocol.OkAsync(
                new IssueGrant(
                    tenant, GrantId.New(), Actor.Person(CrcActor), cap, null,
                    AuthorityScope.StudySite(studySite), scenario.Tick(), null, WithGrantOption: false,
                    KernelProtocolScenario.Key(), $"Grant {cap} to {CrcActor}"),
                ct);
        }

        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.ServiceAccount("execution-forms"), registerCap, null,
                AuthorityScope.Tenant(), scenario.Tick(), null, WithGrantOption: false,
                KernelProtocolScenario.Key(), $"Service account {registerCap} grant"),
            ct);

        return new SeedContext(
            tenant,
            tenantCode,
            study,
            site,
            new ClinicalTenantId(tenant.Value),
            new ClinicalStudyId(study.Value),
            new ClinicalSiteId(site.Value));
    }

    private static async Task<int> CountKernelStudyEnrollmentsAsync(
        string adminConnectionString, TenantId tenant, StudyId study, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM kernel.enrollments WHERE tenant_id = @tenant AND study_id = @study";
        cmd.Parameters.AddWithValue("tenant", tenant.Value);
        cmd.Parameters.AddWithValue("study", study.Value);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    private static HttpClient CreatePlatformClient(
        WebApplicationFactory<Cadence.Platform.Host.Program> host,
        string actorId,
        string role,
        SeedContext seeded) =>
        host.CreateSignedClient(new GatewayIdentity(
            actorId,
            [role],
            [seeded.Site.Value.ToString("D")],
            TenantId: seeded.TenantCode,
            StudyIds: [seeded.Study.Value.ToString("D")]));

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreatePlatformHostFactory(
        string connectionString,
        bool useLegacyPostgresEnrollmentService,
        bool keepEnrollmentBackfillHostedService) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings()
                .UseTestDemographicsKey()
                .UseTestRandomizationKey()
                .UseTestCgtBarcodeKey()
                .UseTestBiometricLivenessKey()
                .UseTestBeaconComprehensionKey()
                .UseSetting("PlatformHost:EnableKernelPersistence", "true")
                .UseSetting("ConnectionStrings:cadence", connectionString)
                .UseSetting("GATEWAY_SECRET", TestSecurityContext.GatewaySecret)
                .UseSetting("AUDIT_LOG_SECRET_KEY", TestSecurityContext.AuditLogSecretKey);
            builder.ConfigureTestServices(services =>
            {
                if (useLegacyPostgresEnrollmentService)
                {
                    services.Replace(ServiceDescriptor.Singleton<IGxPEnrollmentService, PostgresGxPEnrollmentService>());
                }

                if (!keepEnrollmentBackfillHostedService)
                {
                    services.RemoveAll<IHostedService>();
                    return;
                }

                for (int i = services.Count - 1; i >= 0; i--)
                {
                    ServiceDescriptor descriptor = services[i];
                    if (descriptor.ServiceType == typeof(IHostedService)
                        && !string.Equals(
                            descriptor.ImplementationType?.Name,
                            "CoreToKernelEnrollmentBackfillHostedService",
                            StringComparison.Ordinal))
                    {
                        services.RemoveAt(i);
                    }
                }
            });
        });

    private static async Task MigrateProductSchemasAsync(
        string adminConnectionString,
        string runtimeConnectionString,
        CancellationToken ct)
    {
        string coreConn = CadenceDatabaseExtensions.WithModuleSchema(adminConnectionString, CoreAuditDbContext.CoreSchemaName);
        await using (var auditDb = new CoreAuditDbContext(new DbContextOptionsBuilder<CoreAuditDbContext>()
            .UseNpgsql(coreConn, n => n.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName)).Options))
        {
            await auditDb.Database.MigrateAsync(ct);
        }

        await using (var authorityDb = new CoreAuthorityDbContext(new DbContextOptionsBuilder<CoreAuthorityDbContext>()
            .UseNpgsql(coreConn, n => n.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName)).Options))
        {
            await authorityDb.Database.MigrateAsync(ct);
        }

        await using (var sigTokenDb = new CoreSignatureTokenDbContext(new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
            .UseNpgsql(coreConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", CoreSignatureTokenDbContext.CoreSchemaName))
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning)).Options))
        {
            await sigTokenDb.Database.MigrateAsync(ct);
        }

        string folioConn = CadenceDatabaseExtensions.WithModuleSchema(adminConnectionString, FolioDbContext.FolioSchemaName);
        await using (var folioDb = new FolioDbContext(new DbContextOptionsBuilder<FolioDbContext>()
            .UseNpgsql(folioConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", FolioDbContext.FolioSchemaName)).Options))
        {
            await folioDb.Database.MigrateAsync(ct);
        }

        string assureConn = CadenceDatabaseExtensions.WithModuleSchema(adminConnectionString, AssureDbContext.AssureSchemaName);
        await using (var assureDb = new AssureDbContext(new DbContextOptionsBuilder<AssureDbContext>()
            .UseNpgsql(assureConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", AssureDbContext.AssureSchemaName)).Options))
        {
            await assureDb.Database.MigrateAsync(ct);
        }

        string? appRole = new NpgsqlConnectionStringBuilder(runtimeConnectionString).Username;
        if (!string.IsNullOrWhiteSpace(appRole))
        {
            string quotedRole = $"\"{appRole.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
            await using var grantConn = new NpgsqlConnection(adminConnectionString);
            await grantConn.OpenAsync(ct);
            await using var cmd = grantConn.CreateCommand();
            cmd.CommandText = $"""
                GRANT USAGE ON SCHEMA core, folio, assure TO {quotedRole};
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA core, folio, assure TO {quotedRole};
                GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA core, folio, assure TO {quotedRole};
                """;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private sealed record SeedContext(
        TenantId Tenant,
        string TenantCode,
        StudyId Study,
        SiteId Site,
        ClinicalTenantId TenantKey,
        ClinicalStudyId StudyKey,
        ClinicalSiteId SiteKey);
}
