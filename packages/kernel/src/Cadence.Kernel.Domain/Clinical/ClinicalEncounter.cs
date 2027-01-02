using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Core.Domain;
using Cadence.Kernel.Clinical;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Domain.Clinical;

/// <summary>
/// A clinical encounter recorded for a patient, optionally linked to a <see cref="ClinicalVisit"/>, with provider
/// participations and contained observations (<c>WORK-FEAT-746</c>, <c>747</c>, <c>751</c>, <c>752</c>).
/// </summary>
public sealed class ClinicalEncounter : AggregateRoot<EncounterId>
{
    private readonly List<EncounterParticipation> _participations = [];
    private readonly List<ObservationId> _containedObservationIds = [];

    private ClinicalEncounter() { }

    private ClinicalEncounter(
        EncounterId id,
        TenantId tenantId,
        ParticipantId participantId,
        string encounterType,
        DateTimeOffset occurredAt,
        VisitId? visitId)
        : base(id)
    {
        TenantId = tenantId;
        ParticipantId = participantId;
        EncounterType = encounterType;
        OccurredAt = occurredAt;
        VisitId = visitId;
    }

    public TenantId TenantId { get; private set; }

    public ParticipantId ParticipantId { get; private set; }

    public string EncounterType { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; private set; }

    public VisitId? VisitId { get; private set; }

    public bool IsVoided { get; private set; }

    public string? VoidReason { get; private set; }

    public string? VoidedBy { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }

    public IReadOnlyList<EncounterParticipation> Participations => _participations;

    public IReadOnlyList<ObservationId> ContainedObservationIds => _containedObservationIds;

    /// <summary>
    /// Records a new encounter after enforcing required patient, encounter type, non-future occurrence time
    /// (<c>WORK-FEAT-746</c>), and optional visit linkage bounds (<c>WORK-FEAT-747</c>).
    /// </summary>
    public static CommandResult<ClinicalEncounter> Record(
        EncounterId id,
        TenantId tenantId,
        ParticipantId participantId,
        string? encounterType,
        DateTimeOffset occurredAt,
        DateTimeOffset recordedAt,
        ClinicalVisit? visit = null)
    {
        if (participantId.IsEmpty)
        {
            return EncounterVisitErrors.PatientRequired;
        }

        if (string.IsNullOrWhiteSpace(encounterType))
        {
            return EncounterVisitErrors.EncounterTypeRequired;
        }

        var occurred = KernelTimestamps.ToStoredPrecision(occurredAt);
        var recorded = KernelTimestamps.ToStoredPrecision(recordedAt);
        if (occurred > recorded)
        {
            return EncounterVisitErrors.OccurredAtInFuture;
        }

        if (visit is not null)
        {
            if (visit.IsVoided || visit.ParticipantId != participantId)
            {
                return EncounterVisitErrors.VisitPatientMismatch;
            }

            if (!visit.Contains(occurred))
            {
                return EncounterVisitErrors.VisitPeriodViolation;
            }
        }

        return CommandResult<ClinicalEncounter>.Success(
            new ClinicalEncounter(id, tenantId, participantId, encounterType.Trim(), occurred, visit?.Id));
    }

    /// <summary>Adds a provider participation to this encounter.</summary>
    public EncounterParticipation AddParticipation(ParticipationId id, string providerId, string role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        var participation = new EncounterParticipation(id, TenantId, Id, providerId.Trim(), role.Trim());
        _participations.Add(participation);
        return participation;
    }

    /// <summary>Associates a contained observation with this encounter for cascade withdrawal (<c>WORK-FEAT-752</c>).</summary>
    public void AttachObservation(ObservationId observationId)
    {
        if (!observationId.IsEmpty && !_containedObservationIds.Contains(observationId))
        {
            _containedObservationIds.Add(observationId);
        }
    }

    /// <summary>Changes the encounter type after the service verifies authority on both stored and proposed types.</summary>
    public KernelError? ChangeType(string? proposedType)
    {
        if (string.IsNullOrWhiteSpace(proposedType))
        {
            return EncounterVisitErrors.EncounterTypeRequired;
        }

        EncounterType = proposedType.Trim();
        return null;
    }

