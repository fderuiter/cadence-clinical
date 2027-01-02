using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.IntegrationTests.Folio.Ecrf;
using Cadence.IntegrationTests.Kernel;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.References;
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
/// Live PostgreSQL 18 <c>Cadence.Platform.Host</c> proof for <c>CAD-3373</c> running through the real
/// production <c>PlatformClinicalFormScopeResolver</c> and <c>LocalKernelClinicalWriteLock</c> DI registrations
/// (zero test stubs or service replacements) and the real <c>POST /api/v1/folio/esource</c> route.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlatformHostFolioESourceLockPostgresTests(ExecutionFormModulePostgresFixture fixture)
    : IClassFixture<ExecutionFormModulePostgresFixture>
{
    private const string ESourceRoute = "/api/v1/folio/esource";
    private const string ESourceAction = "folio.esource.attest";

    private static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <summary>
    /// Verifies that the production <c>Platform.Host</c> container wires <c>PlatformClinicalFormScopeResolver</c>
    /// and <c>LocalKernelClinicalWriteLock</c>, accepts canonical site code / study-site GUID / site GUID on an
    /// unlocked form, returns 409 <c>FOLIO.SCOPE_MISMATCH</c> for another site while unlocked, and returns 423
    /// <c>LOCK_ACTIVE</c> with zero new attestation or audit rows once the site is frozen (both with site omitted
    /// and with another site named).
    /// </summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-XS-2")]
    public async Task PlatformHost_ESourceAttestation_UsesProductionResolverAndLock_AndEnforcesSiteFreeze()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string runtimeConn = fixture.ConnectionString!;
        string adminConn = fixture.AdminConnectionString!;
        await MigrateFolioAndCoreSchemasAsync(adminConn, runtimeConn, ct);

        var scenario = new KernelCollectionScenario(fixture);
        KernelCollectionScenario.Form form = await scenario.NewFormAsync(ct);
        (await fixture.OutboxRelay.RelayBatchAsync(10_000, ct)).Failed.Should().Be(0);

        TenantId tenant = form.Subject.Tenant;
        StudyId study = form.Subject.Study;
        StudySiteId lockedSite = form.Subject.StudySite;
        StudySiteId otherSite = await scenario.Observations.AddStudySiteAsync(tenant, study, ct);

        var tenantKey = new ClinicalTenantId(tenant.Value);
        await AlignTenantCodeForGatewayAsync(adminConn, tenant.Value, tenantKey.ToString(), ct);
        var studyKey = new ClinicalStudyId(study.Value);

        await using WebApplicationFactory<Cadence.Platform.Host.Program> host = CreatePlatformHostFactory(runtimeConn);

        // Verify real production DI wiring (zero test copies).
        IClinicalFormScopeResolver resolver = host.Services.GetRequiredService<IClinicalFormScopeResolver>();
        IGxPClinicalWriteLock writeLock = host.Services.GetRequiredService<IGxPClinicalWriteLock>();
        resolver.GetType().Name.Should().Be("PlatformClinicalFormScopeResolver");
        writeLock.GetType().Name.Should().Be("LocalKernelClinicalWriteLock");

        ClinicalFormScope? resolvedScope = await resolver.ResolveAsync(tenant, form.Instance.Value, ct);
        resolvedScope.Should().NotBeNull();
        resolvedScope!.SiteCode.Should().NotBeNullOrWhiteSpace();
        resolvedScope.SubjectCode.Should().NotBeNullOrWhiteSpace();
        resolvedScope.StudySiteId.Should().Be(lockedSite.Value);
        resolvedScope.SiteId.Should().NotBeNull();

        var investigator = TestSecurityContext.Identity("pi-platform-host-lock-01", "Investigator") with
        {
            TenantId = tenantKey.ToString(),
            StudyIds = [studyKey.ToString()],
        };
        IGxPAuthorityStore authority = host.Services.GetRequiredService<IGxPAuthorityStore>();
        authority.Grant(tenantKey, investigator.UserId, "folio.esource.attest");

        using HttpClient client = host.CreateSignedClient(investigator);

        // 1. Unlocked form with another site named returns 409 FOLIO.SCOPE_MISMATCH with zero persisted rows.
        var mismatchReq = CreateRequest(tenantKey, studyKey, form.Instance.Value, "OBS-PH-MISMATCH", siteCode: otherSite.Value.ToString("D"));
        using (HttpResponseMessage res = await SendSignedAsync(client, mismatchReq, investigator.UserId, ct))
        {
            string body = await res.Content.ReadAsStringAsync(ct);
            res.StatusCode.Should().Be(HttpStatusCode.Conflict, body);
            body.Should().Contain("FOLIO.SCOPE_MISMATCH");
        }

        (await CountTenantRowsAsync(adminConn, tenant.Value, "folio_esource_attestations", ct)).Should().Be(0);
        (await CountTenantRowsAsync(adminConn, tenant.Value, "audit_log_entries", ct)).Should().Be(0);

        // 2. Unlocked form accepts study-site GUID and physical site GUID resolved by PlatformClinicalFormScopeResolver.
        var validStudySiteGuidReq = CreateRequest(tenantKey, studyKey, form.Instance.Value, "OBS-PH-STUDY-SITE-GUID", siteCode: resolvedScope.StudySiteId!.Value.ToString("D"));
        using (HttpResponseMessage res = await SendSignedAsync(client, validStudySiteGuidReq, investigator.UserId, ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync(ct));
        }

        var validSiteGuidReq = CreateRequest(tenantKey, studyKey, form.Instance.Value, "OBS-PH-SITE-GUID", siteCode: resolvedScope.SiteId!.Value.ToString("D"));
        using (HttpResponseMessage res = await SendSignedAsync(client, validSiteGuidReq, investigator.UserId, ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync(ct));
        }

        (await CountTenantRowsAsync(adminConn, tenant.Value, "folio_esource_attestations", ct)).Should().Be(2);
        long baselineAuditRows = await CountTenantRowsAsync(adminConn, tenant.Value, "audit_log_entries", ct);
        baselineAuditRows.Should().BeGreaterThanOrEqualTo(2);

        // 3. Freeze the form's site in the real Kernel -> 423 LOCK_ACTIVE with site omitted AND with another site named.
        await scenario.Protocol.OkAsync(
            await scenario.Observations.LockAsync(tenant, study, NodeRef.For(lockedSite), ct, LockKind.Frozen),
            ct);

        var frozenOmittedSiteReq = CreateRequest(tenantKey, studyKey, form.Instance.Value, "OBS-PH-FROZEN-OMIT");
        using (HttpResponseMessage res = await SendSignedAsync(client, frozenOmittedSiteReq, investigator.UserId, ct))
        {
            string body = await res.Content.ReadAsStringAsync(ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        var frozenOtherSiteReq = CreateRequest(tenantKey, studyKey, form.Instance.Value, "OBS-PH-FROZEN-OTHER", siteCode: otherSite.Value.ToString("D"));
        using (HttpResponseMessage res = await SendSignedAsync(client, frozenOtherSiteReq, investigator.UserId, ct))
        {
            string body = await res.Content.ReadAsStringAsync(ct);
            res.StatusCode.Should().Be(HttpStatusCode.Locked, body);
            body.Should().Contain(GxPClinicalScopeLockedException.LockActiveCode);
        }

        // Zero new attestation or audit rows were written by either frozen refusal.
        (await CountTenantRowsAsync(adminConn, tenant.Value, "folio_esource_attestations", ct)).Should().Be(2);
        (await CountTenantRowsAsync(adminConn, tenant.Value, "audit_log_entries", ct)).Should().Be(baselineAuditRows);
    }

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

    private static FolioESourceAttestationRequest CreateRequest(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid formId,
        string externalRecordId,
        string? siteCode = null) =>
        new(
            tenantKey,
            studyKey,
            formId,
            "EHR-FHIR-R4",
            externalRecordId,
            "{\"code\":\"8480-6\",\"value\":124}",
            "Dr. Jane PI",
            "PlatformHost canonical eSource lock verification",
            SiteCode: siteCode);

    private static async Task<HttpResponseMessage> SendSignedAsync(
        HttpClient client,
        FolioESourceAttestationRequest payload,
        string userId,
        CancellationToken ct)
    {
        string sigToken = TestSecurityContext.CreateSigToken(userId, ESourceRoute, ESourceAction);
        using var message = new HttpRequestMessage(HttpMethod.Post, ESourceRoute)
        {
            Content = JsonContent.Create(payload, options: SnakeCaseJson),
        };
        message.Headers.Add(GatewayHeaders.SigToken, sigToken);
        return await client.SendAsync(message, ct);
    }

    private static async Task MigrateFolioAndCoreSchemasAsync(
        string adminConnectionString,
        string runtimeConnectionString,
        CancellationToken ct)
    {
        await using (var conn = new NpgsqlConnection(adminConnectionString))
        {
            await conn.OpenAsync(ct);
            await using var createSchemas = new NpgsqlCommand(
                """
                CREATE SCHEMA IF NOT EXISTS core;
                CREATE SCHEMA IF NOT EXISTS folio;
                """,
                conn);
            await createSchemas.ExecuteNonQueryAsync(ct);
        }

        string coreConn = CadenceDatabaseExtensions.WithModuleSchema(adminConnectionString, CoreAuditDbContext.CoreSchemaName);
        await MigrateDbContextAsync(
            new CoreAuditDbContext(
                new DbContextOptionsBuilder<CoreAuditDbContext>()
                    .UseNpgsql(coreConn, npgsql => npgsql.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName))
                    .Options),
            ct);
        await MigrateDbContextAsync(
            new CoreAuthorityDbContext(
                new DbContextOptionsBuilder<CoreAuthorityDbContext>()
                    .UseNpgsql(coreConn, npgsql => npgsql.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName))
                    .Options),
            ct);
        await MigrateDbContextAsync(
            new CoreSignatureTokenDbContext(
                new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
                    .UseNpgsql(coreConn, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CoreSignatureTokenDbContext.CoreSchemaName))
                    .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct);

        string folioConn = CadenceDatabaseExtensions.WithModuleSchema(adminConnectionString, FolioDbContext.FolioSchemaName);
        await MigrateDbContextAsync(
            new FolioDbContext(
                new DbContextOptionsBuilder<FolioDbContext>()
                    .UseNpgsql(folioConn, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", FolioDbContext.FolioSchemaName))
                    .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct);

        string? appRole = new NpgsqlConnectionStringBuilder(runtimeConnectionString).Username;
        if (!string.IsNullOrWhiteSpace(appRole))
        {
            string quotedRole = $"\"{appRole.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
            await using var grantConn = new NpgsqlConnection(adminConnectionString);
            await grantConn.OpenAsync(ct);
            await using var cmd = grantConn.CreateCommand();
            cmd.CommandText = $"""
                GRANT USAGE ON SCHEMA folio, core TO {quotedRole};
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA folio, core TO {quotedRole};
                GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA folio, core TO {quotedRole};
                """;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task MigrateDbContextAsync(DbContext db, CancellationToken ct)
    {
        await using (db)
        {
            await db.Database.MigrateAsync(ct);
        }
    }

    private static async Task AlignTenantCodeForGatewayAsync(string connectionString, Guid tenantId, string gatewayCode, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("UPDATE kernel.tenants SET code = @code WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("id", tenantId);
        cmd.Parameters.AddWithValue("code", gatewayCode);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<long> CountTenantRowsAsync(string connectionString, Guid tenantId, string tableName, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand($"SELECT COUNT(*) FROM folio.{tableName} WHERE tenant_id = @tenant;", conn);
        cmd.Parameters.AddWithValue("tenant", tenantId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }
}
