using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Domain.Entities;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// Hydrates <see cref="CollectionInstance.Members"/> and <see cref="Observation.Revisions"/> via two flat single-table
/// queries instead of EF Core's <c>AutoInclude()</c> outer joins, avoiding PostgreSQL Row-Level Security nested-loop
/// plan degradation when <c>pg_stats</c> is skewed toward an earlier tenant.
/// </summary>
internal static class CollectionInstanceQueryExtensions
{
    public static async Task<List<CollectionInstance>> ToListWithMembersAsync(
        this IQueryable<CollectionInstance> query,
        KernelDbContext db,
        CancellationToken cancellationToken)
    {
        var instances = await query
            .IgnoreAutoIncludes()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (instances.Count == 0)
        {
            return instances;
        }

        var tenantId = instances[0].TenantId;
        var instanceIds = instances.Select(i => i.Id).ToList();
        var members = await db.Set<CollectionInstanceMember>().AsNoTracking()
            .Where(m => m.TenantId == tenantId && instanceIds.Contains(m.CollectionInstanceId))
            .OrderBy(m => m.JoinedAt)
            .ThenBy(m => m.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var byInstance = members.ToLookup(m => m.CollectionInstanceId);
        foreach (var instance in instances)
        {
            instance.HydrateMembers(byInstance[instance.Id]);
        }

        return instances;
    }

    public static async Task<List<Observation>> ToListWithRevisionsAsync(
        this IQueryable<Observation> query,
        KernelDbContext db,
        CancellationToken cancellationToken)
    {
        var observations = await query
            .IgnoreAutoIncludes()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (observations.Count == 0)
        {
            return observations;
        }

        var tenantId = observations[0].TenantId;
        var observationIds = observations.Select(o => o.Id).ToList();
        var revisions = await db.Set<ObservationRevision>().AsNoTracking()
            .Where(r => r.TenantId == tenantId && observationIds.Contains(r.ObservationId))
            .OrderBy(r => r.Number)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var byObservation = revisions.ToLookup(r => r.ObservationId);
        foreach (var observation in observations)
        {
            observation.HydrateRevisions(byObservation[observation.Id]);
        }

        return observations;
    }
}