    /// <summary>
    /// Withdraws the encounter with a nonblank reason, cascading only to active participations (tagging them
    /// <see cref="EncounterParticipation.VoidedByEncounter"/>) and returning contained observation IDs to cascade-void
    /// (<c>WORK-FEAT-752</c>).
    /// </summary>
    public CommandResult<IReadOnlyList<ObservationId>> VoidWithReason(string? reason, string actorId, DateTimeOffset recordedAt)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return EncounterVisitErrors.WithdrawalReasonRequired;
        }

        if (IsVoided)
        {
            return EncounterVisitErrors.AlreadyVoided;
        }

        var trimmedReason = reason.Trim();
        var at = KernelTimestamps.ToStoredPrecision(recordedAt);
        IsVoided = true;
        VoidReason = trimmedReason;
        VoidedBy = actorId;
        VoidedAt = at;

        foreach (var participation in _participations)
        {
            if (!participation.IsVoided)
            {
                participation.VoidByEncounter(trimmedReason, actorId, at);
            }
        }

        return CommandResult<IReadOnlyList<ObservationId>>.Success(_containedObservationIds.ToArray());
    }

    /// <summary>
    /// Restores a voided encounter and ONLY those provider participations voided by the encounter withdrawal,
    /// leaving independently withdrawn participations withdrawn (<c>WORK-FEAT-752</c>).
    /// </summary>
    public KernelError? Restore()
    {
        if (!IsVoided)
        {
            return EncounterVisitErrors.NotVoided;
        }

        IsVoided = false;
        VoidReason = null;
        VoidedBy = null;
        VoidedAt = null;

        foreach (var participation in _participations)
        {
            if (participation.IsVoided && participation.VoidedByEncounter)
            {
                participation.RestoreFromEncounter();
            }
        }

        return null;
    }

    /// <summary>Reassigns this encounter to a surviving patient during duplicate consolidation (<c>WORK-FEAT-745</c>).</summary>
    public void ReassignParticipant(ParticipantId survivorId)
    {
        if (survivorId.IsEmpty)
        {
            throw new ArgumentException("Survivor participant id is required.", nameof(survivorId));
        }

        ParticipantId = survivorId;
    }
}

/// <summary>A provider participation attached to a <see cref="ClinicalEncounter"/>.</summary>
public sealed class EncounterParticipation
{
    private EncounterParticipation()
    {
        ProviderId = string.Empty;
        Role = string.Empty;
    }

    internal EncounterParticipation(ParticipationId id, TenantId tenantId, EncounterId encounterId, string providerId, string role)
    {
        Id = id;
        TenantId = tenantId;
        EncounterId = encounterId;
        ProviderId = providerId;
        Role = role;
    }

    public ParticipationId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public EncounterId EncounterId { get; private set; }

    public string ProviderId { get; private set; }

    public string Role { get; private set; }

    public bool IsVoided { get; private set; }

    /// <summary>True only when voided via encounter cascade, so encounter restore does not revive independently withdrawn participations.</summary>
    public bool VoidedByEncounter { get; private set; }

    public string? VoidReason { get; private set; }

    public string? VoidedBy { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }

    /// <summary>Independently withdraws this participation outside an encounter withdrawal.</summary>
    public KernelError? WithdrawIndependently(string? reason, string actorId, DateTimeOffset recordedAt)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return EncounterVisitErrors.WithdrawalReasonRequired;
        }

        IsVoided = true;
        VoidedByEncounter = false;
        VoidReason = reason.Trim();
        VoidedBy = actorId;
        VoidedAt = KernelTimestamps.ToStoredPrecision(recordedAt);
        return null;
    }

    internal void VoidByEncounter(string reason, string actorId, DateTimeOffset recordedAt)
    {
        IsVoided = true;
        VoidedByEncounter = true;
        VoidReason = reason;
        VoidedBy = actorId;
        VoidedAt = recordedAt;
    }

    internal void RestoreFromEncounter()
    {
        IsVoided = false;
        VoidedByEncounter = false;
        VoidReason = null;
        VoidedBy = null;
        VoidedAt = null;
    }
}
