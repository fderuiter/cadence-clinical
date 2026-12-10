using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>
/// PostgreSQL DDL for monotonic recovery-epoch write-authority fencing (<c>CORE-FEAT-755</c>):
/// <list type="bullet">
///   <item>Forced RLS on <c>kernel.recovery_epochs</c> so every host can read the active epoch and append monotonic activations.</item>
///   <item>A <c>BEFORE INSERT</c> trigger on <c>kernel.recovery_epochs</c> guaranteeing <c>epoch_number = MAX(epoch_number) + 1</c> (SQLSTATE <see cref="NonMonotonicEpochSqlState"/>).</item>
///   <item>A <c>BEFORE INSERT</c> fencing trigger on <c>audit_entries</c>, <c>provenance_activities</c>, and <c>idempotency_records</c> rejecting any writer whose <see cref="WriterEpochSetting"/> does not match the active epoch (SQLSTATE <see cref="FencedSqlState"/>).</item>
/// </list>
/// </summary>
internal static class RecoveryEpochSql
{
    /// <summary>Transaction-local PostgreSQL GUC carrying the writer host's recovery epoch.</summary>
    public const string WriterEpochSetting = "cadence.writer_epoch";

    /// <summary>SQLSTATE raised by the database trigger when a stale writer attempts a write under a fenced epoch.</summary>
    public const string FencedSqlState = "KF001";

    /// <summary>SQLSTATE raised when a row inserted into <c>kernel.recovery_epochs</c> is not strictly monotonic.</summary>
    public const string NonMonotonicEpochSqlState = "KF002";

    /// <summary>Policy name on <c>kernel.recovery_epochs</c>.</summary>
    public const string RecoveryEpochPolicy = "recovery_epoch_control";

    /// <summary>Monotonicity trigger function name on <c>kernel.recovery_epochs</c>.</summary>
    public const string MonotonicFunctionName = "enforce_monotonic_recovery_epoch";

    /// <summary>Write-authority fencing trigger function name.</summary>
    public const string FencingFunctionName = "enforce_write_authority_epoch";

    /// <summary>Kernel tables guarded by the database-level epoch fencing trigger.</summary>
    public static readonly string[] FencedTables =
    [
        "audit_entries",
        "provenance_activities",
        "idempotency_records",
    ];

    public static string EnableControlTableRls(string schema)
    {
        var s = SqlIdentifier.Quote(schema);
        return $$"""
            ALTER TABLE {{s}}."recovery_epochs" ENABLE ROW LEVEL SECURITY;
            ALTER TABLE {{s}}."recovery_epochs" FORCE ROW LEVEL SECURITY;
            CREATE POLICY {{SqlIdentifier.Quote(RecoveryEpochPolicy)}} ON {{s}}."recovery_epochs"
                USING (true)
                WITH CHECK (true);
            """;
    }

    public static string DisableControlTableRls(string schema)
    {
        var s = SqlIdentifier.Quote(schema);
        return $$"""
            DROP POLICY IF EXISTS {{SqlIdentifier.Quote(RecoveryEpochPolicy)}} ON {{s}}."recovery_epochs";
            ALTER TABLE {{s}}."recovery_epochs" NO FORCE ROW LEVEL SECURITY;
            ALTER TABLE {{s}}."recovery_epochs" DISABLE ROW LEVEL SECURITY;
            """;
    }

    public static string CreateMonotonicGuard(string schema)
    {
        var s = SqlIdentifier.Quote(schema);
        return $$"""
            CREATE OR REPLACE FUNCTION {{s}}.{{MonotonicFunctionName}}() RETURNS trigger
            LANGUAGE plpgsql AS $fn$
            DECLARE
                expected_epoch bigint;
            BEGIN
                SELECT COALESCE(MAX(epoch_number), 0) + 1 INTO expected_epoch FROM {{s}}."recovery_epochs";
                IF NEW.epoch_number <> expected_epoch THEN
                    RAISE EXCEPTION 'Recovery epoch % must equal next monotonic epoch %.', NEW.epoch_number, expected_epoch
                        USING ERRCODE = '{{NonMonotonicEpochSqlState}}';
                END IF;
                RETURN NEW;
            END;
            $fn$;

            CREATE TRIGGER tr_recovery_epochs_monotonic
                BEFORE INSERT ON {{s}}."recovery_epochs"
                FOR EACH ROW
                EXECUTE FUNCTION {{s}}.{{MonotonicFunctionName}}();
            """;
    }

