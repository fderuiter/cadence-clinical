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
    /// Returns <see langword="true"/> when at least one blinded (<c>allocate</c>) durable product write receipt
    /// exists for <paramref name="tenantId"/>, without exposing any identifiers, payloads, or row counts.
    /// </summary>
    Task<bool> HasBlindedReceiptsAsync(
        TenantId tenantId,
        CancellationToken cancellationToken = default);
}
