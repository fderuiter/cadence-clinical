using System;
using System.Collections.Generic;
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
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.References;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Xunit;

using static Cadence.IntegrationTests.Kernel.KernelCollectionScenario;

namespace Cadence.IntegrationTests.PlatformHost;

/// <summary>
/// Live PostgreSQL 18 end-to-end integration test proving the Kernel-first <see cref="IGxPEnrollmentService"/>
/// (<see cref="KernelGxPEnrollmentService"/>) in <c>Cadence.Platform.Host</c> persists directly into
/// <c>kernel.enrollments</c>, enables immediate <c>Cadence.Products.Folio.Ecrf</c> form opening on
/// <c>Cadence.Kernel.Host</c>, enforces site-scoped reads and <c>RequireGxPRecordScope</c> on transitions,
/// clears <c>ASSURE.SCREENING_ENROLLMENTS</c>, rejects <c>Withdrawn</c>, enforces <c>423 Locked</c>, and
/// survives host restarts (FOLI-FEAT-704, FOLI-FEAT-719, FOLI-FEAT-722, FOLI-NFR-701, FOLI-NFR-710).
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlatformHostKernelEnrollmentE2EPostgresTests(ExecutionFormModulePostgresFixture fixture)
    : IClassFixture<ExecutionFormModulePostgresFixture>
{
    private const string CrcSiteAActor = "crc-site-a@kernel-enrollment.test";
    private const string CrcSiteBActor = "crc-site-b@kernel-enrollment.test";
    private const string DmLeadActor = "dm-lead@kernel-enrollment.test";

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
    [GxPRequirement("FOLI-FEAT-722")]
    [GxPRequirement("FOLI-NFR-701")]
    [GxPRequirement("FOLI-NFR-710")]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-LOCK-1")]
    public async Task KernelFirstEnrollment_ScreensIntoKernel_OpensFolioEcrf_EnforcesScopeLockAndRestartDurability()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        string adminConn = fixture.AdminConnectionString!;
        await MigrateProductSchemasAsync(adminConn, conn, Ct);

        var scenario = new KernelCollectionScenario(fixture);
        SeedContext seeded = await SeedTwoSiteStudyAsync(scenario, Ct);

        GxPEnrollmentRecord siteAScreened;
        GxPEnrollmentRecord siteBScreened;

        await using (WebApplicationFactory<Cadence.Platform.Host.Program> hostA = CreatePlatformHostFactory(conn))
        await using (WebApplicationFactory<Cadence.Kernel.Host.Program> kernelHost = CreateKernelHostFactory(conn))
        {
            using (IServiceScope verifyScope = hostA.Services.CreateScope())
            {
                verifyScope.ServiceProvider.GetRequiredService<IGxPEnrollmentService>()
                    .Should().BeOfType<KernelGxPEnrollmentService>();
            }

            using HttpClient crcA = CreatePlatformClient(hostA, CrcSiteAActor, "site_coordinator", seeded, seeded.SiteA);
            using HttpClient crcB = CreatePlatformClient(hostA, CrcSiteBActor, "site_coordinator", seeded, seeded.SiteB);
            using HttpClient dmLead = CreatePlatformClient(hostA, DmLeadActor, "data_manager", seeded, siteId: null);
            using HttpClient crcAKernel = kernelHost.CreateSignedClient(
                new GatewayIdentity(CrcSiteAActor, [], [], TenantId: seeded.TenantCode));

            // 1. Screen subjects at Site A and Site B via Folio using site-scoped CRCs.
            siteAScreened = await ScreenSubjectAsync(crcA, seeded.TenantKey, seeded.StudyKey, seeded.SiteAKey, "SUBJ-A-001", Ct);
            siteBScreened = await ScreenSubjectAsync(crcB, seeded.TenantKey, seeded.StudyKey, seeded.SiteBKey, "SUBJ-B-001", Ct);

            siteAScreened.Status.Should().Be(GxPEnrollmentStatus.Screening);
            siteAScreened.SiteId.Should().Be(seeded.SiteAKey);
            siteBScreened.SiteId.Should().Be(seeded.SiteBKey);

            // Verify canonical persistence in kernel.enrollments.
            (await CountKernelEnrollmentsAsync(adminConn, seeded.Tenant, siteAScreened.EnrollmentId, Ct)).Should().Be(1);

            // 2. Immediately open a Folio.Ecrf form on Kernel.Host for the newly screened enrollment (no EnrollmentUnknown).
            FormStateResponse openedForm = await OpenFormAsync(crcAKernel, new EnrollmentId(siteAScreened.EnrollmentId), seeded.CollectedAt, Ct);
            openedForm.EnrollmentId.Should().Be(siteAScreened.EnrollmentId);

            // 3. Site-filtered list read: Site A CRC sees only Site A's subject.
            HttpResponseMessage listRes = await crcA.GetAsync($"/api/v1/folio/subjects?studyKey={seeded.StudyKey.Value:D}", Ct);
            listRes.StatusCode.Should().Be(HttpStatusCode.OK, await listRes.Content.ReadAsStringAsync(Ct));
            List<GxPEnrollmentRecord>? siteAList = await listRes.Content.ReadFromJsonAsync<List<GxPEnrollmentRecord>>(WireJson, Ct);
            siteAList.Should().ContainSingle(r => r.EnrollmentId == siteAScreened.EnrollmentId);

            // 4. Cross-site record-scope denial (404 Not Found, no existence oracle leak) on Folio and Core routes.
            using (HttpResponseMessage crossFolio = await crcB.PostAsJsonAsync(
                "/api/v1/folio/subjects/status",
                new FolioTransitionSubjectStatusRequest(seeded.TenantKey, siteAScreened.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Cross-site attempt"),
                WireJson,
                Ct))
            {
                crossFolio.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }

            using (HttpResponseMessage crossCore = await crcB.PostAsJsonAsync(
                $"/api/v1/core/enrollments/{siteAScreened.EnrollmentId:D}/status",
                new CoreChangeEnrollmentStatusHttpRequest(GxPEnrollmentStatus.Enrolled, "Cross-site Core attempt"),
                WireJson,
                Ct))
            {
                crossCore.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }

            // 5. Authorized transitions assign gap-free EnrollmentNumbers (1 and 2) and clear ASSURE.SCREENING_ENROLLMENTS.
            HttpResponseMessage enrollARes = await crcA.PostAsJsonAsync(
                "/api/v1/folio/subjects/status",
                new FolioTransitionSubjectStatusRequest(seeded.TenantKey, siteAScreened.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Eligible at Site A"),
                WireJson,
                Ct);
            enrollARes.StatusCode.Should().Be(HttpStatusCode.OK, await enrollARes.Content.ReadAsStringAsync(Ct));
            GxPEnrollmentRecord? enrolledA = await enrollARes.Content.ReadFromJsonAsync<GxPEnrollmentRecord>(WireJson, Ct);
            enrolledA!.Status.Should().Be(GxPEnrollmentStatus.Enrolled);
            enrolledA.EnrollmentNumber.Should().Be(1);

            HttpResponseMessage enrollBRes = await crcB.PostAsJsonAsync(
                $"/api/v1/core/enrollments/{siteBScreened.EnrollmentId:D}/status",
                new CoreChangeEnrollmentStatusHttpRequest(GxPEnrollmentStatus.Enrolled, "Eligible at Site B"),
                WireJson,
                Ct);
            enrollBRes.StatusCode.Should().Be(HttpStatusCode.OK, await enrollBRes.Content.ReadAsStringAsync(Ct));
            GxPEnrollmentRecord? enrolledB = await enrollBRes.Content.ReadFromJsonAsync<GxPEnrollmentRecord>(WireJson, Ct);
            enrolledB!.Status.Should().Be(GxPEnrollmentStatus.Enrolled);
            enrolledB.EnrollmentNumber.Should().Be(2);

            using (var readyReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assure/lock-readiness")
            {
                Content = JsonContent.Create(new LockReadinessRequest(seeded.TenantKey, seeded.StudyKey, "Verify screening cleared"), options: WireJson),
            })
            {
                readyReq.Headers.Add("X-Change-Reason", "Verify screening cleared");
                readyReq.Headers.Add("Idempotency-Key", KernelProtocolScenario.Key());
                using HttpResponseMessage readyRes = await dmLead.SendAsync(readyReq, Ct);
                string readyBody = await readyRes.Content.ReadAsStringAsync(Ct);
                readyRes.StatusCode.Should().Be(HttpStatusCode.OK, readyBody);
                Cadence.Products.Assure.Contracts.LockReadinessSnapshot? readiness =
                    JsonSerializer.Deserialize<Cadence.Products.Assure.Contracts.LockReadinessSnapshot>(readyBody, WireJson);
                readiness!.Blockers.Should().NotContain(b => b.BlockerCode == "ASSURE.SCREENING_ENROLLMENTS");
            }

            // 6. Withdrawn must be rejected with 409 Conflict citing K.Execution.WithdrawalRequiresCommand.
            using (HttpResponseMessage withdrawRes = await crcA.PostAsJsonAsync(
                $"/api/v1/core/enrollments/{siteAScreened.EnrollmentId:D}/status",
                new CoreChangeEnrollmentStatusHttpRequest(GxPEnrollmentStatus.Withdrawn, "Attempt direct withdrawal"),
                WireJson,
                Ct))
            {
                withdrawRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
                string body = await withdrawRes.Content.ReadAsStringAsync(Ct);
                body.Should().Contain(ExecutionErrors.WithdrawalRequiresCommand.Code);
            }

            // 7. Apply study Freeze lock in Kernel -> Folio & Core status transitions return 423 Locked (LOCK_ACTIVE).
            ApplyLock freeze = await scenario.Observations.LockAsync(
                seeded.Tenant,
                seeded.Study,
                NodeRef.For(seeded.Study),
                Ct,
                LockKind.Frozen);
            await scenario.Protocol.OkAsync(freeze, Ct);

            using (HttpResponseMessage lockedFolio = await crcA.PostAsJsonAsync(
                "/api/v1/folio/subjects/status",
                new FolioTransitionSubjectStatusRequest(seeded.TenantKey, siteAScreened.EnrollmentId, GxPEnrollmentStatus.Active, "Write while frozen"),
                WireJson,
                Ct))
            {
                lockedFolio.StatusCode.Should().Be(HttpStatusCode.Locked);
                ProblemDetails? problem = await lockedFolio.Content.ReadFromJsonAsync<ProblemDetails>(WireJson, Ct);
                problem!.Title.Should().Be(GxPClinicalScopeLockedException.LockActiveCode);
            }

            using (HttpResponseMessage lockedCore = await crcA.PostAsJsonAsync(
                $"/api/v1/core/enrollments/{siteAScreened.EnrollmentId:D}/status",
                new CoreChangeEnrollmentStatusHttpRequest(GxPEnrollmentStatus.Active, "Core write while frozen"),
                WireJson,
                Ct))
            {
                lockedCore.StatusCode.Should().Be(HttpStatusCode.Locked);
                ProblemDetails? problem = await lockedCore.Content.ReadFromJsonAsync<ProblemDetails>(WireJson, Ct);
                problem!.Title.Should().Be(GxPClinicalScopeLockedException.LockActiveCode);
            }
        }

        // 8. Fresh Platform.Host instance (simulated restart) reads persisted enrollment state from kernel.enrollments.
        await using WebApplicationFactory<Cadence.Platform.Host.Program> hostB = CreatePlatformHostFactory(conn);
        using HttpClient crcAAfterRestart = CreatePlatformClient(hostB, CrcSiteAActor, "site_coordinator", seeded, seeded.SiteA);
        HttpResponseMessage listAfterRestart = await crcAAfterRestart.GetAsync(
            $"/api/v1/folio/subjects?studyKey={seeded.StudyKey.Value:D}", Ct);
        listAfterRestart.StatusCode.Should().Be(HttpStatusCode.OK, await listAfterRestart.Content.ReadAsStringAsync(Ct));
        List<GxPEnrollmentRecord>? records = await listAfterRestart.Content.ReadFromJsonAsync<List<GxPEnrollmentRecord>>(WireJson, Ct);
        records.Should().ContainSingle(r =>
            r.EnrollmentId == siteAScreened.EnrollmentId
            && r.Status == GxPEnrollmentStatus.Enrolled
            && r.EnrollmentNumber == 1);
    }

    private async Task<SeedContext> SeedTwoSiteStudyAsync(KernelCollectionScenario scenario, CancellationToken ct)
    {
        string tenantCode = $"T-ENR-{Guid.NewGuid():N}"[..16];
        TenantId tenant = TenantId.New();
        await scenario.Protocol.OkAsync(
            new ProvisionTenant(tenant, tenantCode, "Kernel Enrollment E2E Tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);

        (_, StudyId study) = await scenario.Protocol.NewStudyAsync(tenant, ct);
        await scenario.EffectiveVersionAsync(tenant, study, ct);

        StudySiteId studySiteA = await scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        StudySiteId studySiteB = await scenario.Observations.AddStudySiteAsync(tenant, study, ct);

        SiteId siteA;
        SiteId siteB;
        await using (KernelDbContext db = fixture.CreateContext(tenant))
        {
            siteA = await db.StudySites.AsNoTracking().Where(s => s.Id == studySiteA).Select(s => s.SiteId).SingleAsync(ct);
            siteB = await db.StudySites.AsNoTracking().Where(s => s.Id == studySiteB).Select(s => s.SiteId).SingleAsync(ct);
        }

        var catalog = new KernelCommandCatalog([typeof(ScreenParticipant).Assembly]);
        string screenCap = catalog.Find(typeof(ScreenParticipant))!.Capability.Token;
        string changeCap = catalog.Find(typeof(ChangeEnrollmentStatus))!.Capability.Token;
        string registerCap = catalog.Find(typeof(RegisterParticipant))!.Capability.Token;

        // Grant site-scoped capabilities to Site A CRC and Site B CRC (NO Tenant-level RegisterParticipant grant).
        foreach ((string actor, StudySiteId ss) in new[] { (CrcSiteAActor, studySiteA), (CrcSiteBActor, studySiteB) })
        {
            foreach (string cap in new[] { "folio.subjects.read", "folio.subjects.write", "core.enrollments.write", "collection.open", screenCap, changeCap })
            {
                await scenario.Protocol.OkAsync(
                    new IssueGrant(
                        tenant, GrantId.New(), Actor.Person(actor), cap, null,
                        AuthorityScope.StudySite(ss), scenario.Tick(), null, WithGrantOption: false,
                        KernelProtocolScenario.Key(), $"Grant {cap} to {actor}"),
                    ct);
            }
        }

        // Grant DM lead study-level Assure lock-readiness capability.
        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.Person(DmLeadActor), "assure.lock.readiness", null,
                AuthorityScope.Study(study), scenario.Tick(), null, WithGrantOption: false,
                KernelProtocolScenario.Key(), "Grant assure.lock.readiness to DM lead"),
            ct);

        // Grant execution-forms service account for form opening and delegated RegisterParticipant.
        foreach (string svcCap in new[] { "execution.form.open", registerCap })
        {
            await scenario.Protocol.OkAsync(
                new IssueGrant(
                    tenant, GrantId.New(), Actor.ServiceAccount("execution-forms"), svcCap, null,
                    AuthorityScope.Tenant(), scenario.Tick(), null, WithGrantOption: false,
                    KernelProtocolScenario.Key(), $"Service account {svcCap} grant"),
                ct);
        }

        return new SeedContext(
            tenant,
            tenantCode,
            study,
            siteA,
            siteB,
            scenario.Tick(),
            new ClinicalTenantId(tenant.Value),
            new ClinicalStudyId(study.Value),
            new ClinicalSiteId(siteA.Value),
            new ClinicalSiteId(siteB.Value));
    }

    private static async Task<GxPEnrollmentRecord> ScreenSubjectAsync(
        HttpClient client,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        string subjectCode,
        CancellationToken ct)
    {
        HttpResponseMessage res = await client.PostAsJsonAsync(
            "/api/v1/folio/subjects/screen",
            new FolioScreenSubjectRequest(tenantKey, studyKey, siteKey, ClinicalParticipantId.New(), subjectCode, $"Screen {subjectCode}"),
            WireJson,
            ct);
        string body = await res.Content.ReadAsStringAsync(ct);
        res.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<GxPEnrollmentRecord>(body, WireJson)!;
    }

    private static async Task<FormStateResponse> OpenFormAsync(
        HttpClient crcClient, EnrollmentId enrollment, DateTimeOffset collectedAt, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(FormEndpoints.RoutePrefix, UriKind.Relative))
        {
            Content = JsonContent.Create(new
            {
                enrollment_id = enrollment.Value,
                collection_spec_id = SpecId,
                planned_activity_id = VisitId,
                collected_at = collectedAt,
            }),
        };
        req.Headers.Add(FormEndpoints.IdempotencyKeyHeader, KernelProtocolScenario.Key());
        req.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode("Screening visit form"));

        using HttpResponseMessage resp = await crcClient.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        resp.StatusCode.Should().Be(HttpStatusCode.Created, body);
        return JsonSerializer.Deserialize<FormStateResponse>(body, WireJson)!;
    }

    private static async Task<int> CountKernelEnrollmentsAsync(
        string adminConnectionString, TenantId tenant, Guid enrollmentId, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM kernel.enrollments WHERE tenant_id = @tenant AND id = @id";
        cmd.Parameters.AddWithValue("tenant", tenant.Value);
        cmd.Parameters.AddWithValue("id", enrollmentId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    private static HttpClient CreatePlatformClient(
        WebApplicationFactory<Cadence.Platform.Host.Program> host,
        string actorId,
        string role,
        SeedContext seeded,
        SiteId? siteId) =>
        host.CreateSignedClient(new GatewayIdentity(
            actorId,
            [role],
            siteId is { } s ? [s.Value.ToString("D")] : [],
            TenantId: seeded.TenantCode,
            StudyIds: [seeded.Study.Value.ToString("D")]));

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreatePlatformHostFactory(string connectionString) =>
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
            builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
        });

    private static WebApplicationFactory<Cadence.Kernel.Host.Program> CreateKernelHostFactory(string connectionString) =>
        new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseSetting("ConnectionStrings:cadence", connectionString)
                .ConfigureTestServices(services => services.RemoveAll<IHostedService>());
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
            .UseNpgsql(coreConn, n => n.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName)).Options))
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
        SiteId SiteA,
        SiteId SiteB,
        DateTimeOffset CollectedAt,
        ClinicalTenantId TenantKey,
        ClinicalStudyId StudyKey,
        ClinicalSiteId SiteAKey,
        ClinicalSiteId SiteBKey);
}
