using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Recovery;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;

using Npgsql;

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
    RuntimeHostIdentity? hostIdentity = null) : IOperationFamilyReadinessEvaluator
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
    private readonly RuntimeHostIdentity _hostIdentity = hostIdentity ?? new RuntimeHostIdentity("Cadence.Host");

    /// <inheritdoc />
    public async Task<CapabilityReadinessSnapshot> EvaluateAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var probeResults = await ExecuteProbesAsync(_dependencies, cancellationToken).ConfigureAwait(false);
        var families = new List<OperationFamilyReadiness>(EvaluatedFamilies.Length);

        foreach (OperationFamily family in EvaluatedFamilies)
        {
            families.Add(EvaluateFamilyFromProbes(family, probeResults, now, requalifyOnPass: false));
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
        return EvaluateFamilyFromProbes(family, probeResults, now, requalifyOnPass: false);
    }

    /// <inheritdoc />
    public Task<OperationFamilyReadiness> EvaluateAdmissionAsync(
        OperationFamily family,
        CancellationToken cancellationToken = default) =>
        GetFamilyStatusAsync(family, cancellationToken);

    /// <inheritdoc />
    public async Task<OperationFamilyReadiness> RequalifyAsync(
        OperationFamily family,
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

        var probeResults = await ExecuteProbesAsync(relevant, cancellationToken).ConfigureAwait(false);
        return EvaluateFamilyFromProbes(family, probeResults, now, requalifyOnPass: true);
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

    private OperationFamilyReadiness EvaluateFamilyFromProbes(
        OperationFamily family,
        Dictionary<IOperationFamilyReadinessDependency, DependencyProbeResult> allResults,
        DateTimeOffset evaluatedAtUtc,
        bool requalifyOnPass)
    {
        var familyProbes = allResults
            .Where(kvp => kvp.Key.AffectedFamilies.Contains(family))
            .Select(kvp => kvp.Value)
            .ToList();

        var failed = familyProbes.Where(p => !p.IsHealthy).ToList();
        if (failed.Count > 0)
        {
            if (RequalificationLatchedFamilies.Contains(family))
            {
                _requiresRequalification[family] = true;
            }

            string reason = string.Join("; ", failed.Select(f => $"{f.Name}: {f.Reason}"));
            return new OperationFamilyReadiness(
                family,
                OperationFamilyStatus.Unready,
                RequiresRequalification: RequalificationLatchedFamilies.Contains(family),
                Reason: reason,
                EvaluatedAtUtc: evaluatedAtUtc,
                Dependencies: familyProbes);
        }

        bool latched = _requiresRequalification.GetValueOrDefault(family, false);
        if (latched)
        {
            if (requalifyOnPass)
            {
                _requiresRequalification[family] = false;
                return new OperationFamilyReadiness(
                    family,
                    OperationFamilyStatus.Ready,
                    RequiresRequalification: false,
                    Reason: "Fresh requalification passed; admission re-established.",
                    EvaluatedAtUtc: evaluatedAtUtc,
                    Dependencies: familyProbes);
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
}

/// <summary>Optional interface for readiness dependencies that cache probe results and support cache invalidation on requalification.</summary>
public interface ICachedReadinessDependency
{
    /// <summary>Invalidates any cached probe result so the next evaluation executes a fresh probe.</summary>
    void InvalidateCache();
}

/// <summary>
/// PostgreSQL connectivity, applied migration verification, and write-authority epoch alignment probe with
/// short-interval single-flight TTL caching to avoid per-request database round trips while preserving immediate
/// requalification latching and fresh requalification checks (<c>CORE-FEAT-750</c>).
/// </summary>
public sealed class KernelDatabaseReadinessDependency(
    string connectionString,
    IClock clock,
    IKernelWriteAuthorityGuard? writeAuthorityGuard = null,
    TimeSpan? cacheTtl = null) : IOperationFamilyReadinessDependency, ICachedReadinessDependency
{
    /// <summary>Default probe cache duration.</summary>
    public static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromSeconds(5);

    private static readonly IReadOnlySet<OperationFamily> Families = new HashSet<OperationFamily>
    {
        OperationFamily.ClinicalRead,
        OperationFamily.ClinicalWrite,
        OperationFamily.GovernanceAndConfiguration,
        OperationFamily.ReleaseAndMigration,
    };

    private readonly TimeSpan _cacheTtl = cacheTtl ?? DefaultCacheTtl;
    private readonly SemaphoreSlim _probeLock = new(1, 1);
    private DependencyProbeResult? _cachedResult;
    private DateTimeOffset _cachedUntilUtc = DateTimeOffset.MinValue;

    /// <inheritdoc />
    public string Name => "kernel-postgres-connectivity-and-schema";

    /// <inheritdoc />
    public IReadOnlySet<OperationFamily> AffectedFamilies => Families;

    /// <inheritdoc />
    public void InvalidateCache()
    {
        _cachedResult = null;
        _cachedUntilUtc = DateTimeOffset.MinValue;
    }

    /// <inheritdoc />
    public async Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = clock.UtcNow;
        DependencyProbeResult? cached = _cachedResult;
        if (_cacheTtl > TimeSpan.Zero && cached is not null && now < _cachedUntilUtc)
        {
            return cached;
        }

        await _probeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            now = clock.UtcNow;
            cached = _cachedResult;
            if (_cacheTtl > TimeSpan.Zero && cached is not null && now < _cachedUntilUtc)
            {
                return cached;
            }

            DependencyProbeResult fresh = await ExecuteFreshProbeAsync(now, cancellationToken).ConfigureAwait(false);
            if (_cacheTtl > TimeSpan.Zero)
            {
                _cachedResult = fresh;
                _cachedUntilUtc = clock.UtcNow + _cacheTtl;
            }

            return fresh;
        }
        finally
        {
            _probeLock.Release();
        }
    }

    private async Task<DependencyProbeResult> ExecuteFreshProbeAsync(DateTimeOffset checkedAt, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            await using var cmd = new NpgsqlCommand(
                "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'kernel' AND table_name = 'recovery_epochs';",
                connection);
            long schemaPresent = Convert.ToInt64(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
            if (schemaPresent <= 0)
            {
                return new DependencyProbeResult(
                    Name,
                    IsHealthy: false,
                    Reason: "Kernel schema migrations have not been applied.",
                    CheckedAtUtc: checkedAt);
            }

            if (writeAuthorityGuard is not null)
            {
                var alignment = await writeAuthorityGuard.CheckAlignmentAsync(cancellationToken).ConfigureAwait(false);
                if (!alignment.IsAligned)
                {
                    return new DependencyProbeResult(
                        Name,
                        IsHealthy: false,
                        Reason: "Host write-authority epoch is fenced behind the active recovery epoch.",
                        CheckedAtUtc: checkedAt,
                        Detail: $"host_epoch={alignment.HostEpoch};active_epoch={alignment.ActiveDatabaseEpoch}");
                }
            }

            return new DependencyProbeResult(
                Name,
                IsHealthy: true,
                Reason: "PostgreSQL connectivity, kernel schema, and write-authority epoch verified.",
                CheckedAtUtc: checkedAt);
        }
        catch (NpgsqlException)
        {
            return new DependencyProbeResult(
                Name,
                IsHealthy: false,
                Reason: "PostgreSQL database is unreachable.",
                CheckedAtUtc: checkedAt);
        }
        catch (TimeoutException)
        {
            return new DependencyProbeResult(
                Name,
                IsHealthy: false,
                Reason: "PostgreSQL database probe timed out.",
                CheckedAtUtc: checkedAt);
        }
    }
}

/// <summary>
/// Mandatory validation and terminology readiness probe affecting write and validation families while leaving
/// independently healthy read families unaffected (<c>CORE-FEAT-749</c>, <c>CORE-FEAT-750</c>).
/// </summary>
public sealed class KernelValidationReadinessDependency(
    Func<CancellationToken, Task<bool>> probeCallback,
    IClock clock,
    string name = "mandatory-validation-and-terminology") : IOperationFamilyReadinessDependency
{
    private static readonly IReadOnlySet<OperationFamily> Families = new HashSet<OperationFamily>
    {
        OperationFamily.ClinicalWrite,
        OperationFamily.ValidationAndTerminology,
    };

    /// <inheritdoc />
    public string Name => name;

    /// <inheritdoc />
    public IReadOnlySet<OperationFamily> AffectedFamilies => Families;

    /// <inheritdoc />
    public async Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset checkedAt = clock.UtcNow;
        try
        {
            bool healthy = await probeCallback(cancellationToken).ConfigureAwait(false);
            return healthy
                ? new DependencyProbeResult(Name, true, "Mandatory validation and terminology dependencies are healthy.", checkedAt)
                : new DependencyProbeResult(Name, false, "Mandatory validation or terminology dependency is unavailable.", checkedAt);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new DependencyProbeResult(
                Name,
                false,
                $"Mandatory validation dependency probe failed ({ex.GetType().Name}).",
                checkedAt);
        }
    }
}
