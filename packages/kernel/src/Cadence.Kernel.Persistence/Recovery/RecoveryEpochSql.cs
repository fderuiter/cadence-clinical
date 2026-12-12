using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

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
            LANGUAGE plpgsql
            SECURITY DEFINER
            SET search_path = pg_catalog
            AS $fn$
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
                IF TG_OP = 'DELETE' THEN
                    RETURN OLD;
                END IF;
                RETURN NEW;
            END;
            $fn$;
            GRANT EXECUTE ON FUNCTION {{s}}.{{FencingFunctionName}}() TO PUBLIC;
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

    /// <summary>
    /// Returns idempotent PostgreSQL DDL attaching a <c>BEFORE INSERT OR UPDATE OR DELETE</c> write-authority epoch
    /// fencing trigger on <c>targetSchema.table</c> invoking <c>controlSchema.enforce_write_authority_epoch()</c>.
    /// Safe to re-run regardless of whether the target table has been migrated yet.
    /// </summary>
    public static string CreateSchemaFencingTrigger(string targetSchema, string table, string controlSchema = "kernel")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetSchema);
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(controlSchema);

        var ts = SqlIdentifier.Quote(targetSchema.Trim());
        var tt = SqlIdentifier.Quote(table.Trim());
        var cs = SqlIdentifier.Quote(controlSchema.Trim());
        var triggerName = SqlIdentifier.Quote($"tr_{table.Trim()}_write_authority_epoch");
        var qualifiedTable = $"{ts}.{tt}";
        var escapedTable = qualifiedTable.Replace("'", "''", StringComparison.Ordinal);
        var qualifiedFunc = $"{cs}.{FencingFunctionName}()";
        var escapedFunc = qualifiedFunc.Replace("'", "''", StringComparison.Ordinal);

        return $$"""
            DO $fencing$
            BEGIN
                IF to_regclass('{{escapedTable}}') IS NOT NULL
                   AND to_regprocedure('{{escapedFunc}}') IS NOT NULL THEN
                    DROP TRIGGER IF EXISTS {{triggerName}} ON {{qualifiedTable}};
                    CREATE TRIGGER {{triggerName}}
                        BEFORE INSERT OR UPDATE OR DELETE ON {{qualifiedTable}}
                        FOR EACH ROW
                        EXECUTE FUNCTION {{qualifiedFunc}};
                END IF;
            END
            $fencing$;
            """;
    }

    /// <summary>Returns idempotent PostgreSQL DDL dropping the write-authority fencing trigger from <c>targetSchema.table</c>.</summary>
    public static string DropSchemaFencingTrigger(string targetSchema, string table)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetSchema);
        ArgumentException.ThrowIfNullOrWhiteSpace(table);

        var ts = SqlIdentifier.Quote(targetSchema.Trim());
        var tt = SqlIdentifier.Quote(table.Trim());
        var triggerName = SqlIdentifier.Quote($"tr_{table.Trim()}_write_authority_epoch");
        var qualifiedTable = $"{ts}.{tt}";
        var escapedTable = qualifiedTable.Replace("'", "''", StringComparison.Ordinal);

        return $$"""
            DO $fencing$
            BEGIN
                IF to_regclass('{{escapedTable}}') IS NOT NULL THEN
                    DROP TRIGGER IF EXISTS {{triggerName}} ON {{qualifiedTable}};
                END IF;
            END
            $fencing$;
            """;
    }
}

/// <summary>
/// Public idempotent multi-schema <c>KF001</c> database trigger installer for <c>core.*</c> and all governed GxP
/// product schemas (<c>CORE-NFR-704</c>).
/// </summary>
public static class MultiSchemaRecoveryFencingSql
{
    /// <summary>All governed Core and product tables protected by the <c>KF001</c> write-authority epoch trigger.</summary>
    public static readonly IReadOnlyList<(string Schema, string Table)> GovernedTables =
    [
        ("core", "audit_log_entries"),
        ("core", "consumed_signature_tokens"),
        ("core", "electronic_signature_receipts"),
        ("allocate", "audit_log_entries"),
        ("assure", "audit_log_entries"),
        ("atlas", "audit_log_entries"),
        ("beacon", "audit_log_entries"),
        ("blueprint", "audit_log_entries"),
        ("folio", "audit_log_entries"),
        ("lens", "audit_log_entries"),
        ("vigil", "audit_log_entries"),
    ];

