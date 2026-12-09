using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Clinical;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Clinical;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Application.Clinical;

/// <summary>Represents the authenticated caller's grants and target-level encounter-type authority.</summary>
public sealed record ClinicalCallerAuthority(
    string ActorId,
    IReadOnlySet<string> Grants,
    IReadOnlySet<string> PermittedEncounterTypes,
    bool AllowsAllEncounterTypes = false)
{
    public bool HasGrant(string grant) => Grants.Contains(grant);

    public bool CanAccessEncounterType(string encounterType) =>
        AllowsAllEncounterTypes || PermittedEncounterTypes.Contains(encounterType);
}

/// <summary>Persistence port for <c>bc-08</c> visits, encounters, and cascaded observation withdrawal.</summary>
public interface IEncounterVisitStore
{
    Task<bool> PatientExistsAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct);

    Task<ClinicalVisit?> FindVisitAsync(TenantId tenantId, VisitId visitId, CancellationToken ct);

    Task SaveVisitAsync(ClinicalVisit visit, CancellationToken ct);

    Task<IReadOnlyList<ClinicalVisit>> ListActiveVisitsAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct);

    Task<ClinicalEncounter?> FindEncounterAsync(TenantId tenantId, EncounterId encounterId, CancellationToken ct);

    Task SaveEncounterAsync(ClinicalEncounter encounter, CancellationToken ct);

    Task<IReadOnlyList<ClinicalEncounter>> ListEncountersForVisitAsync(TenantId tenantId, VisitId visitId, CancellationToken ct);

    Task<IReadOnlyList<ClinicalEncounter>> ListEncountersForPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct);

    Task CascadeVoidObservationsAsync(TenantId tenantId, IReadOnlyList<ObservationId> observationIds, string reason, string actorId, DateTimeOffset recordedAt, CancellationToken ct);
}

/// <summary>Result of listing encounters for a patient cohort filtered by target-level encounter-type authority.</summary>
public sealed record EncounterCohortResult(IReadOnlyList<ClinicalEncounter> Encounters, int Count);

/// <summary>
/// Kernel-native application service for <c>bc-08</c> Encounters and Visits
/// (<c>WORK-FEAT-746</c>, <c>747</c>, <c>749</c>, <c>751</c>, <c>752</c>).
/// </summary>
public sealed class EncounterVisitService(IEncounterVisitStore store, IClock clock)
{
    /// <summary>Records an encounter (<c>WORK-FEAT-746</c>, <c>WORK-FEAT-747</c>).</summary>
    public async Task<CommandResult<ClinicalEncounter>> RecordEncounterAsync(
        TenantId tenantId,
        EncounterId encounterId,
        ParticipantId participantId,
        string encounterType,
        DateTimeOffset occurredAt,
        VisitId? visitId,
        ClinicalCallerAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.HasGrant(EncounterVisitCapabilities.RecordEncounter)
            || (!string.IsNullOrWhiteSpace(encounterType) && !caller.CanAccessEncounterType(encounterType.Trim())))
        {
            return EncounterVisitErrors.Unauthorized;
        }

        if (participantId.IsEmpty || !await store.PatientExistsAsync(tenantId, participantId, ct).ConfigureAwait(false))
        {
            return EncounterVisitErrors.PatientRequired;
        }

        ClinicalVisit? visit = null;
        if (visitId is { } id && !id.IsEmpty)
        {
            visit = await store.FindVisitAsync(tenantId, id, ct).ConfigureAwait(false);
            if (visit is null)
            {
                return EncounterVisitErrors.VisitNotFound;
            }
        }

        var recorded = ClinicalEncounter.Record(
            encounterId,
            tenantId,
            participantId,
            encounterType,
            occurredAt,
            clock.UtcNow,
            visit);
        if (recorded.Value is not { } encounter)
        {
            return recorded.Error!;
        }

