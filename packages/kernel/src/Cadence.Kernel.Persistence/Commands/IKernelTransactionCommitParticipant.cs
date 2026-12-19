using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Governance;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Persistence.Commands;

/// <summary>
/// Context passed to <see cref="IKernelTransactionCommitParticipant.OnAuditAppendedAsync"/> after the command's
/// primary audit link has been appended (during <c>Committed</c>, <c>Denied</c>, or <c>Refused</c> outcomes) and
/// before <see cref="CommitStage.AuditAppended"/>.
/// </summary>
internal sealed record KernelTransactionAuditContext(
    KernelDbContext Db,
    CommandExecution Execution,
    IReadOnlyList<(object Event, DateTimeOffset? OccurredValid)> Events,
    string Outcome,
    string AuditEntryHash,
    string? FailureReason);

/// <summary>
/// Context passed to <see cref="IKernelTransactionCommitParticipant"/> hooks executing inside the active
/// <see cref="KernelCommandTransaction"/> PostgreSQL transaction (K-TX-2).
/// </summary>
internal sealed class KernelTransactionCommitContext(
    KernelDbContext db,
    DbTransaction dbTransaction,
    CommandExecution execution,
    IReadOnlyList<(object Event, DateTimeOffset? OccurredValid)> events,
    IReadOnlyList<IIdentityVaultWrite> vaultWrites,
    IReadOnlyList<ILegalHoldWrite> legalHoldWrites,
    bool scopeLocked,
    NodeRef? lockedScope)
{
    public KernelDbContext Db { get; } = db;

    public DbTransaction DbTransaction { get; } = dbTransaction;

    public CommandExecution Execution { get; } = execution;

    public IReadOnlyList<(object Event, DateTimeOffset? OccurredValid)> Events { get; } = events;

    public IReadOnlyList<IIdentityVaultWrite> VaultWrites { get; } = vaultWrites;

    public IReadOnlyList<ILegalHoldWrite> LegalHoldWrites { get; } = legalHoldWrites;

    public bool ScopeLocked { get; } = scopeLocked;

    public NodeRef? LockedScope { get; } = lockedScope;

    /// <summary>Per-transaction scratch state so singleton participants remain stateless and thread-safe.</summary>
    public IDictionary<string, object?> Items { get; } = new Dictionary<string, object?>(StringComparer.Ordinal);
}

/// <summary>
/// DI-composed participant in <see cref="KernelCommandTransaction"/>'s single PostgreSQL transaction (K-TX-2).
/// Participants never call <c>SaveChanges*</c> directly; <see cref="KernelCommandTransaction"/> remains the sole
/// <c>DirectStateWriteRules</c> permitted writer.
/// </summary>
internal interface IKernelTransactionCommitParticipant
{
    /// <summary>Deterministic execution order (lower runs first).</summary>
    int Order => 0;

    /// <summary>
    /// Runs after the audit entry is appended and before <see cref="CommitStage.AuditAppended"/> on
    /// <c>Committed</c>, <c>Denied</c>, and <c>Refused</c> outcomes.
    /// </summary>
    Task OnAuditAppendedAsync(KernelTransactionAuditContext context, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    /// <summary>
    /// Runs after module writes (<see cref="CommitStage.ModuleWritten"/>) and immediately before
    /// <see cref="KernelDbContext.SaveChangesAsync"/>. Returning a non-null <see cref="CommitOutcome"/> rolls back
    /// the transaction and returns that outcome.
    /// </summary>
    Task<CommitOutcome?> BeforeSaveAsync(KernelTransactionCommitContext context, CancellationToken cancellationToken) =>
        Task.FromResult<CommitOutcome?>(null);

    /// <summary>
    /// Runs after <see cref="CommitStage.Saved"/> and before <see cref="CommitStage.VaultWritten"/> (for sidecar SQL
    /// such as IdentityVault and legal-hold writes).
    /// </summary>
    Task AfterSaveBeforeVaultFenceAsync(KernelTransactionCommitContext context, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    /// <summary>
    /// Runs after <see cref="CommitStage.VaultWritten"/> and immediately before <see cref="DbTransaction.CommitAsync"/>
    /// (for single-use signature token enlistment).
    /// </summary>
    Task BeforeTransactionCommitAsync(KernelTransactionCommitContext context, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    /// <summary>Runs immediately after <see cref="DbTransaction.CommitAsync"/> succeeds.</summary>
    void AfterCommit(KernelTransactionCommitContext context)
    {
    }
}
