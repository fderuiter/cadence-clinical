using System;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Database;

/// <summary>Deterministic commit stages inside <see cref="GxPProductWriteTransaction.PersistAuditedChangesAsync{TResult}"/> for design-basis fault qualification (<c>CORE-NFR-704</c>).</summary>
public enum GxPProductTransactionStage
{
    /// <summary>Immediately before <c>DbContext.SaveChangesAsync</c> flushes staged entities and audit rows.</summary>
    BeforeSave,

    /// <summary>Immediately after <c>DbContext.SaveChangesAsync</c> succeeds and before single-use signature token enlistment.</summary>
    AfterSaveBeforeSigEnlist,

    /// <summary>Immediately after signature token and enlistment flush succeed and before the relational transaction commits.</summary>
    AfterSigEnlistBeforeCommit,
}

/// <summary>
/// Opt-in fault-injection port for deterministic design-basis commit-stage failure qualification inside
/// <see cref="GxPProductWriteTransaction"/> (<c>CORE-NFR-704</c>). Defaults to <see cref="NoOpGxPProductTransactionFaultInjector.Instance"/>
/// in production with zero runtime overhead.
/// </summary>
public interface IGxPProductTransactionFaultInjector
{
    /// <summary>Invoked at each deterministic commit stage; implementations may throw to simulate a design-basis failure.</summary>
    ValueTask OnStageAsync(GxPProductTransactionStage stage, CancellationToken cancellationToken = default);
}

/// <summary>Production no-op implementation of <see cref="IGxPProductTransactionFaultInjector"/>.</summary>
public sealed class NoOpGxPProductTransactionFaultInjector : IGxPProductTransactionFaultInjector
{
    /// <summary>Singleton no-op fault injector instance.</summary>
    public static readonly NoOpGxPProductTransactionFaultInjector Instance = new();

    private NoOpGxPProductTransactionFaultInjector()
    {
    }

    /// <inheritdoc />
    public ValueTask OnStageAsync(GxPProductTransactionStage stage, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
}

/// <summary>Ambient <see cref="AsyncLocal{T}"/> scope allowing qualification tests to attach an opt-in <see cref="IGxPProductTransactionFaultInjector"/>.</summary>
public static class GxPProductTransactionFaultInjectorAmbient
{
    private static readonly AsyncLocal<IGxPProductTransactionFaultInjector?> CurrentInjector = new();

    /// <summary>Returns the active ambient fault injector, or <see langword="null"/> when none is attached.</summary>
    public static IGxPProductTransactionFaultInjector? Current => CurrentInjector.Value;

    /// <summary>Attaches <paramref name="injector"/> for the current asynchronous flow until the returned handle is disposed.</summary>
    public static IDisposable Push(IGxPProductTransactionFaultInjector injector)
    {
        ArgumentNullException.ThrowIfNull(injector);
        IGxPProductTransactionFaultInjector? prior = CurrentInjector.Value;
        CurrentInjector.Value = injector;
        return new Scope(prior);
    }

    private sealed class Scope(IGxPProductTransactionFaultInjector? prior) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CurrentInjector.Value = prior;
        }
    }
}