        await store.SaveEncounterAsync(encounter, ct).ConfigureAwait(false);
        return CommandResult<ClinicalEncounter>.Success(encounter);
    }

    /// <summary>Updates a visit's start/stop window, rejecting windows that exclude linked encounters (<c>WORK-FEAT-749</c>).</summary>
    public async Task<CommandResult<ClinicalVisit>> UpdateVisitPeriodAsync(
        TenantId tenantId,
        VisitId visitId,
        DateTimeOffset proposedStart,
        DateTimeOffset? proposedStop,
        ClinicalCallerAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.HasGrant(EncounterVisitCapabilities.EditVisit))
        {
            return EncounterVisitErrors.Unauthorized;
        }

        var visit = await store.FindVisitAsync(tenantId, visitId, ct).ConfigureAwait(false);
        if (visit is null)
        {
            return EncounterVisitErrors.VisitNotFound;
        }

        var linkedEncounters = await store.ListEncountersForVisitAsync(tenantId, visitId, ct).ConfigureAwait(false);
        var activeTimes = linkedEncounters.Where(e => !e.IsVoided).Select(e => e.OccurredAt);
        if (visit.UpdatePeriod(proposedStart, proposedStop, activeTimes) is { } error)
        {
            return error;
        }

        await store.SaveVisitAsync(visit, ct).ConfigureAwait(false);
        return CommandResult<ClinicalVisit>.Success(visit);
    }

    /// <summary>Lists active (non-voided, unstopped) visits for a patient (<c>WORK-FEAT-749</c>).</summary>
    public async Task<CommandResult<IReadOnlyList<ClinicalVisit>>> ListActiveVisitsAsync(
        TenantId tenantId,
        ParticipantId participantId,
        ClinicalCallerAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.HasGrant(EncounterVisitCapabilities.ReadVisit))
        {
            return EncounterVisitErrors.Unauthorized;
        }

        var active = await store.ListActiveVisitsAsync(tenantId, participantId, ct).ConfigureAwait(false);
        return CommandResult<IReadOnlyList<ClinicalVisit>>.Success(active.Where(v => v.IsActive).ToArray());
    }

    /// <summary>
    /// Lists a patient's cohort encounters strictly filtered by target-level encounter-type authority (<c>WORK-FEAT-751</c>).
    /// </summary>
    public async Task<CommandResult<EncounterCohortResult>> ListPatientCohortEncountersAsync(
        TenantId tenantId,
        ParticipantId participantId,
        ClinicalCallerAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.HasGrant(EncounterVisitCapabilities.ReadEncounter))
        {
            return EncounterVisitErrors.Unauthorized;
        }

        var all = await store.ListEncountersForPatientAsync(tenantId, participantId, ct).ConfigureAwait(false);
        var visible = all
            .Where(e => !e.IsVoided && caller.CanAccessEncounterType(e.EncounterType))
            .ToArray();
        return CommandResult<EncounterCohortResult>.Success(new EncounterCohortResult(visible, visible.Length));
    }

    /// <summary>
    /// Edits an encounter's type only when the caller holds authority on BOTH the stored type and proposed type (<c>WORK-FEAT-751</c>).
    /// </summary>
    public async Task<CommandResult<ClinicalEncounter>> UpdateEncounterTypeAsync(
        TenantId tenantId,
        EncounterId encounterId,
        string proposedType,
        ClinicalCallerAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.HasGrant(EncounterVisitCapabilities.EditEncounter))
        {
            return EncounterVisitErrors.Unauthorized;
        }

        var encounter = await store.FindEncounterAsync(tenantId, encounterId, ct).ConfigureAwait(false);
        if (encounter is null)
        {
            return EncounterVisitErrors.EncounterNotFound;
        }

        if (string.IsNullOrWhiteSpace(proposedType))
        {
            return EncounterVisitErrors.EncounterTypeRequired;
        }

        if (!caller.CanAccessEncounterType(encounter.EncounterType)
            || !caller.CanAccessEncounterType(proposedType.Trim()))
        {
            return EncounterVisitErrors.Unauthorized;
        }

        if (encounter.ChangeType(proposedType) is { } error)
        {
            return error;
        }

        await store.SaveEncounterAsync(encounter, ct).ConfigureAwait(false);
        return CommandResult<ClinicalEncounter>.Success(encounter);
    }

    /// <summary>Withdraws an encounter with a reason and cascades to active participations and contained observations (<c>WORK-FEAT-752</c>).</summary>
    public async Task<CommandResult<ClinicalEncounter>> VoidEncounterAsync(
        TenantId tenantId,
        EncounterId encounterId,
        string? reason,
        ClinicalCallerAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.HasGrant(EncounterVisitCapabilities.VoidEncounter))
        {
            return EncounterVisitErrors.Unauthorized;
        }

        var encounter = await store.FindEncounterAsync(tenantId, encounterId, ct).ConfigureAwait(false);
        if (encounter is null)
        {
            return EncounterVisitErrors.EncounterNotFound;
        }

        if (!caller.CanAccessEncounterType(encounter.EncounterType))
        {
            return EncounterVisitErrors.Unauthorized;
        }

        var recordedAt = clock.UtcNow;
        var voided = encounter.VoidWithReason(reason, caller.ActorId, recordedAt);
        if (voided.Value is not { } observationIds)
        {
            return voided.Error!;
        }

        await store.SaveEncounterAsync(encounter, ct).ConfigureAwait(false);
        if (observationIds.Count > 0)
        {
            await store.CascadeVoidObservationsAsync(tenantId, observationIds, reason!.Trim(), caller.ActorId, recordedAt, ct).ConfigureAwait(false);
        }

        return CommandResult<ClinicalEncounter>.Success(encounter);
    }

    /// <summary>Restores a voided encounter and only encounter-voided participations (<c>WORK-FEAT-752</c>).</summary>
    public async Task<CommandResult<ClinicalEncounter>> RestoreEncounterAsync(
        TenantId tenantId,
        EncounterId encounterId,
        ClinicalCallerAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.HasGrant(EncounterVisitCapabilities.RestoreEncounter))
        {
            return EncounterVisitErrors.Unauthorized;
        }

        var encounter = await store.FindEncounterAsync(tenantId, encounterId, ct).ConfigureAwait(false);
        if (encounter is null)
        {
            return EncounterVisitErrors.EncounterNotFound;
        }

        if (!caller.CanAccessEncounterType(encounter.EncounterType))
        {
            return EncounterVisitErrors.Unauthorized;
        }

        if (encounter.Restore() is { } error)
        {
            return error;
        }

        await store.SaveEncounterAsync(encounter, ct).ConfigureAwait(false);
        return CommandResult<ClinicalEncounter>.Success(encounter);
    }
}
