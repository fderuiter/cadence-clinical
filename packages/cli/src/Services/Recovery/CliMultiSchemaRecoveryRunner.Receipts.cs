using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Recovery;

using Npgsql;

namespace Cadence.Cli.Services.Recovery;

public static partial class CliMultiSchemaRecoveryRunner
{
    private const string ProductWriteReceiptsQualifiedTable = "\"kernel\".\"product_write_receipts\"";
    private const string HasBlindedProductWriteReceiptsProc = "kernel.has_blinded_product_write_receipts()";

    /// <summary>
    /// Reads durable <see cref="ProductWriteReceipt"/> rows for <paramref name="tenantId"/> from
    /// <c>kernel.product_write_receipts</c> via a pure single-table Native AOT Npgsql query, enforcing
    /// <c>cadence.tenant_id</c> and <c>allocate</c> blinding isolation (<c>CORE-NFR-704</c>).
    /// </summary>
    public static async Task<(List<ProductWriteReceipt> Receipts, bool BlindedReceiptsWithheld)>
        ReadDurableProductWriteReceiptsAsync(
            NpgsqlConnection connection,
            NpgsqlTransaction transaction,
            RecoveryCallerContext caller,
            TenantId tenantId,
            CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(caller);

        if (!await TableExistsAsync(connection, transaction, ProductWriteReceiptsQualifiedTable, cancellationToken)
            .ConfigureAwait(false))
        {
            return ([], false);
        }

        var receipts = new List<ProductWriteReceipt>();
        bool blindedReceiptsWithheld = false;

        await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        if (caller.CanAccessBlindedScope)
        {
            await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, AllocateSchemaName, cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            if (!caller.CanAccessBlindedScope
                && await FunctionExistsAsync(connection, transaction, HasBlindedProductWriteReceiptsProc, cancellationToken)
                    .ConfigureAwait(false))
            {
                await using var probeCmd = new NpgsqlCommand(
                    "SELECT kernel.has_blinded_product_write_receipts()",
                    connection,
                    transaction);
                object? scalar = await probeCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                blindedReceiptsWithheld = scalar is bool b && b;
            }

            const string sql = """
                SELECT tenant_id, schema_name, entity_name, entity_id, version_index, action, block_hash
                FROM kernel.product_write_receipts
                WHERE tenant_id = @tenant
                ORDER BY recorded_at_utc, schema_name, entity_name, entity_id, version_index, id
                """;
            await using var cmd = new NpgsqlCommand(sql, connection, transaction);
            cmd.Parameters.AddWithValue("tenant", tenantId.Value);
            await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                receipts.Add(new ProductWriteReceipt(
                    new TenantId(reader.GetGuid(0)),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetInt64(4),
                    reader.GetString(5),
                    reader.GetString(6)));
            }
        }
        finally
        {
            if (caller.CanAccessBlindedScope)
            {
                await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, string.Empty, cancellationToken)
                    .ConfigureAwait(false);
            }

            await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, string.Empty, cancellationToken)
                .ConfigureAwait(false);
        }

        return (receipts, blindedReceiptsWithheld);
    }

    /// <summary>
    /// Creates the single redacted fail-closed outcome emitted when a non-blinded caller reconciles a tenant with
    /// durable <c>allocate</c> product write receipts.
    /// </summary>
    public static ProductWriteReceiptReconciliationEntry CreateBlindedReceiptsWithheldOutcome(TenantId tenantId) =>
        new(tenantId, AllocateSchemaName, "[REDACTED]", "[REDACTED]", 0, false, RedactedBlindingAuthorityRequired);

    private static async Task<bool> FunctionExistsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string signature,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT to_regprocedure(@sig) IS NOT NULL", connection, transaction);
        cmd.Parameters.AddWithValue("sig", signature);
        object? scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return scalar is bool exists && exists;
    }
}
