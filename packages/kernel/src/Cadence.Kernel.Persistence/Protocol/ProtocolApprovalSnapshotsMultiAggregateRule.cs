using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Persistence.Commands;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Kernel.Persistence.Protocol;

/// <summary>
/// K-TX-1 multi-aggregate rule (ADR-2809) permitting a <see cref="ProtocolVersion"/> approval to atomically add its
/// bound immutable <see cref="FormVersionSnapshot"/> aggregates.
/// </summary>
internal sealed class ProtocolApprovalSnapshotsMultiAggregateRule : IKernelMultiAggregateRule
{
    public int Order => 50;

    public bool TryClaim(KernelMultiAggregateContext context, Type type, string key) =>
        type == typeof(FormVersionSnapshot)
        && context.Claimed.All(c => c.Type == typeof(ProtocolVersion) || c.Type == typeof(FormVersionSnapshot))
        && context.Claimed.Count(c => c.Type == typeof(ProtocolVersion)) == 1;

    public bool TryOrder(
        KernelMultiAggregateContext context,
        IReadOnlyList<(EntityEntry<AggregateRootBase> Entry, string? Module)> changed,
        out List<(EntityEntry<AggregateRootBase> Entry, string? Module)> ordered)
    {
        if (changed.Count <= 1)
        {
            ordered = [];
            return false;
        }

        var protocolEntry = changed.SingleOrDefault(c => c.Module is null && c.Entry.State == EntityState.Modified && c.Entry.Entity is ProtocolVersion);
        if (protocolEntry.Entry?.Entity is ProtocolVersion protocol)
        {
            var snapshots = changed.Where(c => c.Entry.Entity is FormVersionSnapshot).ToList();
            if (snapshots.Count == changed.Count - 1
                && snapshots.All(s => s.Module is null
                    && s.Entry.State == EntityState.Added
                    && ((FormVersionSnapshot)s.Entry.Entity).ProtocolVersionId == protocol.Id
                    && ((FormVersionSnapshot)s.Entry.Entity).TenantId == protocol.TenantId
                    && ((FormVersionSnapshot)s.Entry.Entity).StudyId == protocol.StudyId))
            {
                ordered = [protocolEntry, .. snapshots.OrderBy(s => ((FormVersionSnapshot)s.Entry.Entity).Id)];
                return true;
            }
        }

        ordered = [];
        return false;
    }
}
