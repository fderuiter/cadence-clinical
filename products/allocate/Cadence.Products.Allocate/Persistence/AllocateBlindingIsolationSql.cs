using System;
using System.Collections.Generic;
using System.Text;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>
/// PostgreSQL DDL helpers enforcing dedicated blinding role isolation (<c>cadence_allocate_role</c>),
/// <c>RESTRICTIVE</c> RLS blinding policies, and insert-only immutability triggers in schema <c>allocate</c>.
/// </summary>
public static class AllocateBlindingIsolationSql
{
    public const string AllocateRoleName = "cadence_allocate_role";

    public const string BlindingScopeSetting = "cadence.blinding_scope";

    public const string BlindingScopeValue = "allocate";

    public static readonly IReadOnlyList<string> NonAllocateRuntimeRoles =
    [
        "cadence_app",
        "cadence_platform_app",
        "cadence_folio_role",
        "cadence_atlas_role",
        "cadence_beacon_role",
        "cadence_assure_role",
        "cadence_workspace_role",
        "cadence_blueprint_role",
        "cadence_vigil_role",
        "cadence_lens_role",
    ];

    /// <summary>
    /// Returns idempotent PostgreSQL DDL creating <c>cadence_allocate_role</c> (when permitted),
    /// revoking all access from <c>PUBLIC</c> and non-Allocate runtime roles, and granting
    /// schema/table/sequence access exclusively to <c>cadence_allocate_role</c>.
    /// </summary>
    public static string EnableBlindingRoleBarrierSql()
    {
        var sb = new StringBuilder();
        sb.AppendLine("DO $$");
        sb.AppendLine("DECLARE");
        sb.AppendLine("    v_can_create_role boolean;");
        sb.AppendLine("BEGIN");
        sb.AppendLine("    SELECT (rolcreaterole OR rolsuper) INTO v_can_create_role");
        sb.AppendLine("    FROM pg_catalog.pg_roles");
        sb.AppendLine("    WHERE rolname = current_user;");
        sb.AppendLine();
        sb.AppendLine($"    IF COALESCE(v_can_create_role, false) AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = '{AllocateRoleName}') THEN");
        sb.AppendLine("        BEGIN");
        sb.AppendLine($"            CREATE ROLE \"{AllocateRoleName}\" NOLOGIN NOSUPERUSER NOBYPASSRLS;");
        sb.AppendLine("        EXCEPTION");
        sb.AppendLine("            WHEN duplicate_object OR unique_violation THEN");
        sb.AppendLine("                NULL;");
        sb.AppendLine("        END;");
        sb.AppendLine("    END IF;");
        sb.AppendLine();
        sb.AppendLine("    REVOKE ALL ON SCHEMA \"allocate\" FROM PUBLIC;");
        sb.AppendLine("    REVOKE ALL ON ALL TABLES IN SCHEMA \"allocate\" FROM PUBLIC;");
        sb.AppendLine("    REVOKE ALL ON ALL SEQUENCES IN SCHEMA \"allocate\" FROM PUBLIC;");
        sb.AppendLine("    ALTER DEFAULT PRIVILEGES IN SCHEMA \"allocate\" REVOKE ALL ON TABLES FROM PUBLIC;");

        foreach (string role in NonAllocateRuntimeRoles)
        {
            sb.AppendLine($"    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = '{role}') THEN");
            sb.AppendLine($"        REVOKE ALL ON SCHEMA \"allocate\" FROM \"{role}\";");
            sb.AppendLine($"        REVOKE ALL ON ALL TABLES IN SCHEMA \"allocate\" FROM \"{role}\";");
            sb.AppendLine($"        REVOKE ALL ON ALL SEQUENCES IN SCHEMA \"allocate\" FROM \"{role}\";");
            sb.AppendLine("    END IF;");
        }

        sb.AppendLine();
        sb.AppendLine($"    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = '{AllocateRoleName}') THEN");
        sb.AppendLine($"        GRANT USAGE ON SCHEMA \"allocate\" TO \"{AllocateRoleName}\";");
        sb.AppendLine($"        GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA \"allocate\" TO \"{AllocateRoleName}\";");
        sb.AppendLine($"        GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA \"allocate\" TO \"{AllocateRoleName}\";");
        sb.AppendLine("    END IF;");
        sb.AppendLine("END");
        sb.Append("$$;");
        return sb.ToString();
    }

