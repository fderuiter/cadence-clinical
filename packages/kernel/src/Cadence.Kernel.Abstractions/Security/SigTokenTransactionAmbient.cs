using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Security;

/// <summary>
/// Represents a verified single-use <c>X-Sig-Token</c> staged by <c>ElectronicSignatureEndpointFilter</c>
/// for atomic consumption inside the active relational write transaction (<c>GxPProductWriteTransaction</c>
/// or <c>KernelCommandTransaction</c>).
/// </summary>
public interface ISigTokenTransactionParticipant
{
    /// <summary>Gets the verified token identifier (<c>jti</c>).</summary>
    string TokenId { get; }

    /// <summary>Gets whether the token has already been durably committed.</summary>
    bool IsCommitted { get; }

    /// <summary>
    /// Enlists single-use token consumption inside the active <paramref name="transaction"/> on
    /// <paramref name="connection"/>. Throws <see cref="UnauthorizedAccessException"/> if the token
    /// was already consumed by a prior or concurrent transaction.
    /// </summary>
    Task EnlistBeforeCommitAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Marks the token as durably committed after the enclosing transaction commits.</summary>
    void MarkCommitted();
}

/// <summary>
/// Ambient <see cref="AsyncLocal{T}"/> bridge connecting <c>ElectronicSignatureEndpointFilter</c> to
/// relational write transactions without introducing cross-layer project dependencies.
/// </summary>
public static class SigTokenTransactionAmbient
{
    private static readonly AsyncLocal<ISigTokenTransactionParticipant?> CurrentHolder = new();

    /// <summary>Gets the active pending signature token participant for the current async execution context, if any.</summary>
    public static ISigTokenTransactionParticipant? Current => CurrentHolder.Value;

    /// <summary>Scopes <paramref name="participant"/> as the current pending signature token until disposed.</summary>
    public static IDisposable Push(ISigTokenTransactionParticipant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        ISigTokenTransactionParticipant? previous = CurrentHolder.Value;
        CurrentHolder.Value = participant;
        return new Scope(previous);
    }

    private sealed class Scope(ISigTokenTransactionParticipant? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CurrentHolder.Value = previous;
        }
    }
}

/// <summary>
/// Collects relational side-car writes (such as durable Core electronic signature receipts) that must
/// execute inside the active <c>GxPProductWriteTransaction</c> and roll back atomically if it fails.
/// </summary>
public sealed class TransactionWriteEnlistmentScope
{
    private readonly List<Func<DbConnection, DbTransaction, CancellationToken, Task>> _beforeCommit = [];
    private readonly List<Action> _afterCommit = [];

    /// <summary>Registers a parameterized SQL write to execute on the active connection and transaction before commit.</summary>
    public void EnlistBeforeCommit(
        Func<DbConnection, DbTransaction, CancellationToken, Task> writeAction,
        Action? onCommitted = null)
    {
        ArgumentNullException.ThrowIfNull(writeAction);
        _beforeCommit.Add(writeAction);
        if (onCommitted is not null)
        {
            _afterCommit.Add(onCommitted);
        }
    }

    /// <summary>Executes all enlisted writes inside <paramref name="transaction"/>.</summary>
    public async Task FlushBeforeCommitAsync(
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        foreach (Func<DbConnection, DbTransaction, CancellationToken, Task> action in _beforeCommit)
        {
            await action(connection, transaction, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Invokes post-commit callbacks after the enclosing transaction commits.</summary>
    public void NotifyCommitted()
    {
        foreach (Action callback in _afterCommit)
        {
            callback();
        }
    }
}

/// <summary>
/// Ambient <see cref="AsyncLocal{T}"/> holder for the active <see cref="TransactionWriteEnlistmentScope"/>
/// created per transaction attempt inside <c>GxPProductWriteTransaction</c>.
/// </summary>
public static class TransactionWriteEnlistmentAmbient
{
    private static readonly AsyncLocal<TransactionWriteEnlistmentScope?> CurrentHolder = new();

    /// <summary>Gets the active enlistment scope for the current transaction attempt, or <see langword="null"/> if outside one.</summary>
    public static TransactionWriteEnlistmentScope? Current => CurrentHolder.Value;

    /// <summary>Pushes a fresh <see cref="TransactionWriteEnlistmentScope"/> for the current transaction attempt.</summary>
    public static IDisposable Push(TransactionWriteEnlistmentScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        TransactionWriteEnlistmentScope? previous = CurrentHolder.Value;
        CurrentHolder.Value = scope;
        return new Scope(previous);
    }

    private sealed class Scope(TransactionWriteEnlistmentScope? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CurrentHolder.Value = previous;
        }
    }
}
