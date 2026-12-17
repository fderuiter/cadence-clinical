using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>
/// PostgreSQL DDL for <c>kernel.product_write_receipts</c> blinding isolation (<c>CORE-NFR-704</c>, <c>PLAT-UNIQUE-002</c>):
/// <list type="bullet">
///   <item>A <c>RESTRICTIVE</c> RLS policy ensuring non-blinded sessions can never read or insert <c>allocate</c> receipt rows.</item>
///   <item>A boolean-only <c>SECURITY DEFINER</c> existence probe (<c>has_blinded_product_write_receipts()</c>) scoped to <c>kernel.current_tenant_id()</c> so non-blinded recovery reconcilers can fail closed without exposing any <c>allocate</c> identifiers or counts.</item>
/// </list>
/// </summary>
internal static class ProductWriteReceiptSql
{
    /// <summary>Table name for durable product write receipts in the <c>kernel</c> schema.</summary>
    public const string TableName = "product_write_receipts";

    /// <summary>Transaction-local PostgreSQL GUC authorizing access to <c>allocate</c> blinded receipts.</summary>
    public const string BlindingScopeSetting = "cadence.blinding_scope";

    /// <summary>Blinded schema name protected by the <c>RESTRICTIVE</c> RLS barrier.</summary>
    public const string AllocateSchemaName = "allocate";

    /// <summary>Name of the <c>RESTRICTIVE</c> blinding RLS policy on <c>kernel.product_write_receipts</c>.</summary>
    public const string BlindingBarrierPolicy = "product_write_receipts_blinding_barrier";

    /// <summary>Name of the boolean-only blinded receipt existence probe function.</summary>
    public const string HasBlindedReceiptsFunction = "has_blinded_product_write_receipts";

    public static string EnableBlindingBarrier(string schema)
    {
        var s = SqlIdentifier.Quote(schema);
        var t = SqlIdentifier.Quote(TableName);
        var policy = SqlIdentifier.Quote(BlindingBarrierPolicy);
        var predicate = $"schema_name <> '{AllocateSchemaName}' OR NULLIF(pg_catalog.current_setting('{BlindingScopeSetting}', true), '') = '{AllocateSchemaName}'";
        return $$"""
            CREATE POLICY {{policy}} ON {{s}}.{{t}}
                AS RESTRICTIVE
                FOR ALL
                USING ({{predicate}})
                WITH CHECK ({{predicate}});

            CREATE OR REPLACE FUNCTION {{s}}.{{HasBlindedReceiptsFunction}}() RETURNS boolean
            LANGUAGE sql STABLE SECURITY DEFINER
            SET search_path = pg_catalog, pg_temp
            SET {{BlindingScopeSetting}} = '{{AllocateSchemaName}}'
            AS $fn$
                SELECT EXISTS (
                    SELECT 1
                    FROM {{s}}.{{t}}
                    WHERE tenant_id = {{s}}.current_tenant_id()
                      AND schema_name = '{{AllocateSchemaName}}'
                )
            $fn$;
            GRANT EXECUTE ON FUNCTION {{s}}.{{HasBlindedReceiptsFunction}}() TO PUBLIC;
            """;
    }

    public static string DisableBlindingBarrier(string schema)
    {
        var s = SqlIdentifier.Quote(schema);
        var t = SqlIdentifier.Quote(TableName);
        var policy = SqlIdentifier.Quote(BlindingBarrierPolicy);
        return $"""
            DROP FUNCTION IF EXISTS {s}.{HasBlindedReceiptsFunction}();
            DROP POLICY IF EXISTS {policy} ON {s}.{t};
            """;
    }
}

internal static class ProductWriteReceiptMigrationBuilderExtensions
{
    public static void EnableProductWriteReceiptBlindingBarrier(this MigrationBuilder migrationBuilder, string schema) =>
        migrationBuilder.Sql(ProductWriteReceiptSql.EnableBlindingBarrier(schema));

    public static void DisableProductWriteReceiptBlindingBarrier(this MigrationBuilder migrationBuilder, string schema) =>
        migrationBuilder.Sql(ProductWriteReceiptSql.DisableBlindingBarrier(schema));
}
