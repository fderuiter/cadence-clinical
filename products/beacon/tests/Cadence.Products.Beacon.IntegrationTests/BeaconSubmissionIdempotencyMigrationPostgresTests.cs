using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Products.Beacon.Persistence;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// Runs <c>ScopeSubmissionIdempotencyToStudy</c> up and down over a populated database
/// (ADR-COMPLIANCE-20261227-beacon-study-scoped-submission-idempotency): stored rows are never changed or dropped, and
/// rows that break a unique index stop the migration with nothing applied.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconSubmissionIdempotencyMigrationPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private const string Previous = "20261217210154_AddBeaconConsentDisclosureAuditRecords";
    private const string Target = "20261227033347_ScopeSubmissionIdempotencyToStudy";

    private static readonly Guid Tenant = Guid.CreateVersion7();
    private static readonly Guid Participant = Guid.CreateVersion7();
    private static readonly Guid StudyA = Guid.CreateVersion7();
    private static readonly Guid StudyB = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExistingRows_SurviveTheMigrationUnchanged_AndConflictingRowsStopIt()
    {
        database.SkipIfUnavailable();
        await ExecuteAsync(
            """
            CREATE SCHEMA IF NOT EXISTS "kernel";
            CREATE OR REPLACE FUNCTION "kernel".current_tenant_id() RETURNS uuid LANGUAGE sql STABLE
                AS $$ SELECT NULLIF(current_setting('cadence.current_tenant_id', true), '')::uuid $$;
            """);
        await MigrateAsync(Previous);
        await InsertEproAsync(StudyA, "key-1");
        await InsertEproAsync(StudyB, "key-2");
        await InsertReceiptAsync(StudyA, "offline-1");
        await InsertReceiptAsync(StudyB, "offline-1");
        await InsertRequirementAsync(StudyA, "ICF-MAIN");
        await InsertRequirementAsync(StudyA, "ICF-ADDENDUM");

        // The database never enforced either rule, so a duplicate could be stored. It is reported, not dropped.
        string originalIndexes = await IndexesAsync();
        foreach ((string table, Func<Task<Guid>> insertDuplicate) in new (string, Func<Task<Guid>>)[]
        {
            ("beacon_offline_submission_receipts", () => InsertReceiptAsync(StudyA, "offline-1")),
            ("beacon_reconsent_requirements", () => InsertRequirementAsync(StudyA, "ICF-MAIN")),
        })
        {
            Guid duplicate = await insertDuplicate();
            string withDuplicate = await FingerprintAsync();
            await ExpectUniqueViolationAsync(Target);
            (await FingerprintAsync()).Should().Be(withDuplicate);
            (await IndexesAsync()).Should().Be(originalIndexes, "a refused migration leaves the schema as it was");
            (await AppliedAsync()).Should().Be(Previous);
            await ExecuteAsync($"DELETE FROM beacon.{table} WHERE \"Id\" = '{duplicate}'");
        }

        string before = await FingerprintAsync();
        await MigrateAsync(Target);
        (await FingerprintAsync()).Should().Be(before);

        await MigrateAsync(Previous);
        (await FingerprintAsync()).Should().Be(before);
        await MigrateAsync(Target);

        // Two studies can now share a key. Rolling back would have to drop one of the submissions, so it is refused.
        await InsertEproAsync(StudyB, "key-1");
        string shared = await FingerprintAsync();
        await ExpectUniqueViolationAsync(Previous);
        (await FingerprintAsync()).Should().Be(shared);
        (await AppliedAsync()).Should().Be(Target);
    }

    private async Task ExpectUniqueViolationAsync(string target)
    {
        Func<Task> migrate = () => MigrateAsync(target);
        (await migrate.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
    }

    private async Task MigrateAsync(string target)
    {
        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseNpgsql(
                database.AdminDatabaseConnectionString,
                static npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName))
            .Options;
        await using var db = new BeaconDbContext(options);
        await db.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    private async Task<Guid> InsertEproAsync(Guid study, string key) => await InsertAsync(
        "beacon_epro_submissions",
        """
        "DiaryId", "IdempotencyKey", "ConsentRevision", "DeviceTimestampUtc", "ServerTimestampUtc", "AnswersJson",
        "OfflineSyncMarkersJson", "SyncStatus"
        """,
        $"'diary', '{key}', 'v1.0', now(), now(), '{{}}', '{{}}', 'ACCEPTED'",
        study);

    private async Task<Guid> InsertReceiptAsync(Guid study, string key) => await InsertAsync(
        "beacon_offline_submission_receipts",
        "\"IdempotencyKey\", \"ConsentRevision\", \"PayloadHash\", \"Locale\", \"CapturedAtUtc\", \"ConfirmedAtUtc\"",
        $"'{key}', 'v1.0', 'hash', 'en-US', now(), now()",
        study);

    private async Task<Guid> InsertRequirementAsync(Guid study, string form) => await InsertAsync(
        "beacon_reconsent_requirements",
        "\"TemplateCode\", \"RequiredRevision\", \"IsSatisfied\", \"RequestedAtUtc\"",
        $"'{form}', 'v2.0', false, now()",
        study);

    private async Task<Guid> InsertAsync(string table, string columns, string values, Guid study)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            $"""
            INSERT INTO beacon.{table} ("Id", tenant_id, study_key, participant_key, {columns},
                                        "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
            VALUES ('{id}', '{Tenant}', '{study}', '{Participant}', {values}, now(), 'seed', 'Seeded before the migration', 1)
            """);
        return id;
    }

    private Task<string> FingerprintAsync() => ScalarAsync(
        """
        SELECT count(*) || ':' || md5(string_agg(stored, '|' ORDER BY stored)) FROM (
            SELECT e::text AS stored FROM beacon.beacon_epro_submissions e
            UNION ALL SELECT r::text FROM beacon.beacon_offline_submission_receipts r
            UNION ALL SELECT q::text FROM beacon.beacon_reconsent_requirements q) AS all_rows
        """);

    private Task<string> IndexesAsync() =>
        ScalarAsync("SELECT string_agg(indexdef, '|' ORDER BY indexdef) FROM pg_indexes WHERE schemaname = 'beacon'");

    private Task<string> AppliedAsync() => ScalarAsync("SELECT max(\"MigrationId\") FROM beacon.\"__EFMigrationsHistory\"");

    private async Task<string> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(database.AdminDatabaseConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(database.AdminDatabaseConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
