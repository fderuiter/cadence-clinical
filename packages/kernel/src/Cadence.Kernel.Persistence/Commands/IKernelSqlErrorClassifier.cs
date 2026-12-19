using Cadence.Kernel.Application.Commands;

using Npgsql;

namespace Cadence.Kernel.Persistence.Commands;

/// <summary>
/// Maps domain-specific PostgreSQL <see cref="PostgresException"/> SQL states raised inside
/// <see cref="KernelCommandTransaction.CommitAsync"/> to a <see cref="CommitOutcome"/> without hardcoding
/// domain SQL-state catches inside <see cref="KernelCommandTransaction"/>.
/// </summary>
internal interface IKernelSqlErrorClassifier
{
    /// <summary>
    /// Attempts to classify <paramref name="exception"/> into a <see cref="CommitOutcome"/>.
    /// </summary>
    bool TryClassify(PostgresException exception, out CommitOutcome outcome);
}
