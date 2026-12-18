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
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Products.Assure;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Endpoints;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Folio;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Folio;

/// <summary>
/// Integration tests for <see cref="FolioModule"/> hosted in <c>Cadence.Platform.Host</c>,
/// verifying fail-closed 401/403 authorization, retirement (404) of in-memory <c>/api/v1/folio/*</c> core EDC stubs
/// per <c>ADR-PLATFORM-20261209-folio-ecrf-canonical-edc-surface</c>, <c>/api/v1/core/enrollments/{id}/status</c>,
/// and Folio -> Core -> Assure lock readiness clearing <c>ASSURE.SCREENING_ENROLLMENTS</c> (1f920117).
/// </summary>
[Trait("Category", "Integration")]
public sealed class FolioModuleIntegrationTests(ThrowawayPostgresDatabase database) : IClassFixture<ThrowawayPostgresDatabase>
{
    private const string NonLiveConnection = "Host=localhost;Port=5432;Database=cadence_test;Username=cadence_test";
    private static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task FolioEndpoints_FailClosedForAnonymousAndUnauthorizedCallers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory(NonLiveConnection);
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        var screenRequest = new FolioScreenSubjectRequest(
            tenantKey, studyKey, siteKey, participantKey, "SUBJ-UNAUTH", "Unauthorized attempt");

