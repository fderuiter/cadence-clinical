using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Commands;

namespace Cadence.Kernel.Persistence.IdentityVault;

/// <summary>
/// Applies staged <c>IIdentityVaultWrite</c> operations inside <see cref="KernelCommandTransaction"/> after
/// <c>KernelDbContext.SaveChangesAsync</c> and before <see cref="CommitStage.VaultWritten"/> (ADR-2458).
/// </summary>
internal sealed class IdentityVaultCommitParticipant : IKernelTransactionCommitParticipant
{
    public int Order => 10;

    public async Task AfterSaveBeforeVaultFenceAsync(
        KernelTransactionCommitContext context,
        CancellationToken cancellationToken)
    {
        foreach (var write in context.VaultWrites)
        {
            await IdentityVaultSql.ApplyAsync(
                context.Db,
                write,
                context.Execution.RecordedAt,
                cancellationToken).ConfigureAwait(false);
        }
    }
}
