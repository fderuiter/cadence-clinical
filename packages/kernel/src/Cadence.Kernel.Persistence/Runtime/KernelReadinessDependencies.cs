using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Validation;

using Npgsql;

namespace Cadence.Kernel.Persistence.Runtime;

/// <summary>Optional interface for readiness dependencies that cache probe results and support cache invalidation on requalification.</summary>
public interface ICachedReadinessDependency
{
    /// <summary>Invalidates any cached probe result so the next evaluation executes a fresh probe.</summary>
    void InvalidateCache();
}

/// <summary>
/// PostgreSQL connectivity, applied migration verification, and write-authority epoch alignment probe with
/// short-interval single-flight TTL caching and bounded probe timeouts to avoid per-request database round trips
/// and outage connection-timeout stalls while preserving immediate requalification latching and fresh
/// requalification checks (<c>CORE-FEAT-750</c>).
/// </summary>
public sealed class KernelDatabaseReadinessDependency : IOperationFamilyReadinessDependency, ICachedReadinessDependency
{
    /// <summary>Canonical dependency name for PostgreSQL connectivity, schema, and write-authority readiness.</summary>
    public const string DependencyName = "kernel-postgres-connectivity-and-schema";

    /// <summary>Default probe cache duration.</summary>
    public static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromSeconds(5);

    /// <summary>Default upper bound for a single database readiness probe attempt.</summary>
    public static readonly TimeSpan DefaultProbeTimeout = TimeSpan.FromSeconds(5);

    private static readonly IReadOnlySet<OperationFamily> Families = new HashSet<OperationFamily>
    {
        OperationFamily.ClinicalRead,
        OperationFamily.ClinicalWrite,
        OperationFamily.GovernanceAndConfiguration,
        OperationFamily.ReleaseAndMigration,
    };

    private readonly string _connectionString;
    private readonly IClock _clock;
    private readonly IKernelWriteAuthorityGuard? _writeAuthorityGuard;
    private readonly TimeSpan _cacheTtl;
    private readonly TimeSpan _probeTimeout;
    private readonly Func<DateTimeOffset, CancellationToken, Task<DependencyProbeResult>>? _probeExecutor;
    private readonly SemaphoreSlim _probeLock = new(1, 1);
    private volatile CachedProbeEntry? _cached;

    /// <summary>Creates a PostgreSQL readiness dependency with short-interval TTL caching and bounded timeouts.</summary>
    public KernelDatabaseReadinessDependency(
        string connectionString,
        IClock clock,
        IKernelWriteAuthorityGuard? writeAuthorityGuard = null,
        TimeSpan? cacheTtl = null,
        TimeSpan? probeTimeout = null)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _writeAuthorityGuard = writeAuthorityGuard;
        _cacheTtl = cacheTtl ?? DefaultCacheTtl;
        _probeTimeout = probeTimeout is { } pt && pt > TimeSpan.Zero ? pt : DefaultProbeTimeout;
        _connectionString = ApplyBoundedTimeouts(connectionString, _probeTimeout);
    }

    internal KernelDatabaseReadinessDependency(
        Func<DateTimeOffset, CancellationToken, Task<DependencyProbeResult>> probeExecutor,
        IClock clock,
        TimeSpan? cacheTtl = null,
        TimeSpan? probeTimeout = null)
    {
        _probeExecutor = probeExecutor ?? throw new ArgumentNullException(nameof(probeExecutor));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _connectionString = string.Empty;
        _cacheTtl = cacheTtl ?? DefaultCacheTtl;
        _probeTimeout = probeTimeout is { } pt && pt > TimeSpan.Zero ? pt : DefaultProbeTimeout;
    }

    /// <inheritdoc />
    public string Name => DependencyName;

    /// <inheritdoc />
    public IReadOnlySet<OperationFamily> AffectedFamilies => Families;

    /// <inheritdoc />
    public void InvalidateCache() => _cached = null;

    /// <inheritdoc />
    public async Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = _clock.UtcNow;
        CachedProbeEntry? cached = _cached;
        if (_cacheTtl > TimeSpan.Zero && cached is not null && now < cached.ExpiresAtUtc)
        {
            return cached.Result;
        }

        await _probeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            now = _clock.UtcNow;
            cached = _cached;
            if (_cacheTtl > TimeSpan.Zero && cached is not null && now < cached.ExpiresAtUtc)
            {
                return cached.Result;
            }

            DependencyProbeResult fresh = await ExecuteBoundedProbeAsync(now, cancellationToken).ConfigureAwait(false);
            if (_cacheTtl > TimeSpan.Zero)
            {
                _cached = new CachedProbeEntry(fresh, _clock.UtcNow + _cacheTtl);
            }

            return fresh;
        }
        finally
        {
            _probeLock.Release();
        }
    }

    private async Task<DependencyProbeResult> ExecuteBoundedProbeAsync(
        DateTimeOffset checkedAt,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_probeTimeout);

        try
        {
            return _probeExecutor is not null
                ? await _probeExecutor(checkedAt, timeoutCts.Token).ConfigureAwait(false)
                : await ExecuteFreshProbeAsync(checkedAt, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new DependencyProbeResult(
                Name,
                IsHealthy: false,
                Reason: "PostgreSQL database probe timed out.",
                CheckedAtUtc: checkedAt);
        }
    }

    private async Task<DependencyProbeResult> ExecuteFreshProbeAsync(DateTimeOffset checkedAt, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = new NpgsqlConnection(_connectionString);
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

            if (_writeAuthorityGuard is not null)
            {
                var alignment = await _writeAuthorityGuard.CheckAlignmentAsync(cancellationToken).ConfigureAwait(false);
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

    internal static string ApplyBoundedTimeouts(string connectionString, TimeSpan timeout)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return connectionString ?? string.Empty;
        }

        try
        {
            int seconds = Math.Max(1, (int)Math.Ceiling(timeout.TotalSeconds));
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            builder.Timeout = builder.Timeout > 0 ? Math.Min(builder.Timeout, seconds) : seconds;
            builder.CommandTimeout = builder.CommandTimeout > 0 ? Math.Min(builder.CommandTimeout, seconds) : seconds;
            return builder.ConnectionString;
        }
        catch (ArgumentException)
        {
            return connectionString;
        }
    }

    private sealed record CachedProbeEntry(DependencyProbeResult Result, DateTimeOffset ExpiresAtUtc);
}

