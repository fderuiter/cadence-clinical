using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
    /// Inspects <c>kernel.product_write_receipts</c> for <paramref name="tenantId"/> without loading receipt rows
    /// into memory, returning distinct visible schemas, whether blinded (<c>allocate</c>) receipts were withheld,
    /// and the earliest visible <c>recorded_at_utc</c> coverage start timestamp (<c>CORE-NFR-704</c>).
    /// </summary>
    public static async Task<(List<string> Schemas, bool BlindedReceiptsWithheld, DateTimeOffset? CoverageStartUtc)>
        InspectDurableProductWriteReceiptsAsync(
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
            return ([], false, null);
        }

        var schemas = new List<string>();
        bool blindedReceiptsWithheld = false;
        DateTimeOffset? coverageStartUtc = null;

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

            await using (var minCmd = new NpgsqlCommand(
                "SELECT MIN(recorded_at_utc) FROM kernel.product_write_receipts WHERE tenant_id = @tenant",
                connection,
                transaction))
            {
                minCmd.Parameters.AddWithValue("tenant", tenantId.Value);
                object? scalar = await minCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                if (scalar is DateTimeOffset dto)
                {
                    coverageStartUtc = dto.ToUniversalTime();
                }
                else if (scalar is DateTime dt)
                {
                    coverageStartUtc = new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc), TimeSpan.Zero);
                }
            }

            const string schemasSql = """
                SELECT DISTINCT schema_name
                FROM kernel.product_write_receipts
                WHERE tenant_id = @tenant
                ORDER BY schema_name
                """;
            await using var cmd = new NpgsqlCommand(schemasSql, connection, transaction);
            cmd.Parameters.AddWithValue("tenant", tenantId.Value);
            await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                schemas.Add(reader.GetString(0));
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

        return (schemas, blindedReceiptsWithheld, coverageStartUtc);
    }

    /// <summary>
    /// Streams durable <see cref="ProductWriteReceipt"/> rows for a single <paramref name="schemaName"/> and
    /// <paramref name="tenantId"/> in bounded keyset-paginated batches (<c>CORE-NFR-704</c>).
    /// </summary>
    public static IAsyncEnumerable<List<ProductWriteReceipt>> StreamDurableProductWriteReceiptsForSchemaAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RecoveryCallerContext caller,
        TenantId tenantId,
        string schemaName,
        int batchSize = IProductWriteReceiptReader.DefaultBatchSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaName);

        int effectiveBatchSize = batchSize > 0 ? batchSize : IProductWriteReceiptReader.DefaultBatchSize;
        return StreamDurableProductWriteReceiptsForSchemaCoreAsync(
            connection,
            transaction,
            caller,
            tenantId,
            schemaName,
            effectiveBatchSize,
            cancellationToken);
    }

    private static async IAsyncEnumerable<List<ProductWriteReceipt>> StreamDurableProductWriteReceiptsForSchemaCoreAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RecoveryCallerContext caller,
        TenantId tenantId,
        string schemaName,
        int effectiveBatchSize,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        if (caller.CanAccessBlindedScope)
        {
            await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, AllocateSchemaName, cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            DateTimeOffset? cursorRecordedAt = null;
            Guid? cursorId = null;

            while (true)
            {
                var batch = new List<ProductWriteReceipt>();
                string sql = cursorRecordedAt.HasValue
                    ? """
                      SELECT tenant_id, schema_name, entity_name, entity_id, version_index, action, block_hash, recorded_at_utc, id
                      FROM kernel.product_write_receipts
                      WHERE tenant_id = @tenant
                        AND schema_name = @schema_name
                        AND (recorded_at_utc, id) > (@cursor_recorded_at, @cursor_id)
                      ORDER BY recorded_at_utc, id
                      LIMIT @batch_size
                      """
                    : """
                      SELECT tenant_id, schema_name, entity_name, entity_id, version_index, action, block_hash, recorded_at_utc, id
                      FROM kernel.product_write_receipts
                      WHERE tenant_id = @tenant
                        AND schema_name = @schema_name
                      ORDER BY recorded_at_utc, id
                      LIMIT @batch_size
                      """;

                await using (var cmd = new NpgsqlCommand(sql, connection, transaction))
                {
                    cmd.Parameters.AddWithValue("tenant", tenantId.Value);
                    cmd.Parameters.AddWithValue("schema_name", schemaName);
                    cmd.Parameters.AddWithValue("batch_size", effectiveBatchSize);
                    if (cursorRecordedAt.HasValue && cursorId.HasValue)
                    {
                        cmd.Parameters.AddWithValue("cursor_recorded_at", cursorRecordedAt.Value);
                        cmd.Parameters.AddWithValue("cursor_id", cursorId.Value);
                    }

                    await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        batch.Add(new ProductWriteReceipt(
                            new TenantId(reader.GetGuid(0)),
                            reader.GetString(1),
                            reader.GetString(2),
                            reader.GetString(3),
                            reader.GetInt64(4),
                            reader.GetString(5),
                            reader.GetString(6)));
                        cursorRecordedAt = await reader.GetFieldValueAsync<DateTimeOffset>(7, cancellationToken).ConfigureAwait(false);
                        cursorId = reader.GetGuid(8);
                    }
                }

                if (batch.Count == 0)
                {
                    break;
                }

                yield return batch;

                if (batch.Count < effectiveBatchSize)
                {
                    break;
                }
            }
        }
        finally
        {
            if (caller.CanAccessBlindedScope)
            {
                await SetLocalSettingAsync(connection, transaction, BlindingScopeSetting, string.Empty, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            await SetLocalSettingAsync(connection, transaction, CliKernelAuditVerifier.TenantSetting, string.Empty, CancellationToken.None)
                .ConfigureAwait(false);
        }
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
