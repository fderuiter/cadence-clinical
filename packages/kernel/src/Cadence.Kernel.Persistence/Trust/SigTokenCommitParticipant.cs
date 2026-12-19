using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Security;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Trust;

/// <summary>
/// Enlists the ambient single-use Part 11 <see cref="ISigTokenTransactionParticipant"/> immediately before
/// <see cref="KernelCommandTransaction"/> commits its PostgreSQL transaction and marks it committed afterward.
/// </summary>
internal sealed class SigTokenCommitParticipant : IKernelTransactionCommitParticipant
{
    private const string EnlistedTokenItemKey = nameof(SigTokenCommitParticipant) + ".Token";

    public int Order => 10;

    public async Task BeforeTransactionCommitAsync(
        KernelTransactionCommitContext context,
        CancellationToken cancellationToken)
    {
        ISigTokenTransactionParticipant? sigToken = SigTokenTransactionAmbient.Current;
        if (sigToken is { IsCommitted: false })
        {
            await sigToken.EnlistBeforeCommitAsync(
                context.Db.Database.GetDbConnection(),
                context.DbTransaction,
                cancellationToken).ConfigureAwait(false);
            context.Items[EnlistedTokenItemKey] = sigToken;
        }
    }

    public void AfterCommit(KernelTransactionCommitContext context)
    {
        if (context.Items.TryGetValue(EnlistedTokenItemKey, out var value)
            && value is ISigTokenTransactionParticipant sigToken)
        {
            sigToken.MarkCommitted();
        }
    }
}
