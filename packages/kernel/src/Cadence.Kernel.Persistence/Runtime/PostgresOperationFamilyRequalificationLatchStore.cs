using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;

using Npgsql;

namespace Cadence.Kernel.Persistence.Runtime;

/// <summary>
/// PostgreSQL-backed cluster-wide <see cref="IOperationFamilyRequalificationLatchStore"/> using insert-only
/// <c>kernel.operation_family_latch_events</c> (<c>CORE-FEAT-750</c>).
/// Ensures requalification latches survive host restarts and that platform-scoped requalification propagates across
/// every replica via durable monotonic sequence checks and PostgreSQL <c>NOTIFY</c>.
/// </summary>
public sealed class PostgresOperationFamilyRequalificationLatchStore(
    string connectionString,
    IClock clock,
    TimeSpan? cacheTtl = null,
    TimeSpan? queryTimeout = null) : IOperationFamilyRequalificationLatchStore
{
    /// <summary>PostgreSQL <c>NOTIFY</c> channel emitted whenever a latch transition is persisted.</summary>
    public const string NotifyChannel = "cadence_runtime_latch";

    /// <summary>Default short-interval cache TTL for durable latch reads.</summary>
    public static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromSeconds(2);

    /// <summary>Default upper bound for a durable latch store query or write.</summary>
    public static readonly TimeSpan DefaultQueryTimeout = TimeSpan.FromSeconds(2);

    private readonly TimeSpan _cacheTtl = cacheTtl ?? DefaultCacheTtl;
    private readonly TimeSpan _queryTimeout = queryTimeout is { } qt && qt > TimeSpan.Zero ? qt : DefaultQueryTimeout;
    private readonly string _boundedConnectionString = KernelDatabaseReadinessDependency.ApplyBoundedTimeouts(
        connectionString,
        queryTimeout is { } qt2 && qt2 > TimeSpan.Zero ? qt2 : DefaultQueryTimeout);
    private readonly ConcurrentDictionary<OperationFamily, CachedLatchEntry> _cache = new();
    private readonly SemaphoreSlim _queryLock = new(1, 1);

    /// <inheritdoc />
    public void InvalidateCache() => _cache.Clear();

    /// <inheritdoc />
    public async Task<OperationFamilyLatchState?> GetStateAsync(
        OperationFamily family,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_boundedConnectionString))
        {
            return null;
        }

        DateTimeOffset now = clock.UtcNow;
        if (_cacheTtl > TimeSpan.Zero
            && _cache.TryGetValue(family, out CachedLatchEntry? cached)
            && now < cached.ExpiresAtUtc)
        {
            return cached.State;
        }

        await _queryLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            now = clock.UtcNow;
            if (_cacheTtl > TimeSpan.Zero
                && _cache.TryGetValue(family, out cached)
                && now < cached.ExpiresAtUtc)
            {
                return cached.State;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_queryTimeout);

            try
            {
                await using var connection = new NpgsqlConnection(_boundedConnectionString);
                await connection.OpenAsync(timeoutCts.Token).ConfigureAwait(false);

                await using var cmd = new NpgsqlCommand(
                    """
                    SELECT sequence, requires_requalification, actor_id, reason, source_host, recorded_at_utc
                    FROM kernel.operation_family_latch_events
                    WHERE family = @family
                    ORDER BY sequence DESC
                    LIMIT 1;
                    """,
                    connection);
                cmd.Parameters.AddWithValue("family", family.ToString());

                OperationFamilyLatchState? state = null;
                await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(timeoutCts.Token).ConfigureAwait(false);
                if (await reader.ReadAsync(timeoutCts.Token).ConfigureAwait(false))
                {
                    state = new OperationFamilyLatchState(
                        Family: family,
                        RequiresRequalification: reader.GetBoolean(1),
                        Sequence: reader.GetInt64(0),
                        ActorId: reader.GetString(2),
                        Reason: reader.GetString(3),
                        SourceHost: reader.GetString(4),
                        UpdatedAtUtc: await reader.GetFieldValueAsync<DateTimeOffset>(5, timeoutCts.Token).ConfigureAwait(false));
                }

                if (_cacheTtl > TimeSpan.Zero)
                {
                    _cache[family] = new CachedLatchEntry(state, clock.UtcNow + _cacheTtl);
                }

                return state;
            }
            catch (PostgresException ex) when (string.Equals(ex.SqlState, "42P01", StringComparison.Ordinal))
            {
                // Table not yet migrated; cache null for TTL and fall back to local in-memory latch.
                CacheFailure(family);
                return null;
            }
            catch (NpgsqlException)
            {
                CacheFailure(family);
                return null;
            }
            catch (TimeoutException)
            {
                CacheFailure(family);
                return null;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                CacheFailure(family);
                return null;
            }
        }
        finally
        {
            _queryLock.Release();
        }
    }

    private void CacheFailure(OperationFamily family)
    {
        if (_cacheTtl > TimeSpan.Zero)
        {
            _cache[family] = new CachedLatchEntry(null, clock.UtcNow + _cacheTtl);
        }
    }

    /// <inheritdoc />
    public Task<OperationFamilyLatchState?> RecordLatchedAsync(
        OperationFamily family,
        string reason,
        string? sourceHost,
        CancellationToken cancellationToken = default) =>
        AppendEventAsync(
            family,
            requiresRequalification: true,
            actorId: "system:readiness-probe",
            reason: string.IsNullOrWhiteSpace(reason) ? "Dependency probe failed; write admission latched." : reason.Trim(),
            sourceHost: string.IsNullOrWhiteSpace(sourceHost) ? "Cadence.Host" : sourceHost.Trim(),
            cancellationToken);

    /// <inheritdoc />
    public Task<OperationFamilyLatchState?> RecordRequalifiedAsync(
        OperationFamily family,
        string actorId,
        string reason,
        string? sourceHost,
        CancellationToken cancellationToken = default) =>
        AppendEventAsync(
            family,
            requiresRequalification: false,
            actorId: string.IsNullOrWhiteSpace(actorId) ? "system:operator" : actorId.Trim(),
            reason: string.IsNullOrWhiteSpace(reason) ? "Operator-initiated requalification." : reason.Trim(),
            sourceHost: string.IsNullOrWhiteSpace(sourceHost) ? "Cadence.Host" : sourceHost.Trim(),
            cancellationToken);

    private async Task<OperationFamilyLatchState?> AppendEventAsync(
        OperationFamily family,
        bool requiresRequalification,
        string actorId,
        string reason,
        string sourceHost,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_boundedConnectionString))
        {
            return null;
        }

        DateTimeOffset now = clock.UtcNow;
        string truncatedReason = reason.Length > 2000 ? reason[..2000] : reason;
        string truncatedActor = actorId.Length > 256 ? actorId[..256] : actorId;
        string truncatedHost = sourceHost.Length > 128 ? sourceHost[..128] : sourceHost;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_queryTimeout);

        try
        {
            await using var connection = new NpgsqlConnection(_boundedConnectionString);
            await connection.OpenAsync(timeoutCts.Token).ConfigureAwait(false);

            await using var cmd = new NpgsqlCommand(
                $"""
                WITH inserted AS (
                    INSERT INTO kernel.operation_family_latch_events (
                        family, requires_requalification, actor_id, reason, source_host, recorded_at_utc)
                    VALUES (@family, @requires_requalification, @actor_id, @reason, @source_host, @recorded_at_utc)
                    RETURNING sequence
                )
                SELECT inserted.sequence, pg_notify('{NotifyChannel}', @family)
                FROM inserted;
                """,
                connection);
            cmd.Parameters.AddWithValue("family", family.ToString());
            cmd.Parameters.AddWithValue("requires_requalification", requiresRequalification);
            cmd.Parameters.AddWithValue("actor_id", truncatedActor);
            cmd.Parameters.AddWithValue("reason", truncatedReason);
            cmd.Parameters.AddWithValue("source_host", truncatedHost);
            cmd.Parameters.AddWithValue("recorded_at_utc", now);

            object? scalar = await cmd.ExecuteScalarAsync(timeoutCts.Token).ConfigureAwait(false);
            long sequence = Convert.ToInt64(scalar);
            var state = new OperationFamilyLatchState(
                Family: family,
                RequiresRequalification: requiresRequalification,
                Sequence: sequence,
                ActorId: truncatedActor,
                Reason: truncatedReason,
                SourceHost: truncatedHost,
                UpdatedAtUtc: now);

            if (_cacheTtl > TimeSpan.Zero)
            {
                _cache[family] = new CachedLatchEntry(state, clock.UtcNow + _cacheTtl);
            }
            else
            {
                _cache.TryRemove(family, out _);
            }

            return state;
        }
        catch (PostgresException ex) when (string.Equals(ex.SqlState, "42P01", StringComparison.Ordinal))
        {
            return null;
        }
        catch (NpgsqlException)
        {
            return null;
        }
        catch (TimeoutException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private sealed record CachedLatchEntry(OperationFamilyLatchState? State, DateTimeOffset ExpiresAtUtc);
}

