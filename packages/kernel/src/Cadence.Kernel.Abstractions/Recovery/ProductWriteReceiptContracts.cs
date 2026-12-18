using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Recovery;

/// <summary>
/// Persists durable <see cref="ProductWriteReceipt"/> rows atomically inside an active relational
/// <see cref="DbTransaction"/> (<c>CORE-NFR-704</c>).
/// </summary>
public interface IProductWriteReceiptWriter
{
    /// <summary>
    /// Enlists idempotent inserts of <paramref name="receipts"/> into <c>kernel.product_write_receipts</c> on the
    /// caller's active <paramref name="connection"/> and <paramref name="transaction"/> so clinical mutations,
    /// audit entries, and write receipts commit or roll back atomically.
    /// </summary>
    Task RecordReceiptsAsync(
        DbConnection connection,
        DbTransaction transaction,
        IReadOnlyList<ProductWriteReceipt> receipts,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads tenant-scoped durable <see cref="ProductWriteReceipt"/> rows from <c>kernel.product_write_receipts</c>
/// with PostgreSQL Tenant RLS and <c>allocate</c> blinding-scope enforcement (<c>CORE-NFR-704</c>).
/// </summary>
public interface IProductWriteReceiptReader
{
    /// <summary>Default keyset-paginated batch size used when streaming durable receipts per schema.</summary>
    public const int DefaultBatchSize = 1000;

    /// <summary>
    /// Reads all durable product write receipts for <paramref name="tenantId"/> visible under the caller's blinding
    /// scope. When <paramref name="includeBlindedScope"/> is <see langword="false"/>, <c>cadence.blinding_scope</c>
    /// is never set so PostgreSQL <c>RESTRICTIVE</c> RLS withholds all <c>allocate</c> rows.
    /// </summary>
    Task<IReadOnlyList<ProductWriteReceipt>> ReadForTenantAsync(
        TenantId tenantId,
        bool includeBlindedScope,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the distinct schema names that have at least one visible durable product write receipt for
    /// <paramref name="tenantId"/>, ordered ordinally, without loading receipt rows into memory.
    /// </summary>
    Task<IReadOnlyList<string>> ReadDistinctSchemasForTenantAsync(
        TenantId tenantId,
        bool includeBlindedScope,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams durable product write receipts for a single <paramref name="schemaName"/> and
    /// <paramref name="tenantId"/> in bounded keyset-paginated batches so reconciliation memory stays flat
    /// regardless of study write volume.
    /// </summary>
    IAsyncEnumerable<IReadOnlyList<ProductWriteReceipt>> StreamBatchesForTenantSchemaAsync(
        TenantId tenantId,
        string schemaName,
        bool includeBlindedScope,
        int batchSize = DefaultBatchSize,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the earliest visible <c>recorded_at_utc</c> timestamp in <c>kernel.product_write_receipts</c> for
    /// <paramref name="tenantId"/> (or <see langword="null"/> if no visible receipts exist), indicating the lower
    /// bound of post-upgrade product write-receipt ledger coverage.
    /// </summary>
    Task<DateTimeOffset?> ReadCoverageStartUtcAsync(
        TenantId tenantId,
        bool includeBlindedScope,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns <see langword="true"/> when at least one blinded (<c>allocate</c>) durable product write receipt
    /// exists for <paramref name="tenantId"/>, without exposing any identifiers, payloads, or row counts.
    /// </summary>
    Task<bool> HasBlindedReceiptsAsync(
        TenantId tenantId,
        CancellationToken cancellationToken = default);
}
