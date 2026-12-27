using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence.Commands;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// K-TX-1 multi-aggregate rule (ADR-KERNEL-20261227-query-assertions-join-the-module-command) permitting a command that
/// changes one module aggregate to add the one kernel query <see cref="Assertion"/> that states the change.
/// </summary>
internal sealed class ModuleQueryAssertionMultiAggregateRule : IKernelMultiAggregateRule
{
    public int Order => 45;

    public bool TryClaim(KernelMultiAggregateContext context, Type type, string key) =>
        type == typeof(Assertion)
        && !context.ScopeLocked
        && context.Collection is null
        && context.Claimed.Count == 1
        && context.Claimed.All(c => c.Type.Assembly != typeof(Assertion).Assembly);

    public bool TryOrder(
        KernelMultiAggregateContext context,
        IReadOnlyList<(EntityEntry<AggregateRootBase> Entry, string? Module)> changed,
        out List<(EntityEntry<AggregateRootBase> Entry, string? Module)> ordered)
    {
        ordered = [];
        var assertions = changed.Where(c => c.Module is null && c.Entry.Entity is Assertion).ToList();
        var modules = changed.Where(c => c.Module is not null).ToList();
        if (assertions.Count == 0 || modules.Count == 0)
        {
            return false;
        }

        if (changed.Count != 2
            || modules[0].Entry.State == EntityState.Deleted
            || assertions[0].Entry.State != EntityState.Added
            || assertions[0].Entry.Entity is not Assertion { Kind: AssertionKind.Queried or AssertionKind.QueryAnswered })
        {
            throw new InvalidOperationException(
                $"K-TX-1: {context.Execution.CommandType} may add only the one query assertion that states its change to one module aggregate (ADR-KERNEL-20261227).");
        }

        ordered = [modules[0], assertions[0]];
        return true;
    }

    /// <summary>
    /// An assertion's own events stay about the assertion, so those who subscribe to assertions still hear of queries.
    /// </summary>
    public ChangedAggregate? SubjectOf(object domainEvent, IReadOnlyList<ChangedAggregate> changed) =>
        domainEvent is AssertionMade or AssertionRetracted ? changed.Single(c => c.Type == nameof(Assertion)) : null;
}
