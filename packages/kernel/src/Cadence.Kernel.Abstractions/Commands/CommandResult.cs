using System;

namespace Cadence.Kernel.Commands;

/// <summary>
/// Outcome of a kernel command: either a value or a registered <see cref="KernelError"/>. Expected failures never
/// throw. <see cref="Replayed"/> is true when an idempotent replay returned the original result (K-TX-3).
/// </summary>
public readonly record struct CommandResult<TResult>
{
    private CommandResult(TResult? value, KernelError? error, bool replayed, DateTimeOffset? recordedAt, Guid? activityId)
    {
        Value = value;
        Error = error;
        Replayed = replayed;
        RecordedAt = recordedAt;
        ActivityId = activityId;
    }

    public TResult? Value { get; }

    public KernelError? Error { get; }

    public bool Replayed { get; }

    /// <summary>UTC recording timestamp of the committed or replayed command execution (CORE-FEAT-701, CORE-FEAT-704).</summary>
    public DateTimeOffset? RecordedAt { get; }

    /// <summary>Provenance activity identifier of the committed or replayed command execution (CORE-FEAT-701, CORE-FEAT-704).</summary>
    public Guid? ActivityId { get; }

    public bool IsSuccess => Error is null;

    public static CommandResult<TResult> Success(TResult value, DateTimeOffset? recordedAt = null, Guid? activityId = null) =>
        new(value, null, false, recordedAt, activityId);

    public static CommandResult<TResult> Failure(KernelError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(default, error, false, null, null);
    }

    /// <summary>The stored result of an earlier execution with the same idempotency key.</summary>
    public static CommandResult<TResult> Replay(TResult value, DateTimeOffset? recordedAt = null, Guid? activityId = null) =>
        new(value, null, true, recordedAt, activityId);

    /// <summary>Returns a copy of this successful result stamped with its commit receipt metadata.</summary>
    public CommandResult<TResult> WithReceipt(DateTimeOffset recordedAt, Guid activityId) =>
        IsSuccess ? new(Value, null, Replayed, recordedAt, activityId) : this;

    public static implicit operator CommandResult<TResult>(KernelError error) => Failure(error);
}