    /// <summary>Returns idempotent SQL updating <c>kernel.enforce_write_authority_epoch()</c> and attaching triggers to all present governed tables.</summary>
    public static string BuildInstallAllTriggersSql(string controlSchema = "kernel")
    {
        var sb = new StringBuilder();
        sb.AppendLine(RecoveryEpochSql.CreateFencingFunction(controlSchema));
        foreach (var (schema, table) in GovernedTables)
        {
            sb.AppendLine(RecoveryEpochSql.CreateSchemaFencingTrigger(schema, table, controlSchema));
        }

        return sb.ToString();
    }

    /// <summary>Returns idempotent SQL dropping multi-schema triggers from all present governed tables.</summary>
    public static string BuildDropAllTriggersSql()
    {
        var sb = new StringBuilder();
        for (int i = GovernedTables.Count - 1; i >= 0; i--)
        {
            var (schema, table) = GovernedTables[i];
            sb.AppendLine(RecoveryEpochSql.DropSchemaFencingTrigger(schema, table));
        }

        return sb.ToString();
    }

    /// <summary>Executes idempotent multi-schema <c>KF001</c> trigger installation against an admin/owner PostgreSQL connection.</summary>
    public static async Task EnsureInstalledAsync(
        string adminConnectionString,
        string controlSchema = "kernel",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adminConnectionString);
        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await EnsureInstalledAsync(connection, controlSchema, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Executes idempotent multi-schema <c>KF001</c> trigger installation on an open connection.</summary>
    public static async Task EnsureInstalledAsync(
        DbConnection connection,
        string controlSchema = "kernel",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = BuildInstallAllTriggersSql(controlSchema);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies that every governed Core and product table currently present in PostgreSQL has its enabled
    /// <c>KF001</c> write-authority epoch fencing trigger installed. Returns any missing <c>schema.table</c>
    /// entries in ordinal order (empty when all present governed tables are fenced).
    /// </summary>
    public static async Task<IReadOnlyList<string>> FindUnfencedGovernedTablesAsync(
        string connectionString,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return await FindUnfencedGovernedTablesAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies that every governed Core and product table currently present in PostgreSQL has its enabled
    /// <c>KF001</c> write-authority epoch fencing trigger installed on an open connection.
    /// </summary>
    public static async Task<IReadOnlyList<string>> FindUnfencedGovernedTablesAsync(
        DbConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        const string sql = """
            SELECT t.schema_name || '.' || t.table_name
            FROM unnest(@schemas::text[], @tables::text[]) AS t(schema_name, table_name)
            JOIN pg_catalog.pg_namespace n ON n.nspname = t.schema_name
            JOIN pg_catalog.pg_class c
                ON c.relnamespace = n.oid
               AND c.relname = t.table_name
               AND c.relkind IN ('r', 'p')
            WHERE NOT EXISTS (
                SELECT 1
                FROM pg_catalog.pg_trigger tr
                WHERE tr.tgrelid = c.oid
                  AND tr.tgname = 'tr_' || t.table_name || '_write_authority_epoch'
                  AND NOT tr.tgisinternal
                  AND tr.tgenabled <> 'D'
            )
            ORDER BY t.schema_name, t.table_name;
            """;

        var schemas = new string[GovernedTables.Count];
        var tables = new string[GovernedTables.Count];
        for (int i = 0; i < GovernedTables.Count; i++)
        {
            schemas[i] = GovernedTables[i].Schema;
            tables[i] = GovernedTables[i].Table;
        }

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        var schemasParam = cmd.CreateParameter();
        schemasParam.ParameterName = "schemas";
        schemasParam.Value = schemas;
        cmd.Parameters.Add(schemasParam);

        var tablesParam = cmd.CreateParameter();
        tablesParam.ParameterName = "tables";
        tablesParam.Value = tables;
        cmd.Parameters.Add(tablesParam);

        var missing = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            missing.Add(await reader.GetFieldValueAsync<string>(0, cancellationToken).ConfigureAwait(false));
        }

        return missing;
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
