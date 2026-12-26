using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Knowledge;
using Cadence.Kernel.Persistence.Commands;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Kernel.Persistence.Knowledge;

/// <summary>
/// K-TX-1 multi-aggregate rule permitting <see cref="ImportCodeSystemVersion"/> with
/// <see cref="ImportCodeSystemVersion.AutoRegisterCodeSystem"/> to atomically create the owning
/// <see cref="CodeSystem"/> (when absent) and its <see cref="CodeSystemVersion"/> in one audited transaction.
/// </summary>
internal sealed class CodeSystemVersionImportMultiAggregateRule : IKernelMultiAggregateRule
{
    public int Order => 15;

    public bool TryClaim(KernelMultiAggregateContext context, Type type, string key)
    {
        if (context.Execution.Command is not ImportCodeSystemVersion { AutoRegisterCodeSystem: not null } import)
        {
            return false;
        }

        var isTargetCodeSystem = type == typeof(CodeSystem)
            && key == KernelAuditAndEventStager.KeyText(import.CodeSystemId)
            && !context.Claimed.Any(c => c.Type == typeof(CodeSystem) && c.Key != key);
        var isTargetVersion = type == typeof(CodeSystemVersion)
            && key == KernelAuditAndEventStager.KeyText(import.CodeSystemVersionId)
            && !context.Claimed.Any(c => c.Type == typeof(CodeSystemVersion) && c.Key != key);
        if (!isTargetCodeSystem && !isTargetVersion)
        {
            throw new InvalidOperationException(
                $"K-TX-1: {context.Execution.CommandType} may create only CodeSystem {import.CodeSystemId} and CodeSystemVersion {import.CodeSystemVersionId}, not {type.Name} {key}.");
        }

        return true;
    }

    public bool TryOrder(
        KernelMultiAggregateContext context,
        IReadOnlyList<(EntityEntry<AggregateRootBase> Entry, string? Module)> changed,
        out List<(EntityEntry<AggregateRootBase> Entry, string? Module)> ordered)
    {
        if (context.Execution.Command is not ImportCodeSystemVersion { AutoRegisterCodeSystem: not null } import)
        {
            ordered = [];
            return false;
        }

        if (changed.Count == 0)
        {
            ordered = [];
            return true;
        }

        var codeSystemEntries = changed
            .Where(c => c.Module is null
                && c.Entry.State == EntityState.Added
                && c.Entry.Entity is CodeSystem cs
                && cs.Id == import.CodeSystemId)
            .ToList();
        var versionEntries = changed
            .Where(c => c.Module is null
                && c.Entry.State == EntityState.Added
                && c.Entry.Entity is CodeSystemVersion csv
                && csv.Id == import.CodeSystemVersionId
                && csv.CodeSystemId == import.CodeSystemId)
            .ToList();

        if (versionEntries.Count != 1 || codeSystemEntries.Count > 1 || changed.Count != codeSystemEntries.Count + versionEntries.Count)
        {
            throw new InvalidOperationException(
                $"K-TX-1: {context.Execution.CommandType} may write only CodeSystem {import.CodeSystemId} (optional) and CodeSystemVersion {import.CodeSystemVersionId}.");
        }

        ordered = codeSystemEntries.Count == 1
            ? [codeSystemEntries[0], versionEntries[0]]
            : [versionEntries[0]];
        return true;
    }
}
