using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Recovery;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;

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
