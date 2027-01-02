using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Clinical;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Clinical;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Application.Evidence;

/// <summary>
/// Handles <see cref="RecordObservation"/>: the participant and study come from the enrollment, no lock may cover
/// the enrollment, its study site or its study (spec §10.5), the participant may not be withdrawn
/// (<see cref="CaptureConditions"/>), and the value must be of a type the governing protocol declares for the concept
/// (<see cref="ConceptValueKinds"/>).
/// </summary>
internal sealed class RecordObservationHandler : ICommandHandler<RecordObservation, ObservationState>
{
    public async Task<CommandResult<ObservationState>> HandleAsync(RecordObservation command, ICommandContext context, CancellationToken cancellationToken)
    {
        if (command.ParentGroupId is { } parentGroupId)
        {
            if (parentGroupId == command.ObservationId)
            {
                return ObservationErrors.GroupCycleDetected;
            }

            await context.Work.LockAsync<Observation>(parentGroupId, cancellationToken).ConfigureAwait(false);
        }

        if (await context.Work.ExistsAsync<Observation>(command.ObservationId, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrors.AlreadyExists;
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
            nameof(RecordObservation),
            NodeRef.For(enrollment.Id, enrollment.VersionIndex),
            cancellationToken).ConfigureAwait(false) is { } locked)
        {
            return locked;
        }

        if (await CaptureConditions.RefusalAsync(context.Work, enrollment.Id, nameof(RecordObservation), cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        if (command.ParentGroupId is { } checkedParentId
            && await ValidateParentGroupAsync(context.Work, enrollment, checkedParentId, new HashSet<ObservationId> { command.ObservationId }, cancellationToken).ConfigureAwait(false) is { } parentError)
        {
            return parentError;
        }

        var subjectResolution = await ResolveEncounterSubjectAsync(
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

        if (ObservationValue.CallerProblemOf(command.Value) is { } callerProblem)
        {
            return ObservationErrors.ValueInvalid.WithMessage(callerProblem);
        }

        var recorded = Observation.Record(
            command.ObservationId,
            command.TenantId,
            enrollment.Id,
            authoritativeParticipantId,
            enrollment.StudyId,
            command.Concept,
            command.Value,
            command.ObservedAt,
            reasonForChange,
            context.Actor.Id,
            context.RecordedAt,
            command.ObservedAtTimeZone,
            parentGroupId: command.ParentGroupId,
            encounterId: command.EncounterId);
        if (recorded.Value is not { } observation)
        {
            return recorded.Error!;
        }

        if (await ConceptValueKinds.RefusalAsync(
            context.Work, enrollment, observation.ConceptId, observation.Value, observation.ObservedAt, context.RecordedAt, cancellationToken).ConfigureAwait(false) is { } wrongKind)
        {
            return wrongKind;
        }

        context.Work.Add(observation);
        context.Work.LinkInput(NodeRef.For(observation.Concept.ConceptId, observation.Concept.Version), LineageEdgeKind.DefinedBy);
        context.Work.Raise(
            new ObservationRecorded(
                observation.TenantId, observation.Id, observation.EnrollmentId, observation.ParticipantId, observation.StudyId,
                observation.Concept, observation.Value, observation.ObservedAt),
            observation.ObservedAt);

        // A new aggregate is stamped at version 1 when the pipeline commits.
        return ObservationStates.Of(observation, version: 1);
    }

    internal static async Task<CommandResult<(ParticipantId ParticipantId, string ReasonForChange)>> ResolveEncounterSubjectAsync(
        IKernelUnitOfWork work,
        Enrollment enrollment,
        EncounterId? encounterId,
        ParticipantId? submittedParticipantId,
        string reasonForChange,
        CancellationToken cancellationToken)
    {
        if (encounterId is not { } id)
        {
            return CommandResult<(ParticipantId, string)>.Success((enrollment.ParticipantId, reasonForChange));
        }

        var encounter = await work.ReadAsync<ClinicalEncounter>(id, cancellationToken).ConfigureAwait(false);
        if (encounter is null || encounter.IsVoided || encounter.TenantId != enrollment.TenantId)
        {
            return ObservationErrors.EncounterUnknown;
        }

        if (encounter.ParticipantId != enrollment.ParticipantId)
        {
            return ObservationErrors.EncounterSubjectMismatch;
        }

        var authoritativeParticipantId = encounter.ParticipantId;
        if (submittedParticipantId is { } submitted && !submitted.IsEmpty && submitted != authoritativeParticipantId)
        {
            reasonForChange = string.IsNullOrWhiteSpace(reasonForChange)
                ? "Encounter subject reconciled to authoritative encounter patient."
                : $"{reasonForChange.Trim()} [Encounter subject reconciled to authoritative encounter patient]";
        }

        return CommandResult<(ParticipantId, string)>.Success((authoritativeParticipantId, reasonForChange));
    }

    internal static async Task<KernelError?> ValidateParentGroupAsync(
        IKernelUnitOfWork work,
        Enrollment enrollment,
        ObservationId parentGroupId,
        IReadOnlySet<ObservationId> proposedIds,
        CancellationToken cancellationToken)
    {
        if (proposedIds.Contains(parentGroupId))
        {
            return ObservationErrors.GroupCycleDetected;
        }

        var parent = await work.ReadHeadAsync<Observation>(parentGroupId, cancellationToken).ConfigureAwait(false);
        if (parent is null)
        {
            return ObservationErrors.GroupParentUnknown;
        }

        if (parent.TenantId != enrollment.TenantId
            || parent.StudyId != enrollment.StudyId
            || parent.EnrollmentId != enrollment.Id)
        {
            return ObservationErrors.GroupParentEnrollmentMismatch;
        }

        if (!parent.IsGroup)
        {
            return ObservationErrors.GroupParentNotGroup;
        }

        var seen = new HashSet<ObservationId> { parent.Id };
        var cursor = parent.ParentGroupId;
        int hops = 0;
        while (cursor is { } ancestorId && hops++ < 64)
        {
            if (proposedIds.Contains(ancestorId) || !seen.Add(ancestorId))
            {
                return ObservationErrors.GroupCycleDetected;
            }

            var ancestor = await work.ReadHeadAsync<Observation>(ancestorId, cancellationToken).ConfigureAwait(false);
            if (ancestor is null)
            {
                break;
            }

            if (ancestor.TenantId != enrollment.TenantId
                || ancestor.StudyId != enrollment.StudyId
                || ancestor.EnrollmentId != enrollment.Id)
            {
                return ObservationErrors.GroupParentEnrollmentMismatch;
            }

            cursor = ancestor.ParentGroupId;
        }

        return null;
    }
}

/// <summary>
/// Handles <see cref="CorrectObservation"/> (ADR-2620, ADR-2621): under the observation's advisory lock, so corrections
/// of one observation run one after another, and shared locks on the scopes that cover it, it reads the locks in force,
/// then checks the expected version and that the value fits (the form item it was collected for, or the types its concept
/// takes: <see cref="ConceptValueKinds"/>), then appends the revision. The version is also the commit-time concurrency token.
/// A withdrawal does not refuse a correction: the observation was captured before it (<see cref="CaptureConditions"/>).
/// </summary>
internal sealed class CorrectObservationHandler(IConceptRegistry? concepts = null)
    : ICommandHandler<CorrectObservation, ObservationState>
{
    public async Task<CommandResult<ObservationState>> HandleAsync(CorrectObservation command, ICommandContext context, CancellationToken cancellationToken)
    {
        await context.Work.LockAsync<Observation>(command.ObservationId, cancellationToken).ConfigureAwait(false);
        if (await context.Work.ReadAsync<Enrollment>(command.EnrollmentId, cancellationToken).ConfigureAwait(false) is not { } enrollment)
        {
            return KernelErrors.NotFound;
        }

        var instance = await CollectionMembership.InstanceOfAsync(context.Work, command.ObservationId, cancellationToken).ConfigureAwait(false);
        if (await LocksInForce.RefusalAsync(
            context.Work,
            LockScopes.Covering(enrollment.StudyId, enrollment.StudySiteId, enrollment.Id, command.ObservationId, instance),
            LocksInForce.DenyingWrites,
            ObservationErrors.Locked,
            nameof(CorrectObservation),
            NodeRef.For(command.ObservationId),
            cancellationToken).ConfigureAwait(false) is { } locked)
        {
            return locked;
        }

        if (await context.Work.FindAsync<Observation>(command.ObservationId, cancellationToken).ConfigureAwait(false) is not { } observation
            || observation.EnrollmentId != command.EnrollmentId)
        {
            // An observation of another enrollment is reported as missing: the caller was authorized for this one only.
            return KernelErrors.NotFound;
        }

        if (observation.VersionIndex != command.ExpectedVersion)
        {
            return ObservationErrors.VersionStale.WithMessage(
                $"The observation is at version {observation.VersionIndex}, not {command.ExpectedVersion}; reload it and correct the current value.");
        }

        if (ObservationValue.CallerProblemOf(command.Value) is { } callerProblem)
        {
            return ObservationErrors.ValueInvalid.WithMessage(callerProblem);
        }

        if (instance is { } instanceId
            && ObservationValue.ProblemOf(command.Value) is null
            && await context.Work.ReadAsync<CollectionInstance>(instanceId, cancellationToken).ConfigureAwait(false) is { } collectionInstance
            && collectionInstance.Members.FirstOrDefault(m => m.ObservationId == command.ObservationId) is { } member
            && await context.Work.ReadAsync<ProtocolVersion>(collectionInstance.ProtocolVersionId, cancellationToken).ConfigureAwait(false) is { } version
            && CollectionSpecs.Of(version, collectionInstance.CollectionSpecId)
                ?.Items.FirstOrDefault(i => string.Equals(i.Id, member.ItemId, StringComparison.Ordinal)) is { } specItem)
        {
            var itemProblem = specItem.Admits(command.Value)
                ?? await CheckTerminologyAsync(command.TenantId, specItem, command.Value, cancellationToken).ConfigureAwait(false);
            if (itemProblem is not null)
            {
                return CollectionErrors.ValuesInvalid.WithMessage(itemProblem) with
                {
                    Errors = new Dictionary<string, string[]>(StringComparer.Ordinal)
                    {
                        [member.ItemId] = [itemProblem],
                    },
                };
            }
        }

        if (instance is null
            && await ConceptValueKinds.RefusalAsync(
                context.Work, enrollment, observation.ConceptId, command.Value, observation.ObservedAt, context.RecordedAt, cancellationToken).ConfigureAwait(false) is { } wrongKind)
        {
            return wrongKind;
        }

        var superseded = observation.Revision;
        if (observation.Correct(command.Value, command.ReasonForChange, context.Actor.Id, context.RecordedAt) is { } error)
        {
            return error;
        }

        context.Work.Raise(new ObservationCorrected(
            observation.TenantId, observation.Id, observation.EnrollmentId, observation.Revision, superseded, observation.Value, command.ReasonForChange));

        // The pipeline increments the version once when it commits the modified aggregate.
        return ObservationStates.Of(observation, version: observation.VersionIndex + 1);
    }

    private async Task<string?> CheckTerminologyAsync(
        TenantId tenant,
        CollectionItem item,
        ObservationValue value,
        CancellationToken cancellationToken)
    {
        if (concepts is null || item.Terminology is not { } terminology || value is not CodedValue coded)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(terminology.Codelist))
        {
            var groupEntries = await concepts
                .GetGroupAsync(tenant, terminology.CodeSystemVersionId, terminology.Codelist, cancellationToken)
                .ConfigureAwait(false);
            return groupEntries.Any(e => string.Equals(e.Code, coded.Code, StringComparison.Ordinal))
                ? null
                : $"Item {item.Id} rejects code '{coded.Code}': it is not in codelist '{terminology.Codelist}' of code system version {terminology.CodeSystemVersionId}.";
        }

        var foundEntries = await concepts
            .LookupAsync(tenant, new Coding(terminology.CodeSystemVersionId, coded.Code), cancellationToken)
            .ConfigureAwait(false);
        return foundEntries.Count > 0
            ? null
            : $"Item {item.Id} rejects code '{coded.Code}': it is not in code system version {terminology.CodeSystemVersionId}.";
    }
}

/// <summary>Shared steps of the observation handlers.</summary>
internal static class ObservationStates
{
    public static CommandResult<ObservationState> Of(Observation observation, long version) =>
        CommandResult<ObservationState>.Success(new ObservationState(
            observation.Id,
            observation.EnrollmentId,
            observation.ParticipantId,
            observation.StudyId,
            observation.Concept,
            observation.Value,
            version,
            observation.Revisions.Max(r => r.Number),
            observation.IsGroup,
            observation.ParentGroupId,
            observation.EncounterId));
}

/// <summary>Registers the observation command handlers (spec §8.1, ADR-2620).</summary>
public static class ObservationServiceCollectionExtensions
{
    /// <summary>Called by <see cref="KernelApplicationServiceCollectionExtensions.AddKernelCommandPipeline"/>.</summary>
    public static IServiceCollection AddKernelObservationHandlers(this IServiceCollection services)
    {
        services.AddTransient<ICommandHandler<RecordObservation, ObservationState>, RecordObservationHandler>();
        services.AddTransient<ICommandHandler<RecordObservationGroup, ObservationGroupState>, RecordObservationGroupHandler>();
        services.AddTransient<ICommandHandler<CorrectObservation, ObservationState>, CorrectObservationHandler>();
        return services;
    }
}