/// <summary>
/// Mandatory validation and terminology readiness probe affecting write and validation families while leaving
/// independently healthy read families unaffected (<c>CORE-FEAT-749</c>, <c>CORE-FEAT-750</c>).
/// Supports short-interval single-flight TTL caching, bounded probe timeouts, and cache invalidation on
/// explicit requalification.
/// </summary>
public sealed class KernelValidationReadinessDependency : IOperationFamilyReadinessDependency, ICachedReadinessDependency
{
    /// <summary>Canonical dependency name for mandatory validation and terminology readiness.</summary>
    public const string DependencyName = "mandatory-validation-and-terminology";

    /// <summary>Default probe cache duration.</summary>
    public static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromSeconds(5);

    /// <summary>Default upper bound for a single validation/terminology readiness probe attempt.</summary>
    public static readonly TimeSpan DefaultProbeTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Deterministic, non-empty tenant identifier used exclusively for read-only RLS-scoped readiness probes
    /// against terminology, standards, and validation tables.
    /// </summary>
    public static readonly TenantId ProbeTenantId = new(Guid.Parse("00000000-0000-0000-0000-000000000001"));

    private static readonly ValidationRunId ProbeRunId = new(Guid.Parse("00000000-0000-0000-0000-000000000001"));

    private static readonly IReadOnlySet<OperationFamily> Families = new HashSet<OperationFamily>
    {
        OperationFamily.ClinicalWrite,
        OperationFamily.ValidationAndTerminology,
    };

    private readonly Func<CancellationToken, Task<(bool IsHealthy, string Reason)>> _probeCallback;
    private readonly IClock _clock;
    private readonly string _name;
    private readonly TimeSpan _cacheTtl;
    private readonly TimeSpan _probeTimeout;
    private readonly SemaphoreSlim _probeLock = new(1, 1);
    private volatile CachedValidationProbeEntry? _cached;

    /// <summary>Creates a mandatory validation and terminology readiness dependency with a rich health/reason callback.</summary>
    public KernelValidationReadinessDependency(
        Func<CancellationToken, Task<(bool IsHealthy, string Reason)>> probeCallback,
        IClock clock,
        string name = DependencyName,
        TimeSpan? cacheTtl = null,
        TimeSpan? probeTimeout = null)
    {
        _probeCallback = probeCallback ?? throw new ArgumentNullException(nameof(probeCallback));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _name = string.IsNullOrWhiteSpace(name) ? DependencyName : name;
        _cacheTtl = cacheTtl ?? DefaultCacheTtl;
        _probeTimeout = probeTimeout is { } pt && pt > TimeSpan.Zero ? pt : DefaultProbeTimeout;
    }

