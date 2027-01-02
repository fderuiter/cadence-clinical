using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Persistence.Commands;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// K-TX-1 multi-aggregate rule permitting <see cref="RecordObservationGroup"/> (<c>WORK-FEAT-755</c>) to atomically
/// create a parent group <see cref="Observation"/> and its descendant member <see cref="Observation"/> aggregates
/// ordered topologically (parents before children) so the self-referencing composite FK commits cleanly.
/// </summary>
internal sealed class ObservationGroupMultiAggregateRule : IKernelMultiAggregateRule
{
    public int Order => 35;

    public bool TryClaim(KernelMultiAggregateContext context, Type type, string key) =>
        string.Equals(context.Execution.CommandType, nameof(RecordObservationGroup), StringComparison.Ordinal)
        && type == typeof(Observation);

    public bool TryOrder(
        KernelMultiAggregateContext context,
        IReadOnlyList<(EntityEntry<AggregateRootBase> Entry, string? Module)> changed,
        out List<(EntityEntry<AggregateRootBase> Entry, string? Module)> ordered)
    {
        if (changed.Count <= 1
            || !string.Equals(context.Execution.CommandType, nameof(RecordObservationGroup), StringComparison.Ordinal))
        {
            ordered = [];
            return false;
        }

        if (changed.Any(c => c.Entry.Entity is not Observation || c.Module is not null || c.Entry.State != EntityState.Added))
        {
            throw new InvalidOperationException(
                $"K-TX-1: {context.Execution.CommandType} may only add new Observation aggregates.");
        }

        var byId = changed.ToDictionary(c => ((Observation)c.Entry.Entity).Id);
        var depthMemo = new Dictionary<ObservationId, int>(changed.Count);

        int DepthOf(ObservationId id)
        {
            if (depthMemo.TryGetValue(id, out var cached))
            {
                return cached;
            }

            var obs = (Observation)byId[id].Entry.Entity;
            int depth = obs.ParentGroupId is { } parentId && byId.ContainsKey(parentId)
                ? DepthOf(parentId) + 1
                : 0;
            depthMemo[id] = depth;
            return depth;
        }

        ordered = changed
            .OrderBy(c => DepthOf(((Observation)c.Entry.Entity).Id))
            .ThenBy(c => ((Observation)c.Entry.Entity).Id)
            .ToList();
        return true;
    }
}
