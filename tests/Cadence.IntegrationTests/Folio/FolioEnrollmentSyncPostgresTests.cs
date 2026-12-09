using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.IntegrationTests.Database;
using Cadence.IntegrationTests.Execution;
using Cadence.IntegrationTests.Folio.Ecrf;
using Cadence.IntegrationTests.Kernel;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Products.Folio.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Folio;

/// <summary>
/// Real-PostgreSQL integration proofs for <see cref="FolioDbContext"/> forced tenant RLS isolation under
/// <c>cadence_app</c> and <c>POST /api/v1/kernel/enrollments/{id}/status</c> clearing the
/// <c>ScreeningEnrollment</c> blocker on <c>FinalDatabaseLock</c> (1f920117).
/// </summary>
[Trait("Category", "Integration")]
public sealed class FolioEnrollmentSyncPostgresTests(
    ThrowawayPostgresDatabase database,
    ExecutionFormModulePostgresFixture kernelFixture)
    : IClassFixture<ThrowawayPostgresDatabase>, IClassFixture<ExecutionFormModulePostgresFixture>
{
    private static readonly JsonSerializerOptions SnakeCaseJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task FolioDbContextMigration_AppliesCleanlyAndEnforcesForcedTenantRlsUnderCadenceApp()
    {
        database.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        DbContextOptions<FolioDbContext> options = new DbContextOptionsBuilder<FolioDbContext>()
            .UseNpgsql(database.AdminDatabaseConnectionString)
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using (var db = new FolioDbContext(options))
        {
            await db.Database.MigrateAsync(ct);
        }

        Guid tenantAlpha = Guid.CreateVersion7();
        Guid tenantBeta = Guid.CreateVersion7();
        Guid studyId = Guid.CreateVersion7();
        Guid siteId = Guid.CreateVersion7();
        Guid participantA = Guid.CreateVersion7();
        Guid participantB = Guid.CreateVersion7();

        string suffix = Guid.NewGuid().ToString("N")[..12];
        string appRole = $"cadence_it_folio_app_{suffix}";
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

                // Verify FORCE ROW LEVEL SECURITY on all folio tables.
                await using (var rlsCmd = adminConn.CreateCommand())
                {
                    rlsCmd.CommandText = """
                        SELECT c.relname, c.relrowsecurity, c.relforcerowsecurity
                        FROM pg_class c
                        JOIN pg_namespace n ON n.oid = c.relnamespace
                        WHERE n.nspname = 'folio' AND c.relkind = 'r'
                        ORDER BY c.relname
                        """;
                    var tables = new Dictionary<string, (bool Enabled, bool Forced)>(StringComparer.Ordinal);
                    await using NpgsqlDataReader reader = await rlsCmd.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        tables[reader.GetString(0)] = (reader.GetBoolean(1), reader.GetBoolean(2));
                    }

                    tables.Keys.Should().Contain([
                        "audit_log_entries",
                        "folio_form_records",
                        "folio_edit_check_results",
                        "folio_query_records",
                        "folio_sdv_verifications",
                        "folio_esource_attestations",
                    ]);
                    foreach (var (tableName, (enabled, forced)) in tables)
                    {
                        if (string.Equals(tableName, "consumed_signature_tokens", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        enabled.Should().BeTrue($"table folio.{tableName} must enable RLS");
                        forced.Should().BeTrue($"table folio.{tableName} must force RLS");
                    }
                }

                // Provision a dedicated NOSUPERUSER NOBYPASSRLS runtime role and seed two tenants' rows.
                await using (var grantCmd = adminConn.CreateCommand())
                {
                    grantCmd.CommandText = $"""
                        CREATE ROLE "{appRole}" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{appPassword}';
                        GRANT USAGE ON SCHEMA "kernel" TO "{appRole}";
                        GRANT EXECUTE ON FUNCTION "kernel".current_tenant_id() TO "{appRole}";
                        GRANT USAGE ON SCHEMA folio TO "{appRole}";
                        GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA folio TO "{appRole}";
                        """;
                    await grantCmd.ExecuteNonQueryAsync(ct);
                }

                await using var seedCmd = adminConn.CreateCommand();
                seedCmd.CommandText = """
                    SELECT pg_catalog.set_config('cadence.tenant_id', @tenantAText, false);
                    INSERT INTO folio.folio_form_records
                        ("Id", tenant_id, study_key, site_key, participant_key, "VisitCode", "FormCode", "Status", "ObservationsJson", "AuditBlockHash", "UpdatedAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
                    VALUES
                        (@formA, @tenantA, @study, @site, @partA, 'V1', 'VITALS', 'Draft', '{}', 'hash-a', NOW(), NOW(), 'crc-a', 'seed', 1);

                    SELECT pg_catalog.set_config('cadence.tenant_id', @tenantBText, false);
                    INSERT INTO folio.folio_form_records
                        ("Id", tenant_id, study_key, site_key, participant_key, "VisitCode", "FormCode", "Status", "ObservationsJson", "AuditBlockHash", "UpdatedAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
                    VALUES
                        (@formB, @tenantB, @study, @site, @partB, 'V1', 'VITALS', 'Draft', '{}', 'hash-b', NOW(), NOW(), 'crc-b', 'seed', 1);
                    """;
                seedCmd.Parameters.AddWithValue("tenantAText", tenantAlpha.ToString("D"));
                seedCmd.Parameters.AddWithValue("tenantA", tenantAlpha);
                seedCmd.Parameters.AddWithValue("tenantBText", tenantBeta.ToString("D"));
                seedCmd.Parameters.AddWithValue("tenantB", tenantBeta);
                seedCmd.Parameters.AddWithValue("formA", Guid.CreateVersion7());
                seedCmd.Parameters.AddWithValue("formB", Guid.CreateVersion7());
                seedCmd.Parameters.AddWithValue("study", studyId);
                seedCmd.Parameters.AddWithValue("site", siteId);
                seedCmd.Parameters.AddWithValue("partA", participantA);
                seedCmd.Parameters.AddWithValue("partB", participantB);
                await seedCmd.ExecuteNonQueryAsync(ct);
            }

            await using var appConn = new NpgsqlConnection(appConnectionString);
            await appConn.OpenAsync(ct);

            // Unbound session sees 0 rows.
            await using (var unboundCmd = appConn.CreateCommand())
            {
                unboundCmd.CommandText = "SELECT COUNT(*) FROM folio.folio_form_records WHERE study_key = @study";
                unboundCmd.Parameters.AddWithValue("study", studyId);
                ((long)(await unboundCmd.ExecuteScalarAsync(ct))!).Should().Be(0);
            }

            // Session bound to tenantAlpha sees ONLY tenantAlpha's row.
            await using (var bindCmd = appConn.CreateCommand())
            {
                bindCmd.CommandText = "SELECT pg_catalog.set_config('cadence.tenant_id', @tenantAText, false);";
                bindCmd.Parameters.AddWithValue("tenantAText", tenantAlpha.ToString("D"));
                await bindCmd.ExecuteNonQueryAsync(ct);
            }

            await using var alphaCmd = appConn.CreateCommand();
            alphaCmd.CommandText = "SELECT COUNT(*) FROM folio.folio_form_records WHERE study_key = @study;";
            alphaCmd.Parameters.AddWithValue("study", studyId);
            ((long)(await alphaCmd.ExecuteScalarAsync(ct))!).Should().Be(1);
        }
        finally
        {
            using (var poolConn = new NpgsqlConnection(appConnectionString))
            {
                NpgsqlConnection.ClearPool(poolConn);
            }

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

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-TX-1")]
    public async Task KernelChangeEnrollmentStatusEndpoint_TransitionsScreeningToEnrolledAndClearsFinalDatabaseLockBlocker()
    {
        kernelFixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var scenario = new KernelCollectionScenario(kernelFixture);
        string tenantCode = $"T-FOL-{Guid.CreateVersion7():N}"[..16];
        TenantId tenant = TenantId.New();
        await scenario.Protocol.OkAsync(
            new ProvisionTenant(tenant, tenantCode, "Folio enrollment sync tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);
        var (_, study) = await scenario.Protocol.NewStudyAsync(tenant, ct);
        StudySiteId site = await scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        ParticipantId participant = ParticipantId.New();
        EnrollmentId enrollment = EnrollmentId.New();
        DateTimeOffset now = kernelFixture.Clock.UtcNow;
        DateTimeOffset screenedAt = now.AddMinutes(-5);

        await scenario.Protocol.OkAsync(new RegisterParticipant(tenant, participant, KernelProtocolScenario.Key(), "Register participant"), ct);
        await scenario.Protocol.OkAsync(
            new ScreenParticipant(tenant, enrollment, participant, site, SubjectCode.From("SUBJ-PG-01"), screenedAt, KernelProtocolScenario.Key(), "Initial screening"),
            ct);

        string dmActor = "dm@folio-sync.test";
        await scenario.Protocol.OkAsync(
            new IssueGrant(tenant, GrantId.New(), Actor.Person(dmActor), "enrollment.change_status", null, AuthorityScope.Study(study), now, null, false, KernelProtocolScenario.Key(), "Grant enrollment transition"),
            ct);
        await scenario.Protocol.OkAsync(
            new IssueGrant(tenant, GrantId.New(), Actor.Person(dmActor), "lock.read", null, AuthorityScope.Study(study), now, null, false, KernelProtocolScenario.Key(), "Grant lock readiness read"),
            ct);

        await using var host = new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment("Development")
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", kernelFixture.ConnectionString));

        using HttpClient client = host.CreateSignedClient(new GatewayIdentity(dmActor, ["data_manager"], [], TenantId: tenantCode));

        string studyRef = NodeRef.For(study).ToString();

        // 1. Before status sync: FinalDatabaseLock readiness shows ScreeningEnrollmentCount == 1.
        HttpResponseMessage beforeRes = await client.GetAsync(
            $"/api/v1/kernel/studies/{studyRef}/locks/readiness?scope_ref={Uri.EscapeDataString(studyRef)}&milestone=FinalDatabaseLock",
            ct);
        beforeRes.StatusCode.Should().Be(HttpStatusCode.OK);
        KernelLockReadinessResponse? before = await beforeRes.Content.ReadFromJsonAsync<KernelLockReadinessResponse>(SnakeCaseJson, ct);
        before!.ReadyForLock.Should().BeFalse();
        before.ScreeningEnrollmentCount.Should().Be(1);

        // 2. Call POST /api/v1/kernel/enrollments/{id}/status to transition Screening -> Enrolled.
        using var statusReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/kernel/enrollments/{enrollment.Value:D}/status")
        {
            Content = JsonContent.Create(
                new KernelChangeEnrollmentStatusRequest("Enrolled", now.AddMinutes(-1)),
                options: SnakeCaseJson),
        };
        statusReq.Headers.TryAddWithoutValidation("Idempotency-Key", KernelProtocolScenario.Key());
        statusReq.Headers.TryAddWithoutValidation("X-Change-Reason", "Eligibility verified in Folio");

        HttpResponseMessage statusRes = await client.SendAsync(statusReq, ct);
        statusRes.StatusCode.Should().Be(HttpStatusCode.OK);
        KernelEnrollmentStateResponse? updated = await statusRes.Content.ReadFromJsonAsync<KernelEnrollmentStateResponse>(SnakeCaseJson, ct);
        updated!.EnrollmentStatus.Should().Be("Enrolled");
        updated.EnrollmentNumber.Should().Be(1);

        // 3. After status sync: FinalDatabaseLock readiness shows ScreeningEnrollmentCount == 0.
        HttpResponseMessage afterRes = await client.GetAsync(
            $"/api/v1/kernel/studies/{studyRef}/locks/readiness?scope_ref={Uri.EscapeDataString(studyRef)}&milestone=FinalDatabaseLock",
            ct);
        afterRes.StatusCode.Should().Be(HttpStatusCode.OK);
        KernelLockReadinessResponse? after = await afterRes.Content.ReadFromJsonAsync<KernelLockReadinessResponse>(SnakeCaseJson, ct);
        after!.ScreeningEnrollmentCount.Should().Be(0);
    }
}
