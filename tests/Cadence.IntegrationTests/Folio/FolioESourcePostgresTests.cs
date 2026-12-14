using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.IntegrationTests.Database;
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
/// Real-PostgreSQL integration proofs for durable eSource attestation (<c>POST /api/v1/folio/esource</c>):
/// persistence across DbContext scopes, decoupled form references to canonical <c>Folio.Ecrf</c> collection instances,
/// forced tenant RLS isolation, single-use <c>X-Sig-Token</c> step-up replay protection, duplicate external-record
/// <c>409 Conflict</c>, and <see cref="IGxPClinicalWriteLock"/> <c>423 Locked</c> enforcement.
/// </summary>
[Trait("Category", "Integration")]
public sealed class FolioESourcePostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private const string ESourceRoute = "/api/v1/folio/esource";
    private const string ESourceAction = "folio.esource.attest";

    private static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-PROV-1")]
    public async Task ESourceAttestation_PersistsAcrossScopes_EnforcesRlsReplayDuplicateAndWriteLock()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        DbContextOptions<CoreSignatureTokenDbContext> coreTokenOptions = new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
            .UseNpgsql(database.AdminDatabaseConnectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CoreSignatureTokenDbContext.CoreSchemaName))
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using (var coreTokenDb = new CoreSignatureTokenDbContext(coreTokenOptions))
        {
            await coreTokenDb.Database.MigrateAsync(ct);
        }

        DbContextOptions<CoreAuditDbContext> coreAuditOptions = new DbContextOptionsBuilder<CoreAuditDbContext>()
            .UseNpgsql(database.AdminDatabaseConnectionString, npgsql => npgsql.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName))
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using (var coreAuditDb = new CoreAuditDbContext(coreAuditOptions))
        {
            await coreAuditDb.Database.MigrateAsync(ct);
        }

        DbContextOptions<CoreAuthorityDbContext> coreAuthorityOptions = new DbContextOptionsBuilder<CoreAuthorityDbContext>()
            .UseNpgsql(database.AdminDatabaseConnectionString, npgsql => npgsql.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName))
            .Options;
        await using (var coreAuthorityDb = new CoreAuthorityDbContext(coreAuthorityOptions))
        {
            await coreAuthorityDb.Database.MigrateAsync(ct);
        }

        DbContextOptions<FolioDbContext> migrationOptions = new DbContextOptionsBuilder<FolioDbContext>()
            .UseNpgsql(database.AdminDatabaseConnectionString)
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using (var migrationDb = new FolioDbContext(migrationOptions))
        {
            await migrationDb.Database.MigrateAsync(ct);
        }

        var lockGuard = new ControllableWriteLock();
        await using var factory = CreateFactory(database.AdminDatabaseConnectionString!, lockGuard);

        ClinicalTenantId tenantAlpha = ClinicalTenantId.New();
        ClinicalTenantId tenantBeta = ClinicalTenantId.New();
        await using (var tenantConn = new NpgsqlConnection(database.AdminDatabaseConnectionString))
        {
            await tenantConn.OpenAsync(ct);
            await using var insertTenant = new NpgsqlCommand(
                "INSERT INTO kernel.tenants (id, code, name, is_active) VALUES (@id, @code, 'Folio eSource test tenant', true)",
                tenantConn);
            insertTenant.Parameters.AddWithValue("id", tenantAlpha.Value);
            insertTenant.Parameters.AddWithValue("code", tenantAlpha.ToString());
            await insertTenant.ExecuteNonQueryAsync(ct);
        }

        ClinicalStudyId studyKey = ClinicalStudyId.New();
        Guid canonicalEcrfFormId = Guid.CreateVersion7(); // Not seeded in legacy folio_form_records

        var investigator = TestSecurityContext.Identity("pi-esource-01", "Investigator") with
        {
            TenantId = tenantAlpha.ToString(),
            StudyIds = [studyKey.ToString()],
        };
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantAlpha, investigator.UserId, "folio.esource.attest");

        using HttpClient client = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(investigator));

        var request = new FolioESourceAttestationRequest(
            tenantAlpha,
            studyKey,
            canonicalEcrfFormId,
            "EHR-FHIR-R4",
            "OBS-DURABLE-001",
            "{\"code\":\"8480-6\",\"value\":124}",
            "Dr. Jane PI",
            "Direct eSource attestation from EHR");

        // 1. Missing X-Sig-Token must fail closed with 401 Unauthorized.
        using (HttpResponseMessage unsigned = await client.PostAsJsonAsync(ESourceRoute, request, SnakeCaseJson, ct))
        {
            string unsignedBody = await unsigned.Content.ReadAsStringAsync(ct);
            unsigned.StatusCode.Should().Be(HttpStatusCode.Unauthorized, unsignedBody);
        }

        // 2. Locked clinical scope must fail closed with 423 Locked.
        lockGuard.IsWritable = false;
        string lockedToken = TestSecurityContext.CreateSigToken(investigator.UserId, ESourceRoute, ESourceAction);
        using (HttpResponseMessage lockedRes = await SendSignedAsync(client, request, lockedToken, ct))
        {
            string lockedBody = await lockedRes.Content.ReadAsStringAsync(ct);
            lockedRes.StatusCode.Should().Be(HttpStatusCode.Locked, lockedBody);
        }

        lockGuard.IsWritable = true;

        // 3. Valid X-Sig-Token persists attestation to PostgreSQL and returns 200 OK.
        string validToken = TestSecurityContext.CreateSigToken(investigator.UserId, ESourceRoute, ESourceAction);
        FolioESourceSummary? attested;
        using (HttpResponseMessage okRes = await SendSignedAsync(client, request, validToken, ct))
        {
            string body = await okRes.Content.ReadAsStringAsync(ct);
            okRes.StatusCode.Should().Be(HttpStatusCode.OK, body);
            attested = JsonSerializer.Deserialize<FolioESourceSummary>(body, SnakeCaseJson);
        }

        attested.Should().NotBeNull();
        attested!.FormId.Should().Be(canonicalEcrfFormId);
        attested.PayloadSha256.Should().HaveLength(64);
        attested.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        attested.AuditBlockHash.Should().NotBeNullOrWhiteSpace();

        // 4. Replaying the exact same X-Sig-Token must fail closed with 401 Unauthorized (durable consumed_signature_tokens).
        var secondExternalRequest = request with { ExternalRecordId = "OBS-DURABLE-002" };
        using (HttpResponseMessage replayRes = await SendSignedAsync(client, secondExternalRequest, validToken, ct))
        {
            replayRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 5. Duplicate (TenantId, StudyKey, SourceSystem, ExternalRecordId) with a fresh token returns 409 Conflict.
        string duplicateToken = TestSecurityContext.CreateSigToken(investigator.UserId, ESourceRoute, ESourceAction);
        using (HttpResponseMessage dupRes = await SendSignedAsync(client, request, duplicateToken, ct))
        {
            dupRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        // 6. Verify durability in a fresh PostgreSQL connection and forced tenant RLS isolation under a NOBYPASSRLS role.
        string suffix = Guid.NewGuid().ToString("N")[..12];
        string appRole = $"cadence_it_esrc_{suffix}";
        string appPassword = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20));
        string appConnectionString = new NpgsqlConnectionStringBuilder(database.AdminDatabaseConnectionString)
        {
            Username = appRole,
            Password = appPassword,
        }.ConnectionString;

        try
        {
            await using (var adminConn = new NpgsqlConnection(database.AdminDatabaseConnectionString))
            {
                await adminConn.OpenAsync(ct);
                await using var grantCmd = adminConn.CreateCommand();
                grantCmd.CommandText = $"""
                    CREATE ROLE "{appRole}" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{appPassword}';
                    GRANT USAGE ON SCHEMA "kernel" TO "{appRole}";
                    GRANT EXECUTE ON FUNCTION "kernel".current_tenant_id() TO "{appRole}";
                    GRANT USAGE ON SCHEMA folio TO "{appRole}";
                    GRANT SELECT ON ALL TABLES IN SCHEMA folio TO "{appRole}";
                    """;
                await grantCmd.ExecuteNonQueryAsync(ct);
            }

            await using var appConn = new NpgsqlConnection(appConnectionString);
            await appConn.OpenAsync(ct);

            // Tenant Alpha sees its persisted attestation and audit row.
            (await CountRowsForTenantAsync(appConn, tenantAlpha.Value, "folio_esource_attestations", ct)).Should().Be(1);
            (await CountRowsForTenantAsync(appConn, tenantAlpha.Value, "audit_log_entries", ct)).Should().BeGreaterThanOrEqualTo(1);

            // Tenant Beta sees zero rows due to forced PostgreSQL RLS.
            (await CountRowsForTenantAsync(appConn, tenantBeta.Value, "folio_esource_attestations", ct)).Should().Be(0);
        }
        finally
        {
            await using var cleanupConn = new NpgsqlConnection(database.AdminDatabaseConnectionString);
            await cleanupConn.OpenAsync(ct);
            await using var dropCmd = cleanupConn.CreateCommand();
            dropCmd.CommandText = $"""
                REVOKE ALL PRIVILEGES ON ALL TABLES IN SCHEMA folio FROM "{appRole}";
                REVOKE USAGE ON SCHEMA folio FROM "{appRole}";
                REVOKE EXECUTE ON FUNCTION "kernel".current_tenant_id() FROM "{appRole}";
                REVOKE USAGE ON SCHEMA "kernel" FROM "{appRole}";
                DROP ROLE IF EXISTS "{appRole}";
                """;
            await dropCmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task<long> CountRowsForTenantAsync(
        NpgsqlConnection conn,
        Guid tenantId,
        string tableName,
        CancellationToken ct)
    {
        await using (var setCmd = conn.CreateCommand())
        {
            setCmd.CommandText = "SELECT pg_catalog.set_config('cadence.tenant_id', @tenantText, false);";
            setCmd.Parameters.AddWithValue("tenantText", tenantId.ToString("D"));
            await setCmd.ExecuteNonQueryAsync(ct);
        }

        await using var countCmd = conn.CreateCommand();
        countCmd.CommandText = $"SELECT COUNT(*) FROM folio.{tableName};";
        object? scalar = await countCmd.ExecuteScalarAsync(ct);
        return Convert.ToInt64(scalar);
    }

    private static async Task<HttpResponseMessage> SendSignedAsync(
        HttpClient client,
        FolioESourceAttestationRequest payload,
        string sigToken,
        CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, ESourceRoute)
        {
            Content = JsonContent.Create(payload, options: SnakeCaseJson),
        };
        message.Headers.Add(GatewayHeaders.SigToken, sigToken);
        return await client.SendAsync(message, ct);
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateFactory(
        string connectionString,
        ControllableWriteLock lockGuard) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseTestPlatformHostSettings(connectionString);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = connectionString,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                    ["Security:AuditLogSecretKey"] = TestSecurityContext.AuditLogSecretKey,
                });
            });
            builder.ConfigureServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock>(lockGuard));
            });
        });

    private sealed class ControllableWriteLock : IGxPClinicalWriteLock
    {
        public bool IsWritable { get; set; } = true;

        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(IsWritable);
    }
}