/// <summary>
/// Thread-safe in-memory <see cref="IOperationFamilyRequalificationLatchStore"/> used by in-memory host
/// configurations (<c>EnableKernelPersistence=false</c>) and deterministic multi-replica/restart tests.
/// </summary>
public sealed class InMemoryOperationFamilyRequalificationLatchStore(
    IClock? clock = null) : IOperationFamilyRequalificationLatchStore
{
    private readonly IClock _clock = clock ?? SystemClock.Instance;
    private readonly ConcurrentDictionary<OperationFamily, OperationFamilyLatchState> _states = new();
    private long _sequence;

    /// <inheritdoc />
    public void InvalidateCache()
    {
    }

    /// <inheritdoc />
    public Task<OperationFamilyLatchState?> GetStateAsync(
        OperationFamily family,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_states.TryGetValue(family, out OperationFamilyLatchState? state) ? state : null);

    /// <inheritdoc />
    public Task<OperationFamilyLatchState?> RecordLatchedAsync(
        OperationFamily family,
        string reason,
        string? sourceHost,
        CancellationToken cancellationToken = default)
    {
        long seq = Interlocked.Increment(ref _sequence);
        var state = new OperationFamilyLatchState(
            Family: family,
            RequiresRequalification: true,
            Sequence: seq,
            ActorId: "system:readiness-probe",
            Reason: string.IsNullOrWhiteSpace(reason) ? "Dependency probe failed; write admission latched." : reason.Trim(),
            SourceHost: string.IsNullOrWhiteSpace(sourceHost) ? "Cadence.Host" : sourceHost.Trim(),
            UpdatedAtUtc: _clock.UtcNow);
        _states[family] = state;
        return Task.FromResult<OperationFamilyLatchState?>(state);
    }

    /// <inheritdoc />
    public Task<OperationFamilyLatchState?> RecordRequalifiedAsync(
        OperationFamily family,
        string actorId,
        string reason,
        string? sourceHost,
        CancellationToken cancellationToken = default)
    {
        long seq = Interlocked.Increment(ref _sequence);
        var state = new OperationFamilyLatchState(
            Family: family,
            RequiresRequalification: false,
            Sequence: seq,
            ActorId: string.IsNullOrWhiteSpace(actorId) ? "system:operator" : actorId.Trim(),
            Reason: string.IsNullOrWhiteSpace(reason) ? "Operator-initiated requalification." : reason.Trim(),
            SourceHost: string.IsNullOrWhiteSpace(sourceHost) ? "Cadence.Host" : sourceHost.Trim(),
            UpdatedAtUtc: _clock.UtcNow);
        _states[family] = state;
        return Task.FromResult<OperationFamilyLatchState?>(state);
    }
}