    /// <summary>Creates a mandatory validation and terminology readiness dependency with a boolean health callback.</summary>
    public KernelValidationReadinessDependency(
        Func<CancellationToken, Task<bool>> probeCallback,
        IClock clock,
        string name = DependencyName,
        TimeSpan? cacheTtl = null,
        TimeSpan? probeTimeout = null)
        : this(
            WrapBooleanProbe(probeCallback),
            clock,
            name,
            cacheTtl,
            probeTimeout)
    {
    }

    private static Func<CancellationToken, Task<(bool IsHealthy, string Reason)>> WrapBooleanProbe(
        Func<CancellationToken, Task<bool>> probeCallback)
    {
        ArgumentNullException.ThrowIfNull(probeCallback);
        return async ct =>
        {
            bool healthy = await probeCallback(ct).ConfigureAwait(false);
            return healthy
                ? (true, "Mandatory validation and terminology dependencies are healthy.")
                : (false, "Mandatory validation or terminology dependency is unavailable.");
        };
    }

    /// <summary>
    /// Creates a live validation and terminology probe that executes read-only checks against the real
    /// <see cref="IConceptRegistry"/> (terminology), <see cref="IStandardsRegistry"/> (standards), and
    /// <see cref="IValidationFindings"/> (validation findings ledger) stores.
    /// </summary>
    public static Func<CancellationToken, Task<(bool IsHealthy, string Reason)>> CreateLiveRegistryProbe(
        IConceptRegistry? conceptRegistry,
        IStandardsRegistry? standardsRegistry,
        IValidationFindings? validationFindings) =>
        async ct =>
        {
            if (conceptRegistry is null || standardsRegistry is null || validationFindings is null)
            {
                return (false, "Mandatory validation/terminology services (IConceptRegistry, IStandardsRegistry, IValidationFindings) are not registered.");
            }

            try
            {
                _ = await conceptRegistry
                    .FindCodeSystemVersionAsync(ProbeTenantId, "urn:cadence:readiness-probe", "probe", ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (false, $"Terminology concept registry probe failed ({ex.GetType().Name}).");
            }

            try
            {
                _ = await standardsRegistry
                    .FindStandardVersionAsync(ProbeTenantId, "__readiness_probe__", "0.0.0", ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (false, $"Standards registry probe failed ({ex.GetType().Name}).");
            }

            try
            {
                _ = await validationFindings
                    .FindRunAsync(ProbeTenantId, ProbeRunId, ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (false, $"Validation findings ledger probe failed ({ex.GetType().Name}).");
            }

            return (true, "Terminology (IConceptRegistry), standards (IStandardsRegistry), and validation (IValidationFindings) probes passed.");
        };

    /// <inheritdoc />
    public string Name => _name;

    /// <inheritdoc />
    public IReadOnlySet<OperationFamily> AffectedFamilies => Families;

    /// <inheritdoc />
    public void InvalidateCache() => _cached = null;

    /// <inheritdoc />
    public async Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = _clock.UtcNow;
        CachedValidationProbeEntry? cached = _cached;
        if (_cacheTtl > TimeSpan.Zero && cached is not null && now < cached.ExpiresAtUtc)
        {
            return cached.Result;
        }

        await _probeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            now = _clock.UtcNow;
            cached = _cached;
            if (_cacheTtl > TimeSpan.Zero && cached is not null && now < cached.ExpiresAtUtc)
            {
                return cached.Result;
            }

            DependencyProbeResult fresh = await ExecuteBoundedProbeAsync(now, cancellationToken).ConfigureAwait(false);
            if (_cacheTtl > TimeSpan.Zero)
            {
                _cached = new CachedValidationProbeEntry(fresh, _clock.UtcNow + _cacheTtl);
            }

            return fresh;
        }
        finally
        {
            _probeLock.Release();
        }
    }

    private async Task<DependencyProbeResult> ExecuteBoundedProbeAsync(
        DateTimeOffset checkedAt,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_probeTimeout);

        try
        {
            (bool healthy, string reason) = await _probeCallback(timeoutCts.Token).ConfigureAwait(false);
            string defaultReason = healthy
                ? "Mandatory validation and terminology dependencies are healthy."
                : "Mandatory validation or terminology dependency is unavailable.";
            string normalizedReason = string.IsNullOrWhiteSpace(reason) ? defaultReason : reason;
            return new DependencyProbeResult(Name, healthy, normalizedReason, checkedAt);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new DependencyProbeResult(
                Name,
                false,
                "Mandatory validation and terminology readiness probe timed out.",
                checkedAt);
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

    private sealed record CachedValidationProbeEntry(DependencyProbeResult Result, DateTimeOffset ExpiresAtUtc);
}
