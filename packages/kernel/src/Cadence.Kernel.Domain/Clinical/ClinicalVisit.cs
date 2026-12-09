using System;
using System.Collections.Generic;

using Cadence.Core.Domain;
using Cadence.Kernel.Clinical;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Domain.Clinical;

/// <summary>
/// A patient visit spanning a start timestamp and an optional stop timestamp (<c>WORK-FEAT-747</c>, <c>WORK-FEAT-749</c>).
/// Open visits have <see cref="StoppedAt"/> set to <see langword="null"/> and no upper stop bound.
/// </summary>
public sealed class ClinicalVisit : AggregateRoot<VisitId>
{
    private ClinicalVisit() { }

    private ClinicalVisit(
        VisitId id,
        TenantId tenantId,
        ParticipantId participantId,
        DateTimeOffset startedAt,
        DateTimeOffset? stoppedAt)
        : base(id)
    {
        TenantId = tenantId;
        ParticipantId = participantId;
        StartedAt = startedAt;
        StoppedAt = stoppedAt;
    }

    public TenantId TenantId { get; private set; }

    public ParticipantId ParticipantId { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset? StoppedAt { get; private set; }

    public bool IsVoided { get; private set; }

    public string? VoidReason { get; private set; }

    /// <summary>True when the visit is not voided and has not been stopped (WORK-FEAT-749).</summary>
    public bool IsActive => !IsVoided && StoppedAt is null;

    /// <summary>Opens a new visit for <paramref name="participantId"/>.</summary>
    public static CommandResult<ClinicalVisit> Create(
        VisitId id,
        TenantId tenantId,
        ParticipantId participantId,
        DateTimeOffset startedAt,
        DateTimeOffset? stoppedAt = null)
    {
        if (participantId.IsEmpty)
        {
            return EncounterVisitErrors.PatientRequired;
        }

        var start = KernelTimestamps.ToStoredPrecision(startedAt);
        DateTimeOffset? stop = stoppedAt is { } s ? KernelTimestamps.ToStoredPrecision(s) : null;
        if (stop is not null && stop < start)
        {
            return EncounterVisitErrors.VisitPeriodInvalid;
        }

        return CommandResult<ClinicalVisit>.Success(new ClinicalVisit(id, tenantId, participantId, start, stop));
    }

    /// <summary>Returns true when <paramref name="occurredAt"/> falls within this visit's period.</summary>
    public bool Contains(DateTimeOffset occurredAt)
    {
        var instant = KernelTimestamps.ToStoredPrecision(occurredAt);
        if (instant < StartedAt)
        {
            return false;
        }

        return StoppedAt is null || instant <= StoppedAt.Value;
    }

    /// <summary>
    /// Updates the visit's start/stop window, rejecting any proposed bounds that would exclude an existing active
    /// linked encounter (<c>WORK-FEAT-749</c>).
    /// </summary>
    public KernelError? UpdatePeriod(
        DateTimeOffset proposedStart,
        DateTimeOffset? proposedStop,
        IEnumerable<DateTimeOffset> activeLinkedEncounterTimes)
    {
        ArgumentNullException.ThrowIfNull(activeLinkedEncounterTimes);

        var start = KernelTimestamps.ToStoredPrecision(proposedStart);
        DateTimeOffset? stop = proposedStop is { } s ? KernelTimestamps.ToStoredPrecision(s) : null;
        if (stop is not null && stop < start)
        {
            return EncounterVisitErrors.VisitPeriodInvalid;
        }

        foreach (var occurrence in activeLinkedEncounterTimes)
        {
            var instant = KernelTimestamps.ToStoredPrecision(occurrence);
            if (instant < start || (stop is not null && instant > stop.Value))
            {
                return EncounterVisitErrors.VisitPeriodExcludesEncounters;
            }
        }

        StartedAt = start;
        StoppedAt = stop;
        return null;
    }

    /// <summary>Reassigns this visit to a surviving patient during duplicate identity consolidation (<c>WORK-FEAT-745</c>).</summary>
    public void ReassignParticipant(ParticipantId survivorId)
    {
        if (survivorId.IsEmpty)
        {
            throw new ArgumentException("Survivor participant id is required.", nameof(survivorId));
        }

        ParticipantId = survivorId;
    }

    /// <summary>Voids this visit with a non-empty audit reason.</summary>
    public KernelError? Void(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return EncounterVisitErrors.WithdrawalReasonRequired;
        }

        IsVoided = true;
        VoidReason = reason.Trim();
        return null;
    }
}
