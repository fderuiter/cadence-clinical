using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Clinical;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Application.Evidence;

/// <summary>
/// Handles <see cref="RecordObservationGroup"/> (<c>WORK-FEAT-755</c>): validates the recursive group tree via DFS
/// and checks existing ancestor chains under advisory lock to reject any direct or indirect cycle with
/// <see cref="ObservationErrors.GroupCycleDetected"/> (<c>422</c>), then atomically commits the valueless parent group
/// and all typed child members/nested groups in a single transaction.
/// </summary>
internal sealed class RecordObservationGroupHandler : ICommandHandler<RecordObservationGroup, ObservationGroupState>
{
    public async Task<CommandResult<ObservationGroupState>> HandleAsync(
        RecordObservationGroup command,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (command.Members is null || command.Members.Count == 0)
        {
            return ObservationErrors.GroupMembersRequired;
        }

        var proposedIds = new HashSet<ObservationId>();
        var externalParentIds = new HashSet<ObservationId>();
        var cycleError = ValidateSubmittedTreeForCycles(
            command.GroupObservationId,
            command.ParentGroupId,
            command.Members,
            proposedIds,
            externalParentIds);
        if (cycleError is not null)
        {
            return cycleError;
        }

        if (command.ParentGroupId is { } rootParentId)
        {
            await context.Work.LockAsync<Observation>(rootParentId, cancellationToken).ConfigureAwait(false);
        }
        else if (externalParentIds.Count == 1)
        {
            await context.Work.LockAsync<Observation>(externalParentIds.First(), cancellationToken).ConfigureAwait(false);
        }

        if (await context.Work.ReadAsync<Enrollment>(command.EnrollmentId, cancellationToken).ConfigureAwait(false) is not { } enrollment)
        {
            return ObservationErrors.EnrollmentUnknown;
        }

        if (await LocksInForce.RefusalAsync(
            context.Work,
            LockScopes.Covering(enrollment.StudyId, enrollment.StudySiteId, enrollment.Id),
            LocksInForce.DenyingWrites,
            ObservationErrors.Locked,
            nameof(RecordObservationGroup),
            NodeRef.For(enrollment.Id, enrollment.VersionIndex),
            cancellationToken).ConfigureAwait(false) is { } locked)
        {
            return locked;
        }

        if (await CaptureConditions.RefusalAsync(context.Work, enrollment.Id, nameof(RecordObservationGroup), cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        foreach (var externalParentId in externalParentIds.OrderBy(id => id.Value))
        {
            if (await RecordObservationHandler.ValidateParentGroupAsync(context.Work, enrollment, externalParentId, proposedIds, cancellationToken).ConfigureAwait(false) is { } parentError)
            {
                return parentError;
            }
        }

        foreach (var proposedId in proposedIds)
        {
            if (await context.Work.ExistsAsync<Observation>(proposedId, cancellationToken).ConfigureAwait(false))
            {
                return KernelErrors.AlreadyExists;
            }
        }

        var subjectResolution = await RecordObservationHandler.ResolveEncounterSubjectAsync(
            context.Work,
            enrollment,
            command.EncounterId,
            command.SubmittedParticipantId,
            command.ReasonForChange,
            cancellationToken).ConfigureAwait(false);
        if (!subjectResolution.IsSuccess)
        {
            return subjectResolution.Error!;
        }

        var (authoritativeParticipantId, reasonForChange) = subjectResolution.Value;

        var rootRecorded = Observation.RecordGroup(
            command.GroupObservationId,
            command.TenantId,
            enrollment.Id,
            authoritativeParticipantId,
            enrollment.StudyId,
            command.Concept,
            command.ObservedAt,
            reasonForChange,
            context.Actor.Id,
            context.RecordedAt,
            command.ObservedAtTimeZone,
            parentGroupId: command.ParentGroupId,
            encounterId: command.EncounterId);
        if (rootRecorded.Value is not { } rootGroup)
        {
            return rootRecorded.Error!;
        }

        var memberObservations = new List<Observation>();
        var buildError = await BuildMembersAsync(
            command,
            enrollment,
            authoritativeParticipantId,
            reasonForChange,
            rootGroup.Id,
            command.Members,
            memberObservations,
            context,
            cancellationToken).ConfigureAwait(false);
        if (buildError is not null)
        {
            return buildError;
        }

        context.Work.Add(rootGroup);
        context.Work.LinkInput(
            NodeRef.For(rootGroup.Concept.ConceptId, rootGroup.Concept.Version),
            LineageEdgeKind.DefinedBy,
            target: NodeRef.For(rootGroup.Id, 1));
        context.Work.Raise(
            new ObservationRecorded(
                rootGroup.TenantId, rootGroup.Id, rootGroup.EnrollmentId, rootGroup.ParticipantId, rootGroup.StudyId,
                rootGroup.Concept, rootGroup.Value, rootGroup.ObservedAt),
            rootGroup.ObservedAt);

        foreach (var member in memberObservations)
        {
            context.Work.Add(member);
            context.Work.LinkInput(
                NodeRef.For(member.Concept.ConceptId, member.Concept.Version),
                LineageEdgeKind.DefinedBy,
                target: NodeRef.For(member.Id, 1));
            context.Work.Raise(
                new ObservationRecorded(
                    member.TenantId, member.Id, member.EnrollmentId, member.ParticipantId, member.StudyId,
                    member.Concept, member.Value, member.ObservedAt),
                member.ObservedAt);
        }

        var groupState = ObservationStates.Of(rootGroup, version: 1).Value!;
        var memberStates = memberObservations.Select(m => ObservationStates.Of(m, version: 1).Value!).ToList();
        return CommandResult<ObservationGroupState>.Success(new ObservationGroupState(groupState, memberStates));
    }

    private static KernelError? ValidateSubmittedTreeForCycles(
        ObservationId rootId,
        ObservationId? rootParentId,
        IReadOnlyList<ObservationGroupMemberInput> members,
        HashSet<ObservationId> allIds,
        HashSet<ObservationId> externalParentIds)
    {
        if (rootId.IsEmpty)
        {
            return ObservationErrors.ValueInvalid.WithMessage("Group observation identifier is required.");
        }

        var activeAncestors = new HashSet<ObservationId> { rootId };
        allIds.Add(rootId);
        var proposedGroupIds = new HashSet<ObservationId> { rootId };
        var explicitParentLinks = new Dictionary<ObservationId, ObservationId>();
        if (rootParentId is { } rp && !rp.IsEmpty)
        {
            if (rp == rootId)
            {
                return ObservationErrors.GroupCycleDetected;
            }

            explicitParentLinks[rootId] = rp;
        }

        KernelError? Walk(ObservationId expectedParent, IReadOnlyList<ObservationGroupMemberInput> children)
        {
            foreach (var child in children)
            {
                if (child.ObservationId.IsEmpty)
                {
                    return ObservationErrors.ValueInvalid.WithMessage("Member observation identifier is required.");
                }

                // Cycle check: a descendant reusing an active ancestor id or referencing itself as parent.
                if (activeAncestors.Contains(child.ObservationId))
                {
                    return ObservationErrors.GroupCycleDetected;
                }

                var effectiveParent = child.ParentGroupId ?? expectedParent;
                if (effectiveParent == child.ObservationId)
                {
                    return ObservationErrors.GroupCycleDetected;
                }

                if (!allIds.Add(child.ObservationId))
                {
                    return ObservationErrors.GroupCycleDetected;
                }

                bool isChildGroup = child.IsGroup || (child.Members is { Count: > 0 } && child.Value is null);
                if (isChildGroup)
                {
                    proposedGroupIds.Add(child.ObservationId);
                }

                explicitParentLinks[child.ObservationId] = effectiveParent;

                if (child.Members is { Count: > 0 } nested)
                {
                    activeAncestors.Add(child.ObservationId);
                    var nestedErr = Walk(child.ObservationId, nested);
                    activeAncestors.Remove(child.ObservationId);
                    if (nestedErr is not null)
                    {
                        return nestedErr;
                    }
                }
            }

            return null;
        }

        if (Walk(rootId, members) is { } walkError)
        {
            return walkError;
        }

        // Verify the parent-link graph induced by explicit parent overrides has no directed cycles.
        foreach (var start in explicitParentLinks.Keys)
        {
            var path = new HashSet<ObservationId> { start };
            var cursor = start;
            while (explicitParentLinks.TryGetValue(cursor, out var next))
            {
                if (!path.Add(next))
                {
                    return ObservationErrors.GroupCycleDetected;
                }

                cursor = next;
            }
        }

        // Validate every explicit parent reference: in-tree targets must be groups; external targets must be checked against persisted groups.
        foreach (var parentTarget in explicitParentLinks.Values)
        {
            if (allIds.Contains(parentTarget))
            {
                if (!proposedGroupIds.Contains(parentTarget))
                {
                    return ObservationErrors.GroupParentNotGroup;
                }
            }
            else
            {
                externalParentIds.Add(parentTarget);
            }
        }

        return null;
    }

    private static async Task<KernelError?> BuildMembersAsync(
        RecordObservationGroup command,
        Enrollment enrollment,
        ParticipantId authoritativeParticipantId,
        string reasonForChange,
        ObservationId parentId,
        IReadOnlyList<ObservationGroupMemberInput> members,
        List<Observation> output,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        foreach (var item in members)
        {
            var effectiveParent = item.ParentGroupId ?? parentId;
            var observedAt = item.ObservedAt ?? command.ObservedAt;
            var observedTz = item.ObservedAtTimeZone ?? command.ObservedAtTimeZone;
            bool isChildGroup = item.IsGroup || (item.Members is { Count: > 0 } && item.Value is null);

            if (isChildGroup)
            {
                var nestedGroupResult = Observation.RecordGroup(
                    item.ObservationId,
                    command.TenantId,
                    enrollment.Id,
                    authoritativeParticipantId,
                    enrollment.StudyId,
                    item.Concept,
                    observedAt,
                    reasonForChange,
                    context.Actor.Id,
                    context.RecordedAt,
                    observedTz,
                    parentGroupId: effectiveParent,
                    encounterId: command.EncounterId);
                if (nestedGroupResult.Value is not { } nestedGroup)
                {
                    return nestedGroupResult.Error!;
                }

                output.Add(nestedGroup);
                if (item.Members is { Count: > 0 } nestedChildren)
                {
                    var err = await BuildMembersAsync(
                        command,
                        enrollment,
                        authoritativeParticipantId,
                        reasonForChange,
                        nestedGroup.Id,
                        nestedChildren,
                        output,
                        context,
                        cancellationToken).ConfigureAwait(false);
                    if (err is not null)
                    {
                        return err;
                    }
                }
            }
            else
            {
                if (ObservationValue.CallerProblemOf(item.Value) is { } callerProblem)
                {
                    return ObservationErrors.ValueInvalid.WithMessage(callerProblem);
                }

                var scalarResult = Observation.Record(
                    item.ObservationId,
                    command.TenantId,
                    enrollment.Id,
                    authoritativeParticipantId,
                    enrollment.StudyId,
                    item.Concept,
                    item.Value,
                    observedAt,
                    reasonForChange,
                    context.Actor.Id,
                    context.RecordedAt,
                    observedTz,
                    parentGroupId: effectiveParent,
                    encounterId: command.EncounterId);
                if (scalarResult.Value is not { } scalarObs)
                {
                    return scalarResult.Error!;
                }

                if (await ConceptValueKinds.RefusalAsync(
                    context.Work, enrollment, scalarObs.ConceptId, scalarObs.Value, scalarObs.ObservedAt, context.RecordedAt, cancellationToken).ConfigureAwait(false) is { } wrongKind)
                {
                    return wrongKind;
                }

                output.Add(scalarObs);
            }
        }

        return null;
    }
}
