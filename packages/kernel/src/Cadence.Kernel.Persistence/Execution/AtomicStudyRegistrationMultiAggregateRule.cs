using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Persistence.Commands;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Kernel.Persistence.Execution;

/// <summary>
/// K-TX-1 multi-aggregate rule permitting <see cref="RegisterStudyWithInitialProtocol"/> to atomically create a new
/// <see cref="Study"/> and its initial <see cref="ProtocolVersion"/>.
/// </summary>
internal sealed class AtomicStudyRegistrationMultiAggregateRule : IKernelMultiAggregateRule
{
    public int Order => 10;

    public bool TryClaim(KernelMultiAggregateContext context, Type type, string key)
    {
        if (context.Execution.Command is not RegisterStudyWithInitialProtocol registerStudy)
        {
            return false;
        }

        var isTargetStudy = type == typeof(Study)
            && key == KernelAuditAndEventStager.KeyText(registerStudy.StudyId)
            && !context.Claimed.Any(c => c.Type == typeof(Study) && c.Key != key);
        var isInitialProtocol = type == typeof(ProtocolVersion)
            && key == KernelAuditAndEventStager.KeyText(registerStudy.InitialVersionId)
            && !context.Claimed.Any(c => c.Type == typeof(ProtocolVersion) && c.Key != key);
        if (!isTargetStudy && !isInitialProtocol)
        {
            throw new InvalidOperationException(
                $"K-TX-1: {context.Execution.CommandType} may create only Study {registerStudy.StudyId} and its initial ProtocolVersion {registerStudy.InitialVersionId}, not {type.Name} {key}.");
        }

        return true;
    }

    public bool TryOrder(
        KernelMultiAggregateContext context,
        IReadOnlyList<(EntityEntry<AggregateRootBase> Entry, string? Module)> changed,
        out List<(EntityEntry<AggregateRootBase> Entry, string? Module)> ordered)
    {
        if (context.Execution.Command is not RegisterStudyWithInitialProtocol registerStudy)
        {
            ordered = [];
            return false;
        }

        if (changed.Count == 0)
        {
            ordered = [];
            return true;
        }

        var studyEntries = changed
            .Where(c => c.Module is null
                && c.Entry.State == EntityState.Added
                && c.Entry.Entity is Study study
                && study.Id == registerStudy.StudyId)
            .ToList();
        var protocolEntries = changed
            .Where(c => c.Module is null
                && c.Entry.State == EntityState.Added
                && c.Entry.Entity is ProtocolVersion pv
                && pv.Id == registerStudy.InitialVersionId
                && pv.StudyId == registerStudy.StudyId)
            .ToList();
        if (studyEntries.Count != 1 || protocolEntries.Count != 1 || changed.Count != 2)
        {
            throw new InvalidOperationException(
                $"K-TX-1: {context.Execution.CommandType} may write only the new Study {registerStudy.StudyId} and its initial ProtocolVersion {registerStudy.InitialVersionId}.");
        }

        ordered = [studyEntries[0], protocolEntries[0]];
        return true;
    }
}
