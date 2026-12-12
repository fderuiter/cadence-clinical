using System;
using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Recovery;
using Cadence.Kernel.Security;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

namespace Cadence.Database;

/// <summary>
/// The single sanctioned audited write site for GxP product module contexts (ADR-PLATFORM-20261202-gxp-product-audited-write-transaction).
/// Product modules stage changes and never call <c>SaveChanges*</c> or commit themselves; this type enforces
/// monotonic recovery-epoch write-authority fencing (<see cref="IKernelWriteAuthorityGuard"/>), saves the staged
/// change set through the GxP audit interceptor, enlists any pending single-use <c>X-Sig-Token</c> consumption and
/// Core electronic signature receipt writes into the same relational transaction, and commits atomically via
/// <see cref="CadenceTransactions.ExecuteInTransactionAsync{TResult}(DbContext, Func{CancellationToken, Task{TResult}}, System.Data.IsolationLevel, CancellationToken)"/>.
/// <c>DirectStateWriteSentinelTests</c> exempts exactly this type; any other new <c>SaveChanges*</c> site still fails the ratchet.
/// </summary>
public static partial class GxPProductWriteTransaction
{
    private const string WriteAuthorityFencedSqlState = "KF001";

    [GeneratedRegex(@"active recovery epoch (?:is )?(?<epoch>\d+)\.", RegexOptions.CultureInvariant)]
    private static partial Regex ActiveEpochMessageRegex();

    /// <summary>Stages an audited change, enforces write-authority fencing, saves it, enlists pending signature writes, and commits through the execution strategy.</summary>
    /// <typeparam name="TResult">Result produced by the staging delegate.</typeparam>
    /// <param name="db">Product module context that owns the staged rows.</param>
    /// <param name="stageChanges">Adds or modifies tracked rows; it may run again when the strategy retries.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<TResult> PersistAuditedChangesAsync<TResult>(
        this DbContext db,
        Func<CancellationToken, Task<TResult>> stageChanges,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(stageChanges);

        ISigTokenTransactionParticipant? sigToken = SigTokenTransactionAmbient.Current;
        IKernelWriteAuthorityGuard? writeAuthorityGuard = WriteAuthorityGuardAmbient.Current ?? db.TryGetWriteAuthorityGuard();
        bool enlistedSigToken = false;
        TransactionWriteEnlistmentScope? committedScope = null;

        try
        {
            TResult result = await db.ExecuteInTransactionAsync(
                async ct =>
                {
                    enlistedSigToken = false;
                    var enlistmentScope = new TransactionWriteEnlistmentScope();
                    using IDisposable scopeLease = TransactionWriteEnlistmentAmbient.Push(enlistmentScope);

                    DbConnection? relationalConnection = null;
                    DbTransaction? relationalTransaction = null;
                    if (db.Database.IsRelational() && db.Database.CurrentTransaction is { } currentTx)
                    {
                        relationalConnection = db.Database.GetDbConnection();
                        relationalTransaction = currentTx.GetDbTransaction();

                        if (writeAuthorityGuard is not null)
                        {
                            await writeAuthorityGuard
                                .EnforceOnTransactionAsync(relationalConnection, relationalTransaction, ct)
                                .ConfigureAwait(false);
                        }
                    }

                    TResult stagedResult = await stageChanges(ct).ConfigureAwait(false);
                    await db.SaveChangesAsync(ct).ConfigureAwait(false);

                    if (relationalConnection is not null && relationalTransaction is not null)
                    {
                        if (sigToken is { IsCommitted: false })
                        {
                            await sigToken.EnlistBeforeCommitAsync(relationalConnection, relationalTransaction, ct).ConfigureAwait(false);
                            enlistedSigToken = true;
                        }

                        await enlistmentScope.FlushBeforeCommitAsync(relationalConnection, relationalTransaction, ct).ConfigureAwait(false);
                    }

                    committedScope = enlistmentScope;
                    return stagedResult;
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (enlistedSigToken)
            {
                sigToken?.MarkCommitted();
            }

            committedScope?.NotifyCommitted();
            return result;
        }
        catch (PostgresException ex) when (string.Equals(ex.SqlState, WriteAuthorityFencedSqlState, StringComparison.Ordinal))
        {
            throw new WriteAuthorityFencedException(
                writeAuthorityGuard?.HostEpoch ?? 0,
                ParseActiveDatabaseEpoch(ex),
                ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pgEx
            && string.Equals(pgEx.SqlState, WriteAuthorityFencedSqlState, StringComparison.Ordinal))
        {
            throw new WriteAuthorityFencedException(
                writeAuthorityGuard?.HostEpoch ?? 0,
                ParseActiveDatabaseEpoch(pgEx),
                pgEx);
        }
    }

    internal static long ParseActiveDatabaseEpoch(PostgresException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return ParseActiveDatabaseEpoch(exception.MessageText);
    }

    internal static long ParseActiveDatabaseEpoch(string? messageText)
    {
        if (string.IsNullOrWhiteSpace(messageText))
        {
            return -1;
        }

        Match match = ActiveEpochMessageRegex().Match(messageText);
        if (match.Success && long.TryParse(match.Groups["epoch"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long activeEpoch))
        {
            return activeEpoch;
        }

        return -1;
    }
}
