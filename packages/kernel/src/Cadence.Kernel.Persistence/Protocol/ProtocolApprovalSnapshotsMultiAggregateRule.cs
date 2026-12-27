using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Events;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Kernel.Persistence.Protocol;

/// <summary>
/// K-TX-1 multi-aggregate rule permitting a <see cref="ProtocolVersion"/> decision to commit with what it produces: an
/// approval with its immutable <see cref="FormVersionSnapshot"/> aggregates (ADR-2809), its own <see cref="Attestation"/>
/// and its capture <see cref="QualificationRequirement"/>s, and a withdrawal with its own attestation and the end of the
/// version's <see cref="Effectivity"/> aggregates (ADR-KERNEL-20261227-protocol-decisions-commit-as-one).
/// </summary>
internal sealed class ProtocolApprovalSnapshotsMultiAggregateRule : IKernelMultiAggregateRule
{
    public int Order => 50;

    public bool TryClaim(KernelMultiAggregateContext context, Type type, string key) =>
        Permitted(context.Execution.Command).Contains(type)
        && context.Claimed.Count(c => c.Type == typeof(ProtocolVersion)) == 1
        && context.Claimed.All(c => c.Type == typeof(ProtocolVersion) || Permitted(context.Execution.Command).Contains(c.Type));

    public bool TryOrder(
        KernelMultiAggregateContext context,
        IReadOnlyList<(EntityEntry<AggregateRootBase> Entry, string? Module)> changed,
        out List<(EntityEntry<AggregateRootBase> Entry, string? Module)> ordered)
    {
        ordered = [];
        if (changed.Count <= 1)
        {
            return false;
        }

        var decided = changed.Where(c => c.Module is null && c.Entry.State == EntityState.Modified && c.Entry.Entity is ProtocolVersion).ToList();
        if (decided.Count != 1)
        {
            return false;
        }

        var protocol = (ProtocolVersion)decided[0].Entry.Entity;
        var produced = changed.Where(c => c.Entry.Entity != protocol).ToList();
        if (produced.Exists(c => c.Module is not null || !Follows(protocol, c.Entry))
            || produced.Count(c => c.Entry.Entity is Attestation) > 1)
        {
            return false;
        }

        ordered = [decided[0], .. produced.OrderBy(c => Rank(c.Entry.Entity)).ThenBy(c => IdOf(c.Entry.Entity))];
        return true;
    }

    /// <summary>An event about something the decision produced is about that aggregate, as when a command of its own wrote it.</summary>
    public ChangedAggregate? SubjectOf(object domainEvent, IReadOnlyList<ChangedAggregate> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        NodeRef? subject = domainEvent switch
        {
            AttestationRecorded recorded => NodeRef.For(recorded.AttestationId),
            QualificationRequirementDefined defined => NodeRef.For(defined.RequirementId),
            EffectivityStatusChanged ended => NodeRef.For(ended.EffectivityId),
            _ => null,
        };
        return subject is null ? null : changed.FirstOrDefault(c => c.Subject?.Unversioned() == subject);
    }

    private static Type[] Permitted(ICommand command) => command switch
    {
        ApproveProtocolVersion => [typeof(FormVersionSnapshot), typeof(Attestation), typeof(QualificationRequirement)],
        WithdrawProtocolVersion => [typeof(Attestation), typeof(Effectivity)],
        _ => [typeof(FormVersionSnapshot)],
    };

    /// <summary>True when <paramref name="entry"/> is a consequence of exactly this decision on <paramref name="protocol"/>.</summary>
    private static bool Follows(ProtocolVersion protocol, EntityEntry<AggregateRootBase> entry) => entry.Entity switch
    {
        FormVersionSnapshot snapshot => entry.State == EntityState.Added
            && snapshot.TenantId == protocol.TenantId
            && snapshot.StudyId == protocol.StudyId
            && snapshot.ProtocolVersionId == protocol.Id,
        Attestation attestation => entry.State == EntityState.Added
            && attestation.TenantId == protocol.TenantId
            && attestation.Target == protocol.SignableTarget
            && attestation.Id == (protocol.Status == ProtocolVersionStatus.Withdrawn ? protocol.WithdrawalAttestationId : protocol.ApprovalAttestationId),
        QualificationRequirement requirement => entry.State == EntityState.Added
            && protocol.Status == ProtocolVersionStatus.Approved
            && requirement.TenantId == protocol.TenantId
            && requirement.ProtocolVersionId == protocol.Id,
        Effectivity effectivity => entry.State == EntityState.Modified
            && protocol.Status == ProtocolVersionStatus.Withdrawn
            && effectivity.TenantId == protocol.TenantId
            && effectivity.ProtocolVersionId == protocol.Id
            && effectivity.Status == EffectivityStatus.Withdrawn,
        _ => false,
    };

    private static int Rank(AggregateRootBase aggregate) => aggregate switch
    {
        Attestation => 0,
        FormVersionSnapshot => 1,
        _ => 2,
    };

    private static Guid IdOf(AggregateRootBase aggregate) => aggregate switch
    {
        Attestation attestation => attestation.Id.Value,
        FormVersionSnapshot snapshot => snapshot.Id.Value,
        QualificationRequirement requirement => requirement.Id.Value,
        Effectivity effectivity => effectivity.Id.Value,
        _ => Guid.Empty,
    };
}