    /// <summary>
    /// Returns idempotent PostgreSQL DDL attaching a <c>RESTRICTIVE</c> RLS blinding barrier policy
    /// to <c>allocate."&lt;table&gt;"</c> requiring membership in <c>cadence_allocate_role</c> and
    /// session setting <c>cadence.blinding_scope = 'allocate'</c>.
    /// </summary>
    public static string EnableRestrictiveBlindingRlsPolicy(string table)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        string safeTable = table.Trim();
        return $$"""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = '{{AllocateRoleName}}') THEN
                    DROP POLICY IF EXISTS allocate_blinding_role_barrier ON "allocate"."{{safeTable}}";
                    CREATE POLICY allocate_blinding_role_barrier
                        ON "allocate"."{{safeTable}}"
                        AS RESTRICTIVE
                        FOR ALL
                        USING (
                            pg_catalog.pg_has_role(current_user, '{{AllocateRoleName}}', 'MEMBER')
                            AND pg_catalog.current_setting('{{BlindingScopeSetting}}', true) = '{{BlindingScopeValue}}'
                        )
                        WITH CHECK (
                            pg_catalog.pg_has_role(current_user, '{{AllocateRoleName}}', 'MEMBER')
                            AND pg_catalog.current_setting('{{BlindingScopeSetting}}', true) = '{{BlindingScopeValue}}'
                        );
                END IF;
            END
            $$;
            """;
    }

    /// <summary>
    /// Returns PostgreSQL DDL dropping the <c>RESTRICTIVE</c> blinding policy from <c>allocate."&lt;table&gt;"</c>.
    /// </summary>
    public static string DisableRestrictiveBlindingRlsPolicy(string table)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        string safeTable = table.Trim();
        return $"DROP POLICY IF EXISTS allocate_blinding_role_barrier ON \"allocate\".\"{safeTable}\";";
    }

    public static readonly IReadOnlyList<string> ImmutableTables =
    [
        "allocate_randomization_allocations",
        "allocate_unblinding_events",
        "allocate_unblinding_attempts",
    ];

    /// <summary>
    /// Returns PostgreSQL DDL creating insert-only immutability triggers on
    /// <c>allocate_randomization_allocations</c>, <c>allocate_unblinding_events</c>,
    /// and <c>allocate_unblinding_attempts</c>.
    /// </summary>
    public static string EnableImmutabilityTriggersSql()
    {
        var sb = new StringBuilder();
        sb.AppendLine("CREATE OR REPLACE FUNCTION \"allocate\".enforce_insert_only_immutability()");
        sb.AppendLine("RETURNS trigger");
        sb.AppendLine("LANGUAGE plpgsql");
        sb.AppendLine("AS $$");
        sb.AppendLine("BEGIN");
        sb.AppendLine("    RAISE EXCEPTION 'Allocate table %.% is append-only and cannot be modified or deleted.',");
        sb.AppendLine("        TG_TABLE_SCHEMA, TG_TABLE_NAME");
        sb.AppendLine("        USING ERRCODE = '23000';");
        sb.AppendLine("END;");
        sb.AppendLine("$$;");

        foreach (string table in ImmutableTables)
        {
            string triggerName = TriggerNameFor(table);
            sb.AppendLine();
            sb.AppendLine("DO $$");
            sb.AppendLine("BEGIN");
            sb.AppendLine($"    IF to_regclass('\"allocate\".\"{table}\"') IS NOT NULL THEN");
            sb.AppendLine($"        DROP TRIGGER IF EXISTS {triggerName} ON \"allocate\".\"{table}\";");
            sb.AppendLine($"        CREATE TRIGGER {triggerName}");
            sb.AppendLine($"            BEFORE UPDATE OR DELETE ON \"allocate\".\"{table}\"");
            sb.AppendLine("            FOR EACH ROW");
            sb.AppendLine("            EXECUTE FUNCTION \"allocate\".enforce_insert_only_immutability();");
            sb.AppendLine("    END IF;");
            sb.AppendLine("END");
            sb.AppendLine("$$;");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Returns PostgreSQL DDL dropping the insert-only immutability triggers and helper function.
    /// </summary>
    public static string DisableImmutabilityTriggersSql()
    {
        var sb = new StringBuilder();
        for (int i = ImmutableTables.Count - 1; i >= 0; i--)
        {
            string table = ImmutableTables[i];
            sb.AppendLine("DO $$");
            sb.AppendLine("BEGIN");
            sb.AppendLine($"    IF to_regclass('\"allocate\".\"{table}\"') IS NOT NULL THEN");
            sb.AppendLine($"        DROP TRIGGER IF EXISTS {TriggerNameFor(table)} ON \"allocate\".\"{table}\";");
            sb.AppendLine("    END IF;");
            sb.AppendLine("END");
            sb.AppendLine("$$;");
        }

        sb.Append("DROP FUNCTION IF EXISTS \"allocate\".enforce_insert_only_immutability();");
        return sb.ToString();
    }

    private static string TriggerNameFor(string table) =>
        table switch
        {
            "allocate_randomization_allocations" => "trg_allocate_allocations_immutable",
            "allocate_unblinding_events" => "trg_allocate_unblinding_events_immutable",
            "allocate_unblinding_attempts" => "trg_allocate_unblinding_attempts_immutable",
            _ => $"trg_{table}_immutable",
        };
}
