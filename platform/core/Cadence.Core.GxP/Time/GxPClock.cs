using System;

using Cadence.Kernel.Time;

namespace Cadence.Core.GxP.Time;

/// <summary>Injected UTC clinical clock abstraction for GxP product modules (K-TIME-3).</summary>
public interface IGxPClock
{
    /// <summary>Current UTC timestamp from the injected clock.</summary>
    DateTimeOffset UtcNow { get; }
}

internal sealed class KernelClockAdapter(IClock inner) : IGxPClock
{
    private readonly IClock _inner = inner ?? throw new ArgumentNullException(nameof(inner));

    public DateTimeOffset UtcNow => _inner.UtcNow;
}

/// <summary>Deterministic controllable <see cref="IGxPClock"/> for unit and integration tests.</summary>
public sealed class FakeGxPClock : IGxPClock
{
    /// <summary>Default fixed UTC epoch used when no initial timestamp is specified.</summary>
    public static readonly DateTimeOffset DefaultEpoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private DateTimeOffset _currentUtc;

    /// <summary>Initializes a new <see cref="FakeGxPClock"/> at <paramref name="initialUtc"/> or <see cref="DefaultEpoch"/>.</summary>
    /// <param name="initialUtc">Optional starting UTC timestamp.</param>
    public FakeGxPClock(DateTimeOffset? initialUtc = null)
    {
        _currentUtc = (initialUtc ?? DefaultEpoch).ToUniversalTime();
    }

    /// <inheritdoc />
    public DateTimeOffset UtcNow => _currentUtc;

    /// <summary>Advances the clock by <paramref name="delta"/>.</summary>
    /// <param name="delta">Time span to add to the current clock value.</param>
    public void Advance(TimeSpan delta) => _currentUtc = _currentUtc.Add(delta);

    /// <summary>Sets the clock to an exact UTC instant.</summary>
    /// <param name="utcNow">Target timestamp (normalized to UTC).</param>
    public void Set(DateTimeOffset utcNow) => _currentUtc = utcNow.ToUniversalTime();
}
