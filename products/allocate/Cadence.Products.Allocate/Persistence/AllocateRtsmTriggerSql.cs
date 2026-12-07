using System.Collections.Generic;
using System.Text;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>PostgreSQL <c>23000</c> append-only triggers for immutable Allocate governance and custody tables.</summary> // deid-ignore
public static class AllocateRtsmTriggerSql
{
    public static readonly IReadOnlyList<string> AppendOnlyTables =
    [
        "randomization_allocations",
        "ip_kit_reconciliation_batches",
        "ip_kit_reconciliation_certificates",
        "cgt_milestone_events",
        "cgt_bedside_verifications",
        "cgt_destruction_certificates"
    ];

    public static string EnableTriggersSql()
    {
        var sb = new StringBuilder();
        sb.AppendLine(
            """
            CREATE OR REPLACE FUNCTION allocate.reject_rtsm_append_only_mutation()
            RETURNS trigger
            LANGUAGE plpgsql
            AS $$
            BEGIN
                RAISE EXCEPTION 'Allocate table %.% is append-only (UPDATE/DELETE prohibited by GxP immutability).',
                    TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = '23000';
            END;
            $$;
            """);

        foreach (string table in AppendOnlyTables)
        {
            sb.AppendLine(
                $"""
                DROP TRIGGER IF EXISTS trg_{table}_immutable ON allocate."{table}";
                CREATE TRIGGER trg_{table}_immutable
                BEFORE UPDATE OR DELETE ON allocate."{table}"
                FOR EACH ROW
                EXECUTE FUNCTION allocate.reject_rtsm_append_only_mutation();
                """);
        }

        return sb.ToString();
    }

    public static string DisableTriggersSql()
    {
        var sb = new StringBuilder();
        foreach (string table in AppendOnlyTables)
        {
            sb.AppendLine($"DROP TRIGGER IF EXISTS trg_{table}_immutable ON allocate.\"{table}\";");
        }

        sb.AppendLine("DROP FUNCTION IF EXISTS allocate.reject_rtsm_append_only_mutation();");
        return sb.ToString();
    }
}
