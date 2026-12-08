using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.IntegrationTests.Database;
using Cadence.Products.Beacon.Persistence;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Beacon;

/// <summary>
/// Live PostgreSQL durability and forced tenant RLS verification for Beacon durable ePRO tables
/// under a per-test <c>NOSUPERUSER NOBYPASSRLS</c> role.
/// </summary>
public sealed class BeaconEproRlsPostgresTests(ThrowawayPostgresDatabase db) : IClassFixture<ThrowawayPostgresDatabase>
{
    [Fact]
    public async Task BeaconEproTables_EnforceForcedTenantRls_UnderNoBypassRlsRole()
    {
        db.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string adminConn = db.AdminDatabaseConnectionString!;

        // Ensure kernel.current_tenant_id() exists for Beacon RLS policies.
        await using (var setupConn = new NpgsqlConnection(adminConn))
        {
            await setupConn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                """
                CREATE SCHEMA IF NOT EXISTS "kernel";
                CREATE OR REPLACE FUNCTION "kernel".current_tenant_id() RETURNS uuid
                    LANGUAGE sql STABLE
                    AS $$ SELECT NULLIF(current_setting('cadence.current_tenant_id', true), '')::uuid $$;
                """,
                setupConn);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        DbContextOptions<BeaconDbContext> migrateOptions = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseNpgsql(adminConn, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName))
            .Options;

        await using (var migrateCtx = new BeaconDbContext(migrateOptions))
        {
            await migrateCtx.Database.MigrateAsync(ct);
        }

        string roleName = $"beacon_epro_rls_{Guid.NewGuid():N}"[..30];
        string rolePassword = System.Security.Cryptography.RandomNumberGenerator.GetHexString(32, lowercase: true);
        await using (var grantConn = new NpgsqlConnection(adminConn))
        {
            await grantConn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                $"""
                CREATE ROLE "{roleName}" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{rolePassword}';
                GRANT USAGE ON SCHEMA "kernel" TO "{roleName}";
                GRANT EXECUTE ON FUNCTION "kernel".current_tenant_id() TO "{roleName}";
                GRANT USAGE ON SCHEMA "beacon" TO "{roleName}";
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "beacon" TO "{roleName}";
                """,
                grantConn);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var tenantA = new ClinicalTenantId(Guid.CreateVersion7());
        var tenantB = new ClinicalTenantId(Guid.CreateVersion7());
        var studyId = new ClinicalStudyId(Guid.CreateVersion7());
        var participantId = new ClinicalParticipantId(Guid.CreateVersion7());
        DateTimeOffset now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

        await using (var seedCtx = new BeaconDbContext(migrateOptions))
        {
            foreach (ClinicalTenantId tid in new[] { tenantA, tenantB })
            {
                Guid winId = Guid.CreateVersion7();
                seedCtx.EproSubmissions.Add(new BeaconEproSubmission
                {
                    Id = winId,
                    TenantId = tid,
                    StudyKey = studyId,
                    ParticipantKey = participantId,
                    DiaryId = "DIARY-01",
                    IdempotencyKey = $"idem-{tid.Value:N}",
                    ConsentRevision = "v1.0",
                    DeviceTimestampUtc = now,
                    ServerTimestampUtc = now,
                    AnswersJson = "{\"score\":1}",
                    OfflineSyncMarkersJson = "{}",
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = "participant-01",
                    ReasonForChange = "RLS test seed",
                });
                seedCtx.EproQuarantinedSubmissions.Add(new BeaconEproQuarantinedSubmission
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tid,
                    StudyKey = studyId,
                    ParticipantKey = participantId,
                    DiaryId = "DIARY-02",
                    IdempotencyKey = $"idem-q-{tid.Value:N}",
                    DeviceTimestampUtc = now,
                    AnswersJson = "{}",
                    OriginalAnswersJson = "{}",
                    OfflineSyncMarkersJson = "{}",
                    ValidationErrorsJson = "[\"err\"]",
                    UpdatedAtUtc = now,
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = "participant-01",
                    ReasonForChange = "RLS test seed",
                });
                seedCtx.EproDefeatedSubmissions.Add(new BeaconEproDefeatedSubmission
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tid,
                    StudyKey = studyId,
                    ParticipantKey = participantId,
                    DiaryId = "DIARY-01",
                    IdempotencyKey = $"idem-d-{tid.Value:N}",
                    WinningSubmissionId = winId,
                    DeviceTimestampUtc = now.AddMinutes(-5),
                    AnswersJson = "{}",
                    OfflineSyncMarkersJson = "{}",
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = "participant-01",
                    ReasonForChange = "RLS test seed",
                });
            }

            await seedCtx.SaveChangesAsync(ct);
        }

        var roleBuilder = new NpgsqlConnectionStringBuilder(adminConn)
        {
            Username = roleName,
            Password = rolePassword,
        };

        await using var rlsConn = new NpgsqlConnection(roleBuilder.ConnectionString);
        await rlsConn.OpenAsync(ct);

        await using (var setTenant = new NpgsqlCommand("SELECT set_config('cadence.current_tenant_id', @tid, false);", rlsConn))
        {
            setTenant.Parameters.AddWithValue("tid", tenantA.Value.ToString("D"));
            await setTenant.ExecuteNonQueryAsync(ct);
        }

        foreach (string table in new[]
        {
            "beacon_epro_submissions",
            "beacon_epro_quarantined_submissions",
            "beacon_epro_defeated_submissions",
        })
        {
            await using var countCmd = new NpgsqlCommand($"SELECT COUNT(*) FROM \"beacon\".\"{table}\";", rlsConn);
            long visible = Convert.ToInt64(await countCmd.ExecuteScalarAsync(ct));
            visible.Should().Be(1, $"tenant A should see exactly 1 row in beacon.{table} under forced RLS");
        }
    }
}
