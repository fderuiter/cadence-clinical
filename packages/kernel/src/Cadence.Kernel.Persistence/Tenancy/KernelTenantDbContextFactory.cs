using System;
using System.Collections.Generic;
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
}
