using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Cadence.Kernel.Persistence.Commands;

internal sealed partial class KernelCommandTransaction
{
    public async Task<TAggregate?> FindAsync<TAggregate>(object id, CancellationToken cancellationToken)
        where TAggregate : AggregateRootBase
    {
        ArgumentNullException.ThrowIfNull(id);
        Claim(typeof(TAggregate), KernelAuditAndEventStager.KeyText(id));
        var store = await StoreForAsync(typeof(TAggregate), cancellationToken).ConfigureAwait(false);
        return await store.Set<TAggregate>().FindAsync([id], cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ExistsAsync<TAggregate>(object id, CancellationToken cancellationToken)
        where TAggregate : AggregateRootBase
    {
        ArgumentNullException.ThrowIfNull(id);
        var store = await StoreForAsync(typeof(TAggregate), cancellationToken).ConfigureAwait(false);
        var found = await store.Set<TAggregate>().FindAsync([id], cancellationToken).ConfigureAwait(false);
        if (found is not null && !_claimed.Contains((typeof(TAggregate), KernelAuditAndEventStager.KeyText(id))))
        {
            store.Entry(found).State = EntityState.Detached;
        }

        return found is not null;
    }

    public async Task<TAggregate?> ReadAsync<TAggregate>(object id, CancellationToken cancellationToken)
        where TAggregate : AggregateRootBase
    {
        ArgumentNullException.ThrowIfNull(id);
        var store = await StoreForAsync(typeof(TAggregate), cancellationToken).ConfigureAwait(false);
        var key = store.Model.FindEntityType(typeof(TAggregate))?.FindPrimaryKey()?.Properties.Single().Name
            ?? throw new InvalidOperationException($"{typeof(TAggregate).Name} has no single-column key.");
        return await store.Set<TAggregate>().AsNoTracking()
            .SingleOrDefaultAsync(e => EF.Property<object>(e, key) == id, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TAggregate>> ReadAllAsync<TAggregate>(
        Expression<Func<TAggregate, bool>> filter, CancellationToken cancellationToken)
        where TAggregate : AggregateRootBase
    {
        ArgumentNullException.ThrowIfNull(filter);
        var store = await StoreForAsync(typeof(TAggregate), cancellationToken).ConfigureAwait(false);
        return await store.Set<TAggregate>().AsNoTracking().Where(filter).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TAggregate?> ReadHeadAsync<TAggregate>(object id, CancellationToken cancellationToken)
        where TAggregate : AggregateRootBase
    {
        ArgumentNullException.ThrowIfNull(id);
        var store = await StoreForAsync(typeof(TAggregate), cancellationToken).ConfigureAwait(false);
        var key = store.Model.FindEntityType(typeof(TAggregate))?.FindPrimaryKey()?.Properties.Single().Name
            ?? throw new InvalidOperationException($"{typeof(TAggregate).Name} has no single-column key.");
        return await store.Set<TAggregate>().AsNoTracking().IgnoreAutoIncludes()
            .SingleOrDefaultAsync(e => EF.Property<object>(e, key) == id, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TAggregate>> ReadAllHeadAsync<TAggregate>(
        Expression<Func<TAggregate, bool>> filter, CancellationToken cancellationToken)
        where TAggregate : AggregateRootBase
    {
        ArgumentNullException.ThrowIfNull(filter);
        var store = await StoreForAsync(typeof(TAggregate), cancellationToken).ConfigureAwait(false);
        return await store.Set<TAggregate>().AsNoTracking().IgnoreAutoIncludes().Where(filter).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task LockAsync<TAggregate>(object id, CancellationToken cancellationToken)
        where TAggregate : AggregateRootBase
    {
        ArgumentNullException.ThrowIfNull(id);
        await LockExclusiveAsync(AdvisoryLockKey(Command.TenantId, typeof(TAggregate), KernelAuditAndEventStager.KeyText(id)), cancellationToken).ConfigureAwait(false);
    }

    public async Task LockCollectionAsync(CollectionInstanceId instance, CancellationToken cancellationToken)
    {
        if (_claimed.Count > 0 || _sharedKeys.Count > 0)
        {
            throw new InvalidOperationException(
                $"K-TX-1: {execution.CommandType} must lock its form instance before it reads, adds or locks anything else (ADR-2622).");
        }

        await LockExclusiveAsync(AdvisoryLockKey(Command.TenantId, typeof(CollectionInstance), KernelAuditAndEventStager.KeyText(instance)), cancellationToken).ConfigureAwait(false);
        _collection = instance;
    }

    public async Task ShareScopesAsync(IReadOnlyList<NodeRef> scopes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        if (_scopeLocked)
        {
            throw new InvalidOperationException(
                $"K-TX-4: {execution.CommandType} holds a lock scope exclusively; it cannot also share scope locks, so locks cannot deadlock (ADR-2621).");
        }

        await HoldConnectionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var key in scopes.Select(scope => ScopeLockKey(Command.TenantId, scope)).Where(key => !_sharedKeys.Contains(key)))
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_lock_shared({key})", cancellationToken).ConfigureAwait(false);
            _sharedKeys.Add(key);
        }
    }

    public async Task LockScopeAsync(NodeRef scope, CancellationToken cancellationToken)
    {
        await LockExclusiveAsync(ScopeLockKey(Command.TenantId, scope), cancellationToken).ConfigureAwait(false);
        _scopeLocked = true;
        _lockedScope = scope;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_lockKey is { } key)
            {
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock({key})").ConfigureAwait(false);
            }

            foreach (var shared in _sharedKeys)
            {
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock_shared({shared})").ConfigureAwait(false);
            }
        }
        catch (NpgsqlException)
        {
            // A broken connection has already lost its session locks; a healthy one is reset when it returns to the pool.
        }
        finally
        {
            foreach (var (_, context) in _modules)
            {
                await context.DisposeAsync().ConfigureAwait(false);
            }

            if (_connectionHeld)
            {
                await db.Database.CloseConnectionAsync().ConfigureAwait(false);
            }

            await db.DisposeAsync().ConfigureAwait(false);
        }
    }

    internal static long AdvisoryLockKey(TenantId tenant, Type aggregateType, string id)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{tenant}:{aggregateType.FullName}:{id}"));
        return BinaryPrimitives.ReadInt64BigEndian(digest);
    }

    internal static long ScopeLockKey(TenantId tenant, NodeRef scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{tenant}:lock-scope:{scope.Kind}:{scope.Id}"));
        return BinaryPrimitives.ReadInt64BigEndian(digest);
    }

    private async Task LockExclusiveAsync(long key, CancellationToken cancellationToken)
    {
        if (_lockKey is { } held)
        {
            if (held == key)
            {
                return;
            }

            throw new InvalidOperationException(
                $"K-TX-4: {execution.CommandType} already holds an exclusive lock; a command takes at most one, so locks cannot deadlock.");
        }

        if (_sharedKeys.Count > 0)
        {
            throw new InvalidOperationException(
                $"K-TX-4: {execution.CommandType} shares scope locks; it cannot also take an exclusive lock (ADR-2621).");
        }

        await HoldConnectionAsync(cancellationToken).ConfigureAwait(false);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_lock({key})", cancellationToken).ConfigureAwait(false);
        _lockKey = key;
    }

    private async Task HoldConnectionAsync(CancellationToken cancellationToken)
    {
        if (!_connectionHeld)
        {
            await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            _connectionHeld = true;
        }
    }

    private async Task<DbContext> StoreForAsync(Type aggregateType, CancellationToken cancellationToken)
    {
        var store = StoreFor(aggregateType);
        if (!ReferenceEquals(store, db))
        {
            await HoldConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        return store;
    }

    private DbContext StoreFor(Type aggregateType)
    {
        if (db.Model.FindEntityType(aggregateType) is not null)
        {
            return db;
        }

        foreach (var (_, context) in _modules)
        {
            if (context.Model.FindEntityType(aggregateType) is not null)
            {
                return context;
            }
        }

        foreach (var store in moduleStores ?? [])
        {
            if (_modules.Exists(m => ReferenceEquals(m.Store, store)))
            {
                continue;
            }

            var context = store.Create(db.Database.GetDbConnection());
            _modules.Add((store, context));
            if (context.Model.FindEntityType(aggregateType) is not null)
            {
                return context;
            }
        }

        throw new InvalidOperationException(
            $"{aggregateType.Name} is mapped neither by the kernel nor by a registered module command store (ADR-2600).");
    }

    private void Claim(Type type, string key)
    {
        var multiContext = new KernelMultiAggregateContext(execution, _claimed, _collection, _scopeLocked, _lockedScope);
        foreach (var rule in _multiAggregateRules)
        {
            if (rule.TryClaim(multiContext, type, key))
            {
                _claimed.Add((type, key));
                return;
            }
        }

        if (_claimed.Count > 0 && !_claimed.Contains((type, key)))
        {
            var claimed = _claimed.First();
            throw new InvalidOperationException(
                $"K-TX-1: {execution.CommandType} already changes {claimed.Type.Name} {claimed.Key}; it cannot also change {type.Name} {key}. Use an event-driven saga.");
        }

        _claimed.Add((type, key));
    }
}
