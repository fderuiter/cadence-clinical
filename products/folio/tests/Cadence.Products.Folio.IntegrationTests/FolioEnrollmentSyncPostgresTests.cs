using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Products.Folio.IntegrationTests.Ecrf;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

using Npgsql;

using Xunit;

namespace Cadence.Products.Folio.IntegrationTests;

/// <summary>
/// Real-PostgreSQL integration proofs for <see cref="Persistence.FolioDbContext"/> forced tenant RLS isolation under
/// a <c>NOSUPERUSER NOBYPASSRLS</c> role and <c>POST /api/v1/kernel/enrollments/{id}/status</c> clearing the
/// <c>ScreeningEnrollment</c> blocker on <c>FinalDatabaseLock</c> (1f920117).
/// </summary>
[Trait("Category", "Integration")]
public sealed class FolioEnrollmentSyncPostgresTests(
    FolioPostgresFixture folioFixture,
    FolioEcrfPostgresFixture kernelFixture)
    : IClassFixture<FolioPostgresFixture>, IClassFixture<FolioEcrfPostgresFixture>
{
    private static readonly JsonSerializerOptions SnakeCaseJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    /// <summary>Verifies FolioDbContext migrations enable and force tenant RLS on all Folio tables under the NOBYPASSRLS role.</summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task FolioDbContextMigration_AppliesCleanlyAndEnforcesForcedTenantRlsUnderCadenceApp()
    {
        folioFixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        Guid tenantAlpha = Guid.CreateVersion7();
        Guid tenantBeta = Guid.CreateVersion7();
        Guid studyId = Guid.CreateVersion7();
        Guid siteId = Guid.CreateVersion7();
        Guid participantA = Guid.CreateVersion7();
        Guid participantB = Guid.CreateVersion7();

        await using (var adminConn = new NpgsqlConnection(folioFixture.AdminDatabaseConnectionString!))
        {
            await adminConn.OpenAsync(ct);

            await using (NpgsqlCommand rlsCmd = adminConn.CreateCommand())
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
                foreach ((string tableName, (bool enabled, bool forced)) in tables)
                {
                    if (string.Equals(tableName, "consumed_signature_tokens", StringComparison.Ordinal)
                        || string.Equals(tableName, "__EFMigrationsHistory", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    enabled.Should().BeTrue($"table folio.{tableName} must enable RLS");
                    forced.Should().BeTrue($"table folio.{tableName} must force RLS");
                }
            }

            await using NpgsqlCommand seedCmd = adminConn.CreateCommand();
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

        await using var appConn = new NpgsqlConnection(folioFixture.RlsConnectionString!);
        await appConn.OpenAsync(ct);

        // Unbound session sees 0 rows.
        await using (NpgsqlCommand unboundCmd = appConn.CreateCommand())
        {
            unboundCmd.CommandText = "SELECT COUNT(*) FROM folio.folio_form_records WHERE study_key = @study";
            unboundCmd.Parameters.AddWithValue("study", studyId);
            ((long)(await unboundCmd.ExecuteScalarAsync(ct))!).Should().Be(0);
        }

        // Session bound to tenantAlpha sees ONLY tenantAlpha's row.
        await using (NpgsqlCommand bindCmd = appConn.CreateCommand())
        {
            bindCmd.CommandText = "SELECT pg_catalog.set_config('cadence.tenant_id', @tenantAText, false);";
            bindCmd.Parameters.AddWithValue("tenantAText", tenantAlpha.ToString("D"));
            await bindCmd.ExecuteNonQueryAsync(ct);
        }

        await using NpgsqlCommand alphaCmd = appConn.CreateCommand();
        alphaCmd.CommandText = "SELECT COUNT(*) FROM folio.folio_form_records WHERE study_key = @study;";
        alphaCmd.Parameters.AddWithValue("study", studyId);
        ((long)(await alphaCmd.ExecuteScalarAsync(ct))!).Should().Be(1);
    }

    /// <summary>Verifies POST /api/v1/kernel/enrollments/{id}/status transitions Screening to Enrolled and clears FinalDatabaseLock blocker.</summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-TX-1")]
    public async Task KernelChangeEnrollmentStatusEndpoint_TransitionsScreeningToEnrolledAndClearsFinalDatabaseLockBlocker()
    {
        kernelFixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var scenario = new FolioEcrfScenario(kernelFixture);
        string tenantCode = $"T-FOL-{Guid.CreateVersion7():N}"[..16];
        TenantId tenant = TenantId.New();
        await scenario.OkAsync(
            new ProvisionTenant(tenant, tenantCode, "Folio enrollment sync tenant", FolioEcrfScenario.Key(), FolioEcrfScenario.Reason),
            ct);
        (_, StudyId study) = await scenario.NewStudyAsync(tenant, ct);
        StudySiteId site = await scenario.AddStudySiteAsync(tenant, study, ct);
        ParticipantId participant = ParticipantId.New();
        EnrollmentId enrollment = EnrollmentId.New();
        DateTimeOffset now = kernelFixture.Clock.UtcNow;
        DateTimeOffset screenedAt = now.AddMinutes(-5);

        await scenario.OkAsync(new RegisterParticipant(tenant, participant, FolioEcrfScenario.Key(), "Register participant"), ct);
        await scenario.OkAsync(
            new ScreenParticipant(tenant, enrollment, participant, site, SubjectCode.From("SUBJ-PG-01"), screenedAt, FolioEcrfScenario.Key(), "Initial screening"),
            ct);

        string dmActor = "dm@folio-sync.test";
        await scenario.OkAsync(
            new IssueGrant(tenant, GrantId.New(), Actor.Person(dmActor), "enrollment.change_status", null, AuthorityScope.Study(study), now, null, false, FolioEcrfScenario.Key(), "Grant enrollment transition"),
            ct);
        await scenario.OkAsync(
            new IssueGrant(tenant, GrantId.New(), Actor.Person(dmActor), "lock.read", null, AuthorityScope.Study(study), now, null, false, FolioEcrfScenario.Key(), "Grant lock readiness read"),
            ct);

        await using var host = new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment("Development")
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", kernelFixture.ConnectionString));

        using HttpClient client = host.CreateSignedClient(new GatewayIdentity(dmActor, ["data_manager"], [], TenantId: tenantCode));

        string studyRef = NodeRef.For(study).ToString();

        HttpResponseMessage beforeRes = await client.GetAsync(
            $"/api/v1/kernel/studies/{studyRef}/locks/readiness?scope_ref={Uri.EscapeDataString(studyRef)}&milestone=FinalDatabaseLock",
            ct);
        beforeRes.StatusCode.Should().Be(HttpStatusCode.OK);
        KernelLockReadinessResponse? before = await beforeRes.Content.ReadFromJsonAsync<KernelLockReadinessResponse>(SnakeCaseJson, ct);
        before!.ReadyForLock.Should().BeFalse();
        before.ScreeningEnrollmentCount.Should().Be(1);

        using var statusReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/kernel/enrollments/{enrollment.Value:D}/status")
        {
            Content = JsonContent.Create(
                new KernelChangeEnrollmentStatusRequest("Enrolled", now.AddMinutes(-1)),
                options: SnakeCaseJson),
        };
        statusReq.Headers.TryAddWithoutValidation("Idempotency-Key", FolioEcrfScenario.Key());
        statusReq.Headers.TryAddWithoutValidation("X-Change-Reason", "Eligibility verified in Folio");

        HttpResponseMessage statusRes = await client.SendAsync(statusReq, ct);
        statusRes.StatusCode.Should().Be(HttpStatusCode.OK);
        KernelEnrollmentStateResponse? updated = await statusRes.Content.ReadFromJsonAsync<KernelEnrollmentStateResponse>(SnakeCaseJson, ct);
        updated!.EnrollmentStatus.Should().Be("Enrolled");
        updated.EnrollmentNumber.Should().Be(1);

        HttpResponseMessage afterRes = await client.GetAsync(
            $"/api/v1/kernel/studies/{studyRef}/locks/readiness?scope_ref={Uri.EscapeDataString(studyRef)}&milestone=FinalDatabaseLock",
            ct);
        afterRes.StatusCode.Should().Be(HttpStatusCode.OK);
        KernelLockReadinessResponse? after = await afterRes.Content.ReadFromJsonAsync<KernelLockReadinessResponse>(SnakeCaseJson, ct);
        after!.ScreeningEnrollmentCount.Should().Be(0);
    }
}
