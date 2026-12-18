using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Beacon.Persistence;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// Live PostgreSQL durability and forced tenant RLS verification for Beacon durable ePRO tables
/// under a per-test <c>NOSUPERUSER NOBYPASSRLS</c> role.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconEproRlsPostgresTests(BeaconPostgresFixture fixture) : IClassFixture<BeaconPostgresFixture>
{
    [Fact]
    public async Task BeaconEproTables_EnforceForcedTenantRls_UnderNoBypassRlsRole()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string adminConn = fixture.AdminDatabaseConnectionString!;

        DbContextOptions<BeaconDbContext> migrateOptions = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseNpgsql(adminConn, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName))
            .Options;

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

        await using var rlsConn = new NpgsqlConnection(fixture.RlsConnectionString!);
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
