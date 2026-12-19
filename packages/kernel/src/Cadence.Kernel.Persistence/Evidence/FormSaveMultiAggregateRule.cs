using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Persistence.Commands;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// K-TX-1 multi-aggregate rule (ADR-2622) permitting a collection-locked form save to atomically change a
/// <see cref="CollectionInstance"/> and its member <see cref="Observation"/> aggregates.
/// </summary>
internal sealed class FormSaveMultiAggregateRule : IKernelMultiAggregateRule
{
    public int Order => 30;

    public bool TryClaim(KernelMultiAggregateContext context, Type type, string key)
    {
        if (context.Collection is not { } instance)
        {
            return false;
        }

        if (!(type == typeof(CollectionInstance) && key == KernelAuditAndEventStager.KeyText(instance))
            && type != typeof(Observation))
        {
            throw new InvalidOperationException(
                $"K-TX-1: {context.Execution.CommandType} changes form instance {instance}; it can change only that instance and its observations, not {type.Name} {key}.");
        }

        return true;
    }

    public bool TryOrder(
        KernelMultiAggregateContext context,
        IReadOnlyList<(EntityEntry<AggregateRootBase> Entry, string? Module)> changed,
        out List<(EntityEntry<AggregateRootBase> Entry, string? Module)> ordered)
    {
        if (changed.Count <= 1 || context.Collection is not { } id)
        {
            ordered = [];
            return false;
        }

        var instance = changed.Select(c => c.Entry.Entity)
            .OfType<CollectionInstance>()
            .SingleOrDefault(c => c.Id == id);
        if (instance is null)
        {
            throw new InvalidOperationException($"K-TX-1: {context.Execution.CommandType} changed {changed.Count} aggregates.");
        }

        var observations = changed.Where(c => c.Entry.Entity is Observation).ToList();
        if (observations.Count != changed.Count - 1
            || observations.Any(o => o.Module is not null
                || o.Entry.State == EntityState.Deleted
                || !instance.Contains(((Observation)o.Entry.Entity).Id)))
        {
            throw new InvalidOperationException(
                $"K-TX-1: {context.Execution.CommandType} may change form instance {instance.Id} and its member observations only (ADR-2622).");
        }

        ordered =
        [
            changed.Single(c => ReferenceEquals(c.Entry.Entity, instance)),
            .. observations.OrderBy(o => ((Observation)o.Entry.Entity).Id),
        ];
        return true;
    }
}
