using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Tenancy;

/// <summary>
/// Creates kernel contexts already bound to a tenant (K-ID-2). Kernel code creates contexts only through this
/// factory: the command pipeline for the command's tenant, and system jobs for each tenant in turn.
/// </summary>
internal sealed class KernelTenantDbContextFactory(IDbContextFactory<KernelDbContext> contextFactory)
{
    private readonly AsyncLocal<KernelDbContext?> _leasedContext = new();

    /// <summary>A context whose connections see and write only <paramref name="tenant"/>'s rows, holding one leased connection until disposal.</summary>
    public KernelDbContext Create(TenantId tenant)
    {
        var db = contextFactory.CreateDbContext();
        db.BindTenant(tenant);
        db.EnableConnectionLease();
        return db;
    }

    /// <summary>
    /// Creates a tenant-bound context and opens its leased relational connection asynchronously so every query in the
    /// scope reuses one open session until context disposal (ADR-2668).
    /// </summary>
    public async ValueTask<KernelDbContext> CreateLeasedAsync(TenantId tenant, CancellationToken cancellationToken = default)
    {
        var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            db.BindTenant(tenant);
            db.EnableConnectionLease();
            await db.AcquireConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
            return db;
        }
        catch
        {
            await db.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Binds an open tenant-scoped <see cref="KernelDbContext"/> to the current async flow so read-only collaborators
    /// in the same tenant pass can reuse its leased connection without repeated <c>pg_catalog.set_config</c> churn.
    /// </summary>
    public IDisposable BindLeasedContext(KernelDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (db.Tenant is null)
        {
            throw new InvalidOperationException("K-ID-2: only a tenant-bound context can be leased.");
        }

        var previous = _leasedContext.Value;
        _leasedContext.Value = db;
        return new LeasedContextScope(_leasedContext, previous);
    }

    /// <summary>Returns the ambient leased context when one is bound to <paramref name="tenant"/>.</summary>
    public bool TryGetLeasedContext(TenantId tenant, [NotNullWhen(true)] out KernelDbContext? db)
    {
        var current = _leasedContext.Value;
        if (current is not null && current.Tenant == tenant)
        {
            db = current;
            return true;
        }

        db = null;
        return false;
    }

    /// <summary>
    /// Every tenant id, for jobs that visit tenants one at a time (ADR-2250 rule 3). Reads through the database's
    /// tenant directory function; the connection itself sees no tenant's rows.
    /// </summary>
    public async Task<IReadOnlyList<TenantId>> ListTenantsAsync(CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.BindTenantDirectory();
        var ids = await db.Database
            .SqlQueryRaw<Guid>($"SELECT t AS \"Value\" FROM {KernelDbContext.Schema}.{TenantIsolationSql.DirectoryFunction}() AS t")
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. ids.Select(id => new TenantId(id))];
    }

    private sealed class LeasedContextScope(AsyncLocal<KernelDbContext?> slot, KernelDbContext? previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                slot.Value = previous;
            }
        }
    }
}
