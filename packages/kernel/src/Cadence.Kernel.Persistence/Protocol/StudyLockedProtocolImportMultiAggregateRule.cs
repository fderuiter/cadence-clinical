using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Domain.Knowledge;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Kernel.Persistence.Protocol;

/// <summary>
/// K-TX-1 multi-aggregate rule permitting <see cref="ImportProtocolDraft"/> under a study scope lock to atomically
/// write its target <see cref="ProtocolVersion"/> and staged <see cref="Concept"/> aggregates.
/// </summary>
internal sealed class StudyLockedProtocolImportMultiAggregateRule : IKernelMultiAggregateRule
{
    public int Order => 20;

    public bool TryClaim(KernelMultiAggregateContext context, Type type, string key)
    {
        if (!IsStudyLockedProtocolImport(context, out var importDraft))
        {
            return false;
        }

        var isTargetVersion = type == typeof(ProtocolVersion)
            && key == KernelAuditAndEventStager.KeyText(importDraft.TargetVersionId)
            && !context.Claimed.Any(c => c.Type == typeof(ProtocolVersion) && c.Key != key);
        var isStagedConcept = type == typeof(Concept)
            && importDraft.StagedConcepts.Any(c => KernelAuditAndEventStager.KeyText(c.ConceptId) == key);
        if (!isTargetVersion && !isStagedConcept)
        {
            throw new InvalidOperationException(
                $"K-TX-1: {context.Execution.CommandType} under study scope lock {context.LockedScope} may change only protocol version {importDraft.TargetVersionId} and its staged concepts, not {type.Name} {key}.");
        }

        return true;
    }

    public bool TryOrder(
        KernelMultiAggregateContext context,
        IReadOnlyList<(EntityEntry<AggregateRootBase> Entry, string? Module)> changed,
        out List<(EntityEntry<AggregateRootBase> Entry, string? Module)> ordered)
    {
        if (!IsStudyLockedProtocolImport(context, out var importDraft))
        {
            ordered = [];
            return false;
        }

        if (changed.Count == 0)
        {
            ordered = [];
            return true;
        }

        var protocolEntries = changed
            .Where(c => c.Module is null
                && c.Entry.State is EntityState.Added or EntityState.Modified
                && c.Entry.Entity is ProtocolVersion pv
                && pv.Id == importDraft.TargetVersionId
                && pv.StudyId == importDraft.StudyId)
            .ToList();
        var allowedConcepts = importDraft.StagedConcepts.Select(c => c.ConceptId).ToHashSet();
        var conceptEntries = changed
            .Where(c => c.Module is null
                && c.Entry.State == EntityState.Added
                && c.Entry.Entity is Concept concept
                && allowedConcepts.Contains(concept.Id))
            .OrderBy(c => ((Concept)c.Entry.Entity).Id.Value)
            .ToList();
        if (protocolEntries.Count != 1 || conceptEntries.Count != changed.Count - 1)
        {
            throw new InvalidOperationException(
                $"K-TX-1: {context.Execution.CommandType} under a study scope lock may write only one target ProtocolVersion and its newly added Concept records.");
        }

        ordered = [protocolEntries[0], .. conceptEntries];
        return true;
    }

    private static bool IsStudyLockedProtocolImport(
        KernelMultiAggregateContext context,
        out ImportProtocolDraft importDraft)
    {
        if (context.Execution.Command is ImportProtocolDraft cmd
            && context.ScopeLocked
            && context.LockedScope is { Kind: NodeKinds.Study } scope
            && scope.Id == cmd.StudyId.Value)
        {
            importDraft = cmd;
            return true;
        }

        importDraft = null!;
        return false;
    }
}
