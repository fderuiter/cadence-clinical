using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Domain.Entities;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// Read-only hydration helpers for <see cref="CollectionInstance"/> and <see cref="Observation"/> batches. Under forced
/// PostgreSQL Row-Level Security (<c>tenant_id = kernel.current_tenant_id()</c>), EF Core <c>AutoInclude</c>
/// <c>LEFT JOIN</c>s onto <c>collection_instance_members</c> or <c>observation_revisions</c> can degrade into
/// <c>O(N * M)</c> nested-loop sequential scans when <c>pg_stats</c> has not yet analyzed a newly populated tenant.
/// Loading parent rows and insert-only child rows in two flat single-table queries guarantees <c>O(N + M)</c> execution
/// regardless of planner statistics skew.
/// </summary>
internal static class CollectionInstanceQueryExtensions
{
    public static async Task<List<CollectionInstance>> ToListWithMembersAsync(
        this IQueryable<CollectionInstance> query,
        KernelDbContext db,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(db);

        var instances = await query
            .IgnoreAutoIncludes()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (instances.Count == 0)
        {
            return instances;
        }

        var instanceIds = instances.Select(i => i.Id).ToList();
        var members = await db.Set<CollectionInstanceMember>()
            .AsNoTracking()
            .Where(m => instanceIds.Contains(m.CollectionInstanceId))
            .OrderBy(m => m.JoinedAt)
            .ThenBy(m => m.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var membersByInstance = members.ToLookup(m => m.CollectionInstanceId);
        foreach (var instance in instances)
        {
            instance.HydrateMembers(membersByInstance[instance.Id]);
        }

        return instances;
    }

    public static async Task<List<Observation>> ToListWithRevisionsAsync(
        this IQueryable<Observation> query,
        KernelDbContext db,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(db);

        var observations = await query
            .IgnoreAutoIncludes()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (observations.Count == 0)
        {
            return observations;
        }

        var observationIds = observations.Select(o => o.Id).ToList();
        var revisions = await db.Set<ObservationRevision>()
            .AsNoTracking()
            .Where(r => observationIds.Contains(r.ObservationId))
            .OrderBy(r => r.Number)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var revisionsByObservation = revisions.ToLookup(r => r.ObservationId);
        foreach (var observation in observations)
        {
            observation.HydrateRevisions(revisionsByObservation[observation.Id]);
        }

        return observations;
    }
}
