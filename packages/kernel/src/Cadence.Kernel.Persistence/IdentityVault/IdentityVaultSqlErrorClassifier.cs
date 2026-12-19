using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Persistence.Commands;

using Npgsql;

namespace Cadence.Kernel.Persistence.IdentityVault;

/// <summary>
/// Classifies IdentityVault PostgreSQL trigger/function SQL states (erased record, link conflict, or terminal
/// privacy disposition race) as <see cref="CommitOutcome.ConcurrencyConflict"/> so a retry re-reads the vault.
/// </summary>
internal sealed class IdentityVaultSqlErrorClassifier : IKernelSqlErrorClassifier
{
    public bool TryClassify(PostgresException exception, out CommitOutcome outcome)
    {
        if (exception.SqlState is IdentityVaultSql.ErasedSqlState
            or IdentityVaultSql.LinkConflictSqlState
            or IdentityVaultSql.DispositionTerminalSqlState)
        {
            outcome = CommitOutcome.ConcurrencyConflict;
            return true;
        }

        outcome = default;
        return false;
    }
}
