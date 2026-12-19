using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Tenancy;

namespace Cadence.Kernel.Application.Commands;

/// <summary>
/// Evaluates a contracted <see cref="SubscriptionScoping"/> limit against a command before execution.
/// Implementations are registered per bounded domain slice via <c>TryAddEnumerable</c>.
/// </summary>
public interface ISubscriptionScopingRule
{
    /// <summary>
    /// Evaluates whether <paramref name="command"/> violates a subscription scoping cap.
    /// Returns a human-readable violation detail when exceeded, or <see langword="null"/> when permitted or not applicable.
    /// </summary>
    Task<string?> CheckAsync(
        ICommand command,
        DateTimeOffset recordedAt,
        SubscriptionScoping scoping,
        CancellationToken cancellationToken);
}

/// <summary>
/// Strongly typed subscription scoping guard for commands of type <typeparamref name="TCommand"/>.
/// </summary>
/// <typeparam name="TCommand">The command type guarded by this rule.</typeparam>
public interface ICommandScopingGuard<in TCommand>
    where TCommand : ICommand
{
    /// <summary>
    /// Evaluates whether <paramref name="command"/> violates a contracted <see cref="SubscriptionScoping"/> limit.
    /// Returns a human-readable violation detail when exceeded, or <see langword="null"/> when permitted.
    /// </summary>
    Task<string?> CheckAsync(
        TCommand command,
        DateTimeOffset recordedAt,
        SubscriptionScoping scoping,
        CancellationToken cancellationToken);
}

/// <summary>
/// Convenience base class bridging <see cref="ICommandScopingGuard{TCommand}"/> to <see cref="ISubscriptionScopingRule"/>.
/// </summary>
/// <typeparam name="TCommand">The command type handled by this scoping rule.</typeparam>
public abstract class CommandScopingRuleBase<TCommand> : ISubscriptionScopingRule, ICommandScopingGuard<TCommand>
    where TCommand : ICommand
{
    /// <inheritdoc />
    public Task<string?> CheckAsync(
        ICommand command,
        DateTimeOffset recordedAt,
        SubscriptionScoping scoping,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(scoping);
        return command is TCommand typed
            ? CheckAsync(typed, recordedAt, scoping, cancellationToken)
            : Task.FromResult<string?>(null);
    }

    /// <inheritdoc />
    public abstract Task<string?> CheckAsync(
        TCommand command,
        DateTimeOffset recordedAt,
        SubscriptionScoping scoping,
        CancellationToken cancellationToken);
}