    public static string DropMonotonicGuard(string schema)
    {
        var s = SqlIdentifier.Quote(schema);
        return $"""
            DROP TRIGGER IF EXISTS tr_recovery_epochs_monotonic ON {s}."recovery_epochs";
            DROP FUNCTION IF EXISTS {s}.{MonotonicFunctionName}();
            """;
    }

    public static string CreateFencingFunction(string schema)
    {
        var s = SqlIdentifier.Quote(schema);
        return $$"""
            CREATE OR REPLACE FUNCTION {{s}}.{{FencingFunctionName}}() RETURNS trigger
            LANGUAGE plpgsql AS $fn$
            DECLARE
                active_epoch bigint;
                writer_epoch_text text;
                writer_epoch bigint;
            BEGIN
                SELECT COALESCE(MAX(epoch_number), 0) INTO active_epoch FROM {{s}}."recovery_epochs";
                IF active_epoch > 0 THEN
                    writer_epoch_text := NULLIF(pg_catalog.current_setting('{{WriterEpochSetting}}', true), '');
                    IF writer_epoch_text IS NULL THEN
                        RAISE EXCEPTION 'Write authority fenced: writer epoch is unset while active recovery epoch is %.', active_epoch
                            USING ERRCODE = '{{FencedSqlState}}';
                    END IF;
                    writer_epoch := writer_epoch_text::bigint;
                    IF writer_epoch <> active_epoch THEN
                        RAISE EXCEPTION 'Write authority fenced: writer epoch % does not match active recovery epoch %.', writer_epoch, active_epoch
                            USING ERRCODE = '{{FencedSqlState}}';
                    END IF;
                END IF;
                RETURN NEW;
            END;
            $fn$;
            """;
    }

    public static string DropFencingFunction(string schema) =>
        $"DROP FUNCTION IF EXISTS {SqlIdentifier.Quote(schema)}.{FencingFunctionName}();";

    public static string CreateFencingTrigger(string schema, string table)
    {
        var s = SqlIdentifier.Quote(schema);
        var t = SqlIdentifier.Quote(table);
        var triggerName = SqlIdentifier.Quote($"tr_{table}_write_authority_epoch");
        return $"""
            CREATE TRIGGER {triggerName}
                BEFORE INSERT ON {s}.{t}
                FOR EACH ROW
                EXECUTE FUNCTION {s}.{FencingFunctionName}();
            """;
    }

    public static string DropFencingTrigger(string schema, string table)
    {
        var s = SqlIdentifier.Quote(schema);
        var t = SqlIdentifier.Quote(table);
        var triggerName = SqlIdentifier.Quote($"tr_{table}_write_authority_epoch");
        return $"DROP TRIGGER IF EXISTS {triggerName} ON {s}.{t};";
    }
}

internal static class RecoveryEpochMigrationBuilderExtensions
{
    public static void EnableRecoveryEpochFencing(this MigrationBuilder migrationBuilder, string schema)
    {
        migrationBuilder.Sql(RecoveryEpochSql.EnableControlTableRls(schema));
        migrationBuilder.Sql(RecoveryEpochSql.CreateMonotonicGuard(schema));
        migrationBuilder.Sql(RecoveryEpochSql.CreateFencingFunction(schema));
        foreach (var table in RecoveryEpochSql.FencedTables)
        {
            migrationBuilder.Sql(RecoveryEpochSql.CreateFencingTrigger(schema, table));
        }
    }

    public static void DisableRecoveryEpochFencing(this MigrationBuilder migrationBuilder, string schema)
    {
        foreach (var table in RecoveryEpochSql.FencedTables)
        {
            migrationBuilder.Sql(RecoveryEpochSql.DropFencingTrigger(schema, table));
        }

        migrationBuilder.Sql(RecoveryEpochSql.DropFencingFunction(schema));
        migrationBuilder.Sql(RecoveryEpochSql.DropMonotonicGuard(schema));
        migrationBuilder.Sql(RecoveryEpochSql.DisableControlTableRls(schema));
    }
}
