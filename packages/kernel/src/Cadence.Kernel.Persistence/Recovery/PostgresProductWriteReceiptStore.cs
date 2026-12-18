using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;

using Npgsql;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>
/// PostgreSQL implementation of <see cref="IProductWriteReceiptWriter"/> and <see cref="IProductWriteReceiptReader"/>
/// backed by <c>kernel.product_write_receipts</c> (<c>CORE-NFR-704</c>).
/// </summary>
internal sealed class PostgresProductWriteReceiptStore(
    KernelConnectionString connectionString,
    IClock? clock = null) : IProductWriteReceiptWriter, IProductWriteReceiptReader
{
    private readonly IClock _clock = clock ?? SystemClock.Instance;

    private const string InsertReceiptSql = """
        INSERT INTO kernel.product_write_receipts
            (id, tenant_id, schema_name, entity_name, entity_id, version_index, action, block_hash, recorded_at_utc)
        VALUES
            (@id, @tenant_id, @schema_name, @entity_name, @entity_id, @version_index, @action, @block_hash, @recorded_at_utc)
        ON CONFLICT (tenant_id, schema_name, entity_name, entity_id, version_index, block_hash) DO NOTHING
        """;

    private const string ReadTenantReceiptsSql = """
        SELECT tenant_id, schema_name, entity_name, entity_id, version_index, action, block_hash
        FROM kernel.product_write_receipts
        WHERE tenant_id = @tenant_id
        ORDER BY recorded_at_utc, schema_name, entity_name, entity_id, version_index, id
        """;

    private const string ReadDistinctSchemasSql = """
        SELECT DISTINCT schema_name
        FROM kernel.product_write_receipts
        WHERE tenant_id = @tenant_id
        ORDER BY schema_name
        """;

    private const string ReadSchemaBatchFirstSql = """
        SELECT tenant_id, schema_name, entity_name, entity_id, version_index, action, block_hash, recorded_at_utc, id
        FROM kernel.product_write_receipts
        WHERE tenant_id = @tenant_id
          AND schema_name = @schema_name
        ORDER BY recorded_at_utc, id
        LIMIT @batch_size
        """;

    private const string ReadSchemaBatchNextSql = """
        SELECT tenant_id, schema_name, entity_name, entity_id, version_index, action, block_hash, recorded_at_utc, id
        FROM kernel.product_write_receipts
        WHERE tenant_id = @tenant_id
          AND schema_name = @schema_name
          AND (recorded_at_utc, id) > (@cursor_recorded_at, @cursor_id)
        ORDER BY recorded_at_utc, id
        LIMIT @batch_size
        """;

    private const string ReadCoverageStartSql = """
        SELECT MIN(recorded_at_utc)
        FROM kernel.product_write_receipts
        WHERE tenant_id = @tenant_id
        """;

    private const string HasBlindedReceiptsSql = "SELECT kernel.has_blinded_product_write_receipts()";

    /// <inheritdoc />
    public async Task RecordReceiptsAsync(
        DbConnection connection,
        DbTransaction transaction,
        IReadOnlyList<ProductWriteReceipt> receipts,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(receipts);

        if (receipts.Count == 0)
        {
            return;
        }

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        string previousTenant = await ReadSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, cancellationToken)
            .ConfigureAwait(false);
        string previousBlinding = await ReadSettingAsync(connection, transaction, ProductWriteReceiptSql.BlindingScopeSetting, cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset recordedAtUtc = KernelTimestamps.ToStoredPrecision(_clock.UtcNow);
        foreach (ProductWriteReceipt receipt in receipts)
        {
            bool isBlinded = string.Equals(receipt.SchemaName, ProductWriteReceiptSql.AllocateSchemaName, StringComparison.Ordinal);
            await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, receipt.TenantId.Value.ToString("D"), cancellationToken)
                .ConfigureAwait(false);
            await SetLocalSettingAsync(
                connection,
                transaction,
                ProductWriteReceiptSql.BlindingScopeSetting,
                isBlinded ? ProductWriteReceiptSql.AllocateSchemaName : previousBlinding,
                cancellationToken).ConfigureAwait(false);

            await using DbCommand cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = InsertReceiptSql;
            AddParam(cmd, "id", Guid.CreateVersion7(recordedAtUtc));
            AddParam(cmd, "tenant_id", receipt.TenantId.Value);
            AddParam(cmd, "schema_name", receipt.SchemaName);
            AddParam(cmd, "entity_name", receipt.EntityName);
            AddParam(cmd, "entity_id", receipt.EntityId);
            AddParam(cmd, "version_index", receipt.VersionIndex);
            AddParam(cmd, "action", receipt.Action);
            AddParam(cmd, "block_hash", receipt.BlockHash);
            AddParam(cmd, "recorded_at_utc", recordedAtUtc);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // Restore caller transaction-local settings after all inserts succeed (rollback clears them on failure).
        await SetLocalSettingAsync(connection, transaction, ProductWriteReceiptSql.BlindingScopeSetting, previousBlinding, cancellationToken)
            .ConfigureAwait(false);
        await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, previousTenant, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProductWriteReceipt>> ReadForTenantAsync(
        TenantId tenantId,
        bool includeBlindedScope,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString.Value);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        if (includeBlindedScope)
        {
            await SetLocalSettingAsync(connection, transaction, ProductWriteReceiptSql.BlindingScopeSetting, ProductWriteReceiptSql.AllocateSchemaName, cancellationToken)
                .ConfigureAwait(false);
        }

        var receipts = new List<ProductWriteReceipt>();
        await using (var cmd = new NpgsqlCommand(ReadTenantReceiptsSql, connection, transaction))
        {
            cmd.Parameters.AddWithValue("tenant_id", tenantId.Value);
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

        if (includeBlindedScope)
        {
            await SetLocalSettingAsync(connection, transaction, ProductWriteReceiptSql.BlindingScopeSetting, string.Empty, cancellationToken)
                .ConfigureAwait(false);
        }

        await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, string.Empty, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return receipts;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ReadDistinctSchemasForTenantAsync(
        TenantId tenantId,
        bool includeBlindedScope,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString.Value);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        if (includeBlindedScope)
        {
            await SetLocalSettingAsync(connection, transaction, ProductWriteReceiptSql.BlindingScopeSetting, ProductWriteReceiptSql.AllocateSchemaName, cancellationToken)
                .ConfigureAwait(false);
        }

        var schemas = new List<string>();
        await using (var cmd = new NpgsqlCommand(ReadDistinctSchemasSql, connection, transaction))
        {
            cmd.Parameters.AddWithValue("tenant_id", tenantId.Value);
            await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                schemas.Add(reader.GetString(0));
            }
        }

        if (includeBlindedScope)
        {
            await SetLocalSettingAsync(connection, transaction, ProductWriteReceiptSql.BlindingScopeSetting, string.Empty, cancellationToken)
                .ConfigureAwait(false);
        }

        await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, string.Empty, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return schemas;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<IReadOnlyList<ProductWriteReceipt>> StreamBatchesForTenantSchemaAsync(
        TenantId tenantId,
        string schemaName,
        bool includeBlindedScope,
        int batchSize = IProductWriteReceiptReader.DefaultBatchSize,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaName);
        int effectiveBatchSize = batchSize > 0 ? batchSize : IProductWriteReceiptReader.DefaultBatchSize;

        await using var connection = new NpgsqlConnection(connectionString.Value);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        if (includeBlindedScope)
        {
            await SetLocalSettingAsync(connection, transaction, ProductWriteReceiptSql.BlindingScopeSetting, ProductWriteReceiptSql.AllocateSchemaName, cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            DateTimeOffset? cursorRecordedAt = null;
            Guid? cursorId = null;

            while (true)
            {
                var batch = new List<ProductWriteReceipt>();
                string sql = cursorRecordedAt.HasValue ? ReadSchemaBatchNextSql : ReadSchemaBatchFirstSql;
                await using (var cmd = new NpgsqlCommand(sql, connection, transaction))
                {
                    cmd.Parameters.AddWithValue("tenant_id", tenantId.Value);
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
            if (includeBlindedScope)
            {
                await SetLocalSettingAsync(connection, transaction, ProductWriteReceiptSql.BlindingScopeSetting, string.Empty, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, string.Empty, CancellationToken.None)
                .ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<DateTimeOffset?> ReadCoverageStartUtcAsync(
        TenantId tenantId,
        bool includeBlindedScope,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString.Value);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        if (includeBlindedScope)
        {
            await SetLocalSettingAsync(connection, transaction, ProductWriteReceiptSql.BlindingScopeSetting, ProductWriteReceiptSql.AllocateSchemaName, cancellationToken)
                .ConfigureAwait(false);
        }

        DateTimeOffset? coverageStart = null;
        await using (var cmd = new NpgsqlCommand(ReadCoverageStartSql, connection, transaction))
        {
            cmd.Parameters.AddWithValue("tenant_id", tenantId.Value);
            object? scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (scalar is DateTimeOffset dto)
            {
                coverageStart = dto.ToUniversalTime();
            }
            else if (scalar is DateTime dt)
            {
                coverageStart = new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc), TimeSpan.Zero);
            }
        }

        if (includeBlindedScope)
        {
            await SetLocalSettingAsync(connection, transaction, ProductWriteReceiptSql.BlindingScopeSetting, string.Empty, cancellationToken)
                .ConfigureAwait(false);
        }

        await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, string.Empty, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return coverageStart;
    }

    /// <inheritdoc />
    public async Task<bool> HasBlindedReceiptsAsync(
        TenantId tenantId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString.Value);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, tenantId.Value.ToString("D"), cancellationToken)
            .ConfigureAwait(false);

        bool hasBlinded;
        await using (var cmd = new NpgsqlCommand(HasBlindedReceiptsSql, connection, transaction))
        {
            object? scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            hasBlinded = scalar is bool b && b;
        }

        await SetLocalSettingAsync(connection, transaction, TenantIsolationSql.TenantSetting, string.Empty, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return hasBlinded;
    }

    private static async Task<string> ReadSettingAsync(
        DbConnection connection,
        DbTransaction transaction,
        string settingName,
        CancellationToken cancellationToken)
    {
        await using DbCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT COALESCE(pg_catalog.current_setting(@name, true), '')";
        AddParam(cmd, "name", settingName);
        object? scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return scalar as string ?? string.Empty;
    }

    private static async Task SetLocalSettingAsync(
        DbConnection connection,
        DbTransaction transaction,
        string settingName,
        string value,
        CancellationToken cancellationToken)
    {
        await using DbCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT pg_catalog.set_config(@name, @value, true)";
        AddParam(cmd, "name", settingName);
        AddParam(cmd, "value", value);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void AddParam(DbCommand cmd, string name, object value)
    {
        DbParameter param = cmd.CreateParameter();
        param.ParameterName = name;
        param.Value = value;
        cmd.Parameters.Add(param);
    }
}
