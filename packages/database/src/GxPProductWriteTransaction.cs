using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Database;

/// <summary>
/// The single sanctioned audited write site for GxP product module contexts (ADR-PLATFORM-20261202-gxp-product-audited-write-transaction).
/// Product modules stage changes and never call <c>SaveChanges*</c> or commit themselves; this type saves the staged
/// change set through the GxP audit interceptor and commits it in one retry-safe transaction via
/// <see cref="CadenceTransactions.ExecuteInTransactionAsync{TResult}(DbContext, Func{CancellationToken, Task{TResult}}, System.Data.IsolationLevel, CancellationToken)"/>.
/// <c>DirectStateWriteSentinelTests</c> exempts exactly this type; any other new <c>SaveChanges*</c> site still fails the ratchet.
/// </summary>
public static class GxPProductWriteTransaction
{
    /// <summary>Stages an audited change, saves it, and commits it through the context's execution strategy.</summary>
    /// <typeparam name="TResult">Result produced by the staging delegate.</typeparam>
    /// <param name="db">Product module context that owns the staged rows.</param>
    /// <param name="stageChanges">Adds or modifies tracked rows; it may run again when the strategy retries.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static Task<TResult> PersistAuditedChangesAsync<TResult>(
        this DbContext db,
        Func<CancellationToken, Task<TResult>> stageChanges,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(stageChanges);
        return db.ExecuteInTransactionAsync(
            async ct =>
            {
                TResult result = await stageChanges(ct).ConfigureAwait(false);
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                return result;
            },
            cancellationToken: cancellationToken);
    }
}
