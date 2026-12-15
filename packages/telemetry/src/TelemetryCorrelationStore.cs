using System;
using System.Collections.Generic;
using System.Threading;

using Cadence.Kernel;
using Cadence.Kernel.Time;

using Microsoft.Extensions.Options;

namespace Cadence.Telemetry;

/// <summary>
/// Post-sanitization operational telemetry correlation record exposed to authorized tenant-scoped queries.
/// </summary>
public sealed record TelemetryCorrelationSignal(
    string SignalId,
    TenantId TenantId,
    string TraceId,
    string? SpanId,
    string? ParentSpanId,
    string SignalType,
    string OperationName,
    string ServiceName,
    string Status,
    DateTimeOffset RecordedAtUtc,
    IReadOnlyDictionary<string, string> Attributes);

/// <summary>Tenant-scoped query parameters for operational telemetry correlation retrieval.</summary>
public sealed record TelemetryCorrelationQuery(
    TenantId TenantId,
    string? TraceId = null,
    string? SignalType = null,
    int Limit = 50);

/// <summary>Bounded, tenant-scoped, post-sanitization correlation store for operational retrieval.</summary>
public interface ITelemetryCorrelationStore
{
    /// <summary>Records a post-sanitization correlation signal.</summary>
    void Record(TelemetryCorrelationSignal signal);

    /// <summary>Returns bounded, tenant-scoped correlation signals within the active retention window.</summary>
    IReadOnlyList<TelemetryCorrelationSignal> Query(TelemetryCorrelationQuery query);
}

/// <summary>
/// In-memory ring-buffer implementation of <see cref="ITelemetryCorrelationStore"/> using injected <see cref="IClock"/>
/// for deterministic retention expiry and strict tenant isolation.
/// </summary>
public sealed class InMemoryTelemetryCorrelationStore(
    IClock clock,
    IOptionsMonitor<CadenceTelemetryPrivacyOptions> optionsMonitor) : ITelemetryCorrelationStore
{
    private const int MaxPageSize = 200;

    private readonly Lock _gate = new();
    private readonly LinkedList<TelemetryCorrelationSignal> _signals = new();

    /// <inheritdoc />
    public void Record(TelemetryCorrelationSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (signal.TenantId.Value == Guid.Empty || string.IsNullOrWhiteSpace(signal.TraceId))
        {
            return;
        }

        CadenceTelemetryPrivacyOptions options = optionsMonitor.CurrentValue;
        DateTimeOffset cutoff = clock.UtcNow - options.CorrelationRetentionWindow;
        int capacity = Math.Clamp(options.CorrelationBufferCapacity, 16, 65536);

        lock (_gate)
        {
            PruneExpiredLocked(cutoff);
            _signals.AddLast(signal);
            while (_signals.Count > capacity)
            {
                _signals.RemoveFirst();
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<TelemetryCorrelationSignal> Query(TelemetryCorrelationQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.TenantId.Value == Guid.Empty)
        {
            return [];
        }

        CadenceTelemetryPrivacyOptions options = optionsMonitor.CurrentValue;
        DateTimeOffset cutoff = clock.UtcNow - options.CorrelationRetentionWindow;
        int limit = Math.Clamp(query.Limit, 1, MaxPageSize);
        TenantId tenantFilter = query.TenantId;
        string? traceFilter = string.IsNullOrWhiteSpace(query.TraceId) ? null : query.TraceId.Trim();
        string? signalTypeFilter = string.IsNullOrWhiteSpace(query.SignalType) ? null : query.SignalType.Trim();

        lock (_gate)
        {
            PruneExpiredLocked(cutoff);

            var results = new List<TelemetryCorrelationSignal>(Math.Min(limit, _signals.Count));
            for (LinkedListNode<TelemetryCorrelationSignal>? node = _signals.Last; node is not null; node = node.Previous)
            {
                TelemetryCorrelationSignal item = node.Value;
                if (item.TenantId != tenantFilter)
                {
                    continue;
                }

                if (traceFilter is not null
                    && !string.Equals(item.TraceId, traceFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (signalTypeFilter is not null
                    && !string.Equals(item.SignalType, signalTypeFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                results.Add(item);
                if (results.Count >= limit)
                {
                    break;
                }
            }

            return results;
        }
    }

    private void PruneExpiredLocked(DateTimeOffset cutoff)
    {
        while (_signals.First is { } first && first.Value.RecordedAtUtc < cutoff)
        {
            _signals.RemoveFirst();
        }
    }
}
