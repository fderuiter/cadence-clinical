using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Persistence.Runtime;

/// <summary>Host identity metadata reported in <see cref="CapabilityReadinessSnapshot"/>.</summary>
public sealed record RuntimeHostIdentity(
    string HostName,
    string? ActiveReleaseDigest = null,
    string? ActiveConfigRevisionId = null);

/// <summary>
/// Evaluates per-operation-family readiness against fresh dependency probes and enforces fail-closed admission with
/// latched requalification for write families (<c>CORE-FEAT-749</c>, <c>CORE-FEAT-750</c>).
/// </summary>
public sealed class KernelOperationFamilyReadinessEvaluator(
    IEnumerable<IOperationFamilyReadinessDependency> dependencies,
    IClock clock,
    RuntimeHostIdentity? hostIdentity = null,
    IOperationFamilyRequalificationLatchStore? latchStore = null) : IOperationFamilyReadinessEvaluator
{
    private static readonly OperationFamily[] EvaluatedFamilies =
    [
        OperationFamily.HealthProbe,
        OperationFamily.ClinicalRead,
        OperationFamily.ClinicalWrite,
        OperationFamily.ValidationAndTerminology,
        OperationFamily.GovernanceAndConfiguration,
        OperationFamily.ReleaseAndMigration,
    ];

    private static readonly HashSet<OperationFamily> RequalificationLatchedFamilies =
    [
        OperationFamily.ClinicalWrite,
        OperationFamily.GovernanceAndConfiguration,
        OperationFamily.ReleaseAndMigration,
    ];

    private readonly IReadOnlyList<IOperationFamilyReadinessDependency> _dependencies = dependencies.ToList();
    private readonly ConcurrentDictionary<OperationFamily, bool> _requiresRequalification = new();
    private readonly ConcurrentDictionary<OperationFamily, long> _localLatchSequence = new();
    private readonly ConcurrentDictionary<OperationFamily, string> _pendingDurableLatchSync = new();
    private readonly RuntimeHostIdentity _hostIdentity = hostIdentity ?? new RuntimeHostIdentity("Cadence.Host");

    /// <inheritdoc />
    public async Task<CapabilityReadinessSnapshot> EvaluateAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var probeResults = await ExecuteProbesAsync(_dependencies, cancellationToken).ConfigureAwait(false);
        var families = new List<OperationFamilyReadiness>(EvaluatedFamilies.Length);

        foreach (OperationFamily family in EvaluatedFamilies)
        {
            families.Add(await EvaluateFamilyFromProbesAsync(
                family,
                probeResults,
                now,
                requalifyOnPass: false,
                actorId: null,
                requalifyReason: null,
                cancellationToken).ConfigureAwait(false));
        }

        return new CapabilityReadinessSnapshot(
            _hostIdentity.HostName,
            _hostIdentity.ActiveReleaseDigest,
            _hostIdentity.ActiveConfigRevisionId,
            now,
            families);
    }

    /// <inheritdoc />
    public async Task<OperationFamilyReadiness> GetFamilyStatusAsync(
        OperationFamily family,
        CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var relevant = _dependencies.Where(d => d.AffectedFamilies.Contains(family)).ToList();
        var probeResults = await ExecuteProbesAsync(relevant, cancellationToken).ConfigureAwait(false);
        return await EvaluateFamilyFromProbesAsync(
            family,
            probeResults,
            now,
            requalifyOnPass: false,
            actorId: null,
            requalifyReason: null,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<OperationFamilyReadiness> EvaluateAdmissionAsync(
        OperationFamily family,
        CancellationToken cancellationToken = default) =>
        GetFamilyStatusAsync(family, cancellationToken);

    /// <inheritdoc />
    public Task<OperationFamilyReadiness> RequalifyAsync(
        OperationFamily family,
        CancellationToken cancellationToken = default) =>
        RequalifyAsync(family, "system:operator", "Operator-initiated requalification.", cancellationToken);

    /// <inheritdoc />
    public async Task<OperationFamilyReadiness> RequalifyAsync(
        OperationFamily family,
        string actorId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var relevant = _dependencies.Where(d => d.AffectedFamilies.Contains(family)).ToList();
        foreach (IOperationFamilyReadinessDependency probe in relevant)
        {
            if (probe is ICachedReadinessDependency cached)
            {
                cached.InvalidateCache();
            }
        }

        latchStore?.InvalidateCache();

        var probeResults = await ExecuteProbesAsync(relevant, cancellationToken).ConfigureAwait(false);
        return await EvaluateFamilyFromProbesAsync(
            family,
            probeResults,
            now,
            requalifyOnPass: true,
            actorId: actorId,
            requalifyReason: reason,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<Dictionary<IOperationFamilyReadinessDependency, DependencyProbeResult>> ExecuteProbesAsync(
        IReadOnlyList<IOperationFamilyReadinessDependency> probes,
        CancellationToken cancellationToken)
    {
        var results = new Dictionary<IOperationFamilyReadinessDependency, DependencyProbeResult>(probes.Count);
        foreach (IOperationFamilyReadinessDependency probe in probes)
        {
            try
            {
                results[probe] = await probe.ProbeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                results[probe] = new DependencyProbeResult(
                    probe.Name,
                    IsHealthy: false,
                    Reason: $"Dependency probe '{probe.Name}' failed: {ex.GetType().Name}.",
                    CheckedAtUtc: clock.UtcNow);
            }
        }

        return results;
    }

    private async Task<OperationFamilyReadiness> EvaluateFamilyFromProbesAsync(
        OperationFamily family,
        Dictionary<IOperationFamilyReadinessDependency, DependencyProbeResult> allResults,
        DateTimeOffset evaluatedAtUtc,
        bool requalifyOnPass,
        string? actorId,
        string? requalifyReason,
        CancellationToken cancellationToken)
    {
        var familyProbes = allResults
            .Where(kvp => kvp.Key.AffectedFamilies.Contains(family))
            .Select(kvp => kvp.Value)
            .ToList();

        var failed = familyProbes.Where(p => !p.IsHealthy).ToList();
        if (failed.Count > 0)
        {
            bool databaseProbeFailed = failed.Any(p =>
                string.Equals(p.Name, KernelDatabaseReadinessDependency.DependencyName, StringComparison.Ordinal));

            if (!requalifyOnPass
                && !databaseProbeFailed
                && RequalificationLatchedFamilies.Contains(family)
                && _requiresRequalification.GetValueOrDefault(family, false)
                && latchStore is not null)
            {
                OperationFamilyLatchState? remoteState = await latchStore
                    .GetStateAsync(family, cancellationToken)
                    .ConfigureAwait(false);
                long localSeq = _localLatchSequence.GetValueOrDefault(family, 0);
                if (remoteState is { RequiresRequalification: false } && remoteState.Sequence > localSeq)
                {
                    return await VerifyRemoteRequalificationLocallyAsync(
                        family, remoteState, evaluatedAtUtc, cancellationToken).ConfigureAwait(false);
                }
            }

            string reason = string.Join("; ", failed.Select(f => $"{f.Name}: {f.Reason}"));
            if (RequalificationLatchedFamilies.Contains(family))
            {
                bool alreadyLatched = _requiresRequalification.GetValueOrDefault(family, false);
                _requiresRequalification[family] = true;
                if (latchStore is not null)
                {
                    if (databaseProbeFailed)
                    {
                        _pendingDurableLatchSync[family] = reason;
                    }
                    else if (!alreadyLatched || _pendingDurableLatchSync.ContainsKey(family))
                    {
                        OperationFamilyLatchState? persisted = await latchStore
                            .RecordLatchedAsync(family, reason, _hostIdentity.HostName, cancellationToken)
                            .ConfigureAwait(false);
                        if (persisted is not null)
                        {
                            _localLatchSequence[family] = persisted.Sequence;
                            _pendingDurableLatchSync.TryRemove(family, out _);
                        }
                        else
                        {
                            _pendingDurableLatchSync[family] = reason;
                        }
                    }
                }
            }

            return new OperationFamilyReadiness(
                family,
                OperationFamilyStatus.Unready,
                RequiresRequalification: RequalificationLatchedFamilies.Contains(family),
                Reason: reason,
                EvaluatedAtUtc: evaluatedAtUtc,
                Dependencies: familyProbes);
        }

        if (!RequalificationLatchedFamilies.Contains(family))
        {
            return new OperationFamilyReadiness(
                family,
                OperationFamilyStatus.Ready,
                RequiresRequalification: false,
                Reason: "All mandatory dependencies passed fresh readiness evaluation.",
                EvaluatedAtUtc: evaluatedAtUtc,
                Dependencies: familyProbes);
        }

        if (requalifyOnPass)
        {
            _requiresRequalification[family] = false;
            _pendingDurableLatchSync.TryRemove(family, out _);
            if (latchStore is not null)
            {
                OperationFamilyLatchState? cleared = await latchStore
                    .RecordRequalifiedAsync(
                        family,
                        actorId ?? "system:operator",
                        requalifyReason ?? "Operator-initiated requalification.",
                        _hostIdentity.HostName,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (cleared is not null)
                {
                    _localLatchSequence[family] = cleared.Sequence;
                }
            }

            return new OperationFamilyReadiness(
                family,
                OperationFamilyStatus.Ready,
                RequiresRequalification: false,
                Reason: "Fresh requalification passed; admission re-established.",
                EvaluatedAtUtc: evaluatedAtUtc,
                Dependencies: familyProbes);
        }

        // If a prior degradation occurred while the durable latch store was unreachable, flush it now.
        if (latchStore is not null && _pendingDurableLatchSync.TryRemove(family, out string? pendingReason))
        {
            OperationFamilyLatchState? flushed = await latchStore
                .RecordLatchedAsync(family, pendingReason, _hostIdentity.HostName, cancellationToken)
                .ConfigureAwait(false);
            if (flushed is not null)
            {
                _localLatchSequence[family] = flushed.Sequence;
            }
            else
            {
                _pendingDurableLatchSync[family] = pendingReason;
            }
        }

        OperationFamilyLatchState? durableState = latchStore is not null
            ? await latchStore.GetStateAsync(family, cancellationToken).ConfigureAwait(false)
            : null;

        if (durableState is { RequiresRequalification: true })
        {
            _requiresRequalification[family] = true;
            _localLatchSequence[family] = durableState.Sequence;
            return new OperationFamilyReadiness(
                family,
                OperationFamilyStatus.Requalifying,
                RequiresRequalification: true,
                Reason: "Dependencies recovered, but write admission remains blocked pending explicit fresh requalification.",
                EvaluatedAtUtc: evaluatedAtUtc,
                Dependencies: familyProbes);
        }

        bool locallyLatched = _requiresRequalification.GetValueOrDefault(family, false);
        if (locallyLatched)
        {
            long localSeq = _localLatchSequence.GetValueOrDefault(family, 0);
            if (durableState is { RequiresRequalification: false } && durableState.Sequence > localSeq)
            {
                return await VerifyRemoteRequalificationLocallyAsync(
                    family, durableState, evaluatedAtUtc, cancellationToken).ConfigureAwait(false);
            }

            return new OperationFamilyReadiness(
                family,
                OperationFamilyStatus.Requalifying,
                RequiresRequalification: true,
                Reason: "Dependencies recovered, but write admission remains blocked pending explicit fresh requalification.",
                EvaluatedAtUtc: evaluatedAtUtc,
                Dependencies: familyProbes);
        }

        return new OperationFamilyReadiness(
            family,
            OperationFamilyStatus.Ready,
            RequiresRequalification: false,
            Reason: "All mandatory dependencies passed fresh readiness evaluation.",
            EvaluatedAtUtc: evaluatedAtUtc,
            Dependencies: familyProbes);
    }

    private async Task<OperationFamilyReadiness> VerifyRemoteRequalificationLocallyAsync(
        OperationFamily family,
        OperationFamilyLatchState durableState,
        DateTimeOffset evaluatedAtUtc,
        CancellationToken cancellationToken)
    {
        // Platform-scoped requalification recorded on another replica: invalidate local caches and run a fresh local probe before clearing.
        var relevant = _dependencies.Where(d => d.AffectedFamilies.Contains(family)).ToList();
        foreach (IOperationFamilyReadinessDependency probe in relevant)
        {
            if (probe is ICachedReadinessDependency cached)
            {
                cached.InvalidateCache();
            }
        }

        Dictionary<IOperationFamilyReadinessDependency, DependencyProbeResult> freshResults =
            await ExecuteProbesAsync(relevant, cancellationToken).ConfigureAwait(false);
        var freshProbes = freshResults.Values.ToList();
        var freshFailed = freshProbes.Where(p => !p.IsHealthy).ToList();
        if (freshFailed.Count > 0)
        {
            string failReason = string.Join("; ", freshFailed.Select(f => $"{f.Name}: {f.Reason}"));
            OperationFamilyLatchState? reLatched = await latchStore!
                .RecordLatchedAsync(family, failReason, _hostIdentity.HostName, cancellationToken)
                .ConfigureAwait(false);
            if (reLatched is not null)
            {
                _localLatchSequence[family] = reLatched.Sequence;
            }

            return new OperationFamilyReadiness(
                family,
                OperationFamilyStatus.Unready,
                RequiresRequalification: true,
                Reason: failReason,
                EvaluatedAtUtc: evaluatedAtUtc,
                Dependencies: freshProbes);
        }

        _requiresRequalification[family] = false;
        _localLatchSequence[family] = durableState.Sequence;
        return new OperationFamilyReadiness(
            family,
            OperationFamilyStatus.Ready,
            RequiresRequalification: false,
            Reason: "Cluster-wide requalification observed and verified against fresh local dependency probes.",
            EvaluatedAtUtc: evaluatedAtUtc,
            Dependencies: freshProbes);
    }
}