        using HttpClient anonymousClient = factory.CreateClient();
        HttpResponseMessage anonResponse = await anonymousClient.PostAsJsonAsync(
            "/api/v1/folio/subjects/screen", screenRequest, SnakeCaseJson, ct);
        anonResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var nonPrivileged = TestSecurityContext.Identity("cra-no-folio", "CRA") with { TenantId = tenantKey.ToString() };
        using HttpClient craClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(nonPrivileged));
        HttpResponseMessage forbiddenResponse = await craClient.PostAsJsonAsync(
            "/api/v1/folio/subjects/screen", screenRequest, SnakeCaseJson, ct);
        forbiddenResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var eSourceRequest = new FolioESourceAttestationRequest(
            tenantKey, studyKey, Guid.CreateVersion7(), "EHR-R4", "EXT-UNAUTH", "{\"bp\":120}", "Dr. PI", "Unauthorized eSource");
        HttpResponseMessage anonESource = await anonymousClient.PostAsJsonAsync(
            "/api/v1/folio/esource", eSourceRequest, SnakeCaseJson, ct);
        anonESource.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task RetiredInMemoryCoreEdcStubRoutes_Return404NotFound()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory(NonLiveConnection);
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        var admin = TestSecurityContext.Identity("folio-admin-01", "sysadmin") with { TenantId = tenantKey.ToString() };
        using HttpClient client = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));

        string[] retiredRoutes =
        [
            "/api/v1/folio/forms",
            "/api/v1/folio/forms/observations",
            "/api/v1/folio/forms/sign",
            "/api/v1/folio/edit-checks",
            "/api/v1/folio/queries",
            "/api/v1/folio/queries/answer",
            "/api/v1/folio/queries/close",
            "/api/v1/folio/sdv",
        ];

        foreach (string route in retiredRoutes)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(route, new { }, SnakeCaseJson, ct);
            response.StatusCode.Should().Be(HttpStatusCode.NotFound, $"retired stub route '{route}' must not be mapped");
        }
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task FolioSubjectsAndCoreAssureLockReadiness_EndToEnd()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string adminConn = database.AdminDatabaseConnectionString!;
        await MigrateAsync(adminConn, ct);
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        await RegisterCanonicalTenantAsync(adminConn, tenantKey, ct);
        await using var factory = CreateFactory(adminConn);
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        var admin = TestSecurityContext.Identity("folio-admin-01", "sysadmin") with { TenantId = tenantKey.ToString() };
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        string[] capabilities =
        [
            "folio.subjects.write",
            "core.enrollments.write",
            "assure.lock.readiness",
            "assure.lock.enforce",
        ];
        foreach (string capability in capabilities)
        {
            authorityStore.Grant(tenantKey, admin.UserId, capability);
        }

        using HttpClient client = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));

        // 1. Screen participant via Folio -> Core has Screening enrollment -> Assure reports ASSURE.SCREENING_ENROLLMENTS.
        HttpResponseMessage screenRes = await client.PostAsJsonAsync(
            "/api/v1/folio/subjects/screen",
            new FolioScreenSubjectRequest(tenantKey, studyKey, siteKey, participantKey, "SUBJ-INT-01", "Screen participant"),
            SnakeCaseJson,
            ct);
        screenRes.StatusCode.Should().Be(HttpStatusCode.OK);
        GxPEnrollmentRecord? screened = await screenRes.Content.ReadFromJsonAsync<GxPEnrollmentRecord>(SnakeCaseJson, ct);
        screened.Should().NotBeNull();

        using (var blockedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assure/lock-readiness")
        {
            Content = JsonContent.Create(new LockReadinessRequest(tenantKey, studyKey, "Pre-sync readiness"), options: SnakeCaseJson),
        })
        {
            blockedReq.Headers.Add("X-Change-Reason", "Pre-sync readiness");
            blockedReq.Headers.Add("Idempotency-Key", "folio-readiness-blocked-1");
            HttpResponseMessage blockedReadinessRes = await client.SendAsync(blockedReq, ct);
            blockedReadinessRes.StatusCode.Should().Be(HttpStatusCode.OK);
            LockReadinessSnapshot? blocked = await blockedReadinessRes.Content.ReadFromJsonAsync<LockReadinessSnapshot>(SnakeCaseJson, ct);
            blocked!.IsLockReady.Should().BeFalse();
            blocked.Blockers.Should().Contain(b => b.BlockerCode == "ASSURE.SCREENING_ENROLLMENTS");
        }

        // 2. Transition enrollment via /api/v1/core/enrollments/{id}/status -> clears ASSURE.SCREENING_ENROLLMENTS -> Assure lock succeeds.
        HttpResponseMessage coreStatusRes = await client.PostAsJsonAsync(
            $"/api/v1/core/enrollments/{screened!.EnrollmentId:D}/status",
            new CoreChangeEnrollmentStatusHttpRequest(GxPEnrollmentStatus.Enrolled, "Confirm eligibility in Core"),
            SnakeCaseJson,
            ct);
        coreStatusRes.StatusCode.Should().Be(HttpStatusCode.OK);
        GxPEnrollmentRecord? enrolled = await coreStatusRes.Content.ReadFromJsonAsync<GxPEnrollmentRecord>(SnakeCaseJson, ct);
        enrolled!.Status.Should().Be(GxPEnrollmentStatus.Enrolled);
        enrolled.EnrollmentNumber.Should().Be(1);

        using (var readyReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assure/lock-readiness")
        {
            Content = JsonContent.Create(new LockReadinessRequest(tenantKey, studyKey, "Post-sync readiness"), options: SnakeCaseJson),
        })
        {
            readyReq.Headers.Add("X-Change-Reason", "Post-sync readiness");
            readyReq.Headers.Add("Idempotency-Key", "folio-readiness-ready-1");
            HttpResponseMessage readyRes = await client.SendAsync(readyReq, ct);
            readyRes.StatusCode.Should().Be(HttpStatusCode.OK);
            LockReadinessSnapshot? ready = await readyRes.Content.ReadFromJsonAsync<LockReadinessSnapshot>(SnakeCaseJson, ct);
            ready!.IsLockReady.Should().BeTrue();
            ready.ReadinessScorePercent.Should().Be(100);
        }

        using var lockHttpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assure/lock")
        {
            Content = JsonContent.Create(
                new AssureEndpoints.StudyLockRequest(tenantKey, studyKey, "QA Director", "Final study database lock"),
                options: SnakeCaseJson),
        };
        lockHttpRequest.Headers.Add("X-Change-Reason", "Final study database lock");
        lockHttpRequest.Headers.Add("Idempotency-Key", "folio-lock-1");
        lockHttpRequest.Headers.Add(
            GatewayHeaders.SigToken,
            TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/assure/lock", "LOCK_STUDY_DATABASE"));

        HttpResponseMessage lockRes = await client.SendAsync(lockHttpRequest, ct);
        lockRes.StatusCode.Should().Be(HttpStatusCode.OK);
        StudyLockEnforcementResult? lockResult = await lockRes.Content.ReadFromJsonAsync<StudyLockEnforcementResult>(SnakeCaseJson, ct);
        lockResult!.IsLocked.Should().BeTrue();
    }

    private sealed class EnrollmentAwareKernelLockClient(IGxPEnrollmentService enrollments) : IGxPKernelLockClient, IGxPClinicalWriteLock
    {
        public async Task<GxPKernelLockReadiness> GetLockReadinessAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<GxPEnrollmentRecord> all = await enrollments
                .ListByStudyAsync(tenantKey, studyKey, cancellationToken)
                .ConfigureAwait(false);
            int screening = all.Count(static e => e.Status == GxPEnrollmentStatus.Screening);
            return new GxPKernelLockReadiness(
                IsAvailable: true,
                ReadyForLock: screening == 0,
                OpenQueryCount: 0,
                UnsignedFormCount: 0,
                UnverifiedValueCount: 0,
                UnopenedVisitCount: 0,
                MissingRequiredItemCount: 0,
                OpenErrorFindingCount: 0,
                ScreeningEnrollmentCount: screening);
        }

        public Task<GxPKernelApplyLockResult> ApplyStudyLockAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            string reasonForChange,
            string idempotencyKey,
            string? sigToken,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPKernelApplyLockResult(true, false, "assertion:test", "attestation:test", "cert:test", DateTimeOffset.UnixEpoch, null, null));

        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateFactory(string connection) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseTestPlatformHostSettings(connection);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = connection,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                    ["Security:AuditLogSecretKey"] = TestSecurityContext.AuditLogSecretKey,
                });
            });
            builder.ConfigureServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<ISigTokenUseStore, ReplayCache>());
                services.AddSingleton<EnrollmentAwareKernelLockClient>();
                services.Replace(ServiceDescriptor.Singleton<IGxPKernelLockClient>(sp => sp.GetRequiredService<EnrollmentAwareKernelLockClient>()));
                services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock>(sp => sp.GetRequiredService<EnrollmentAwareKernelLockClient>()));
            });
        });

    private static async Task MigrateAsync(string connection, CancellationToken ct)
    {
        await using (var postgres = new NpgsqlConnection(connection))
        {
            await postgres.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand(
                """
                CREATE SCHEMA IF NOT EXISTS assure;
                CREATE SCHEMA IF NOT EXISTS core;
                CREATE SCHEMA IF NOT EXISTS folio;
                """,
                postgres);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await MigrateDbContextAsync(
            new CoreSignatureTokenDbContext(
                new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CoreSignatureTokenDbContext.CoreSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new CoreAuditDbContext(
                new DbContextOptionsBuilder<CoreAuditDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new CoreAuthorityDbContext(
                new DbContextOptionsBuilder<CoreAuthorityDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new AssureDbContext(
                new DbContextOptionsBuilder<AssureDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", AssureDbContext.AssureSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new FolioDbContext(
                new DbContextOptionsBuilder<FolioDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", FolioDbContext.FolioSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);
    }

    private static async Task MigrateDbContextAsync(DbContext db, CancellationToken ct)
    {
        await using (db)
        {
            await db.Database.MigrateAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task RegisterCanonicalTenantAsync(string connection, ClinicalTenantId tenant, CancellationToken ct)
    {
        await using var postgres = new NpgsqlConnection(connection);
        await postgres.OpenAsync(ct).ConfigureAwait(false);
        await using var insert = new NpgsqlCommand(
            "INSERT INTO kernel.tenants (id, code, name, is_active) VALUES (@id, @code, 'Folio integration test tenant', true)",
            postgres);
        insert.Parameters.AddWithValue("id", tenant.Value);
        insert.Parameters.AddWithValue("code", tenant.ToString());
        await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
