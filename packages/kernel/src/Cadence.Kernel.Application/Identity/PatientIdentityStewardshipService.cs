using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Clinical;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Clinical;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Application.Identity;

/// <summary>Capabilities for <c>bc-07</c> Patient Identity Stewardship.</summary>
public static class PatientStewardshipCapabilities
{
    public const string WithdrawIdentifier = "patient.identifier.withdraw";
    public const string ConsolidatePatients = "patient.consolidate";
}

/// <summary>Kernel domain errors for <c>WORK-FEAT-744</c> and <c>WORK-FEAT-745</c>.</summary>
public static class PatientStewardshipErrors
{
    public static readonly KernelError Unauthorized =
        new("K.IdentityStewardship.Unauthorized", 403, "Caller lacks the required stewardship operation grant.");

    public static readonly KernelError IdentifierNotFound =
        new("K.IdentityStewardship.IdentifierNotFound", 404, "The specified patient identifier was not found.");

    public static readonly KernelError WithdrawalReasonRequired =
        new("K.IdentityStewardship.WithdrawalReasonRequired", 422, "A nonblank withdrawal reason is required.");

    public static readonly KernelError PatientNotFound =
        new("K.IdentityStewardship.PatientNotFound", 404, "The specified patient identity was not found.");

    public static readonly KernelError SelfConsolidationForbidden =
        new("K.IdentityStewardship.SelfConsolidationForbidden", 422, "Survivor and duplicate patient identities must be distinct.");

    public static readonly KernelError DuplicateAlreadyVoided =
        new("K.IdentityStewardship.DuplicateAlreadyVoided", 409, "The duplicate patient identity is already voided.");
}

/// <summary>An active or withdrawn identifier bound to a patient (<c>WORK-FEAT-744</c>).</summary>
public sealed class PatientIdentifierRecord
{
    public PatientIdentifierRecord(Guid id, TenantId tenantId, ParticipantId participantId, string identifierType, string value)
    {
        Id = id;
        TenantId = tenantId;
        ParticipantId = participantId;
        IdentifierType = identifierType;
        Value = value;
    }

    public Guid Id { get; }

    public TenantId TenantId { get; }

    public ParticipantId ParticipantId { get; private set; }

    public string IdentifierType { get; }

    public string Value { get; }

    public bool IsVoided { get; private set; }

    public string? VoidReason { get; private set; }

    public string? VoidedBy { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }

    internal void Withdraw(string reason, string actorId, DateTimeOffset at)
    {
        IsVoided = true;
        VoidReason = reason;
        VoidedBy = actorId;
        VoidedAt = at;
    }

    internal void ReassignTo(ParticipantId survivorId) => ParticipantId = survivorId;
}

/// <summary>A clinical observation reference with optional parent group ID for hierarchy-preserving consolidation.</summary>
public sealed class PatientObservationLink
{
    public PatientObservationLink(ObservationId id, TenantId tenantId, ParticipantId participantId, ObservationId? parentGroupId = null)
    {
        Id = id;
        TenantId = tenantId;
        ParticipantId = participantId;
        ParentGroupId = parentGroupId;
    }

    public ObservationId Id { get; }

    public TenantId TenantId { get; }

    public ParticipantId ParticipantId { get; private set; }

    public ObservationId? ParentGroupId { get; }

    internal void ReassignTo(ParticipantId survivorId) => ParticipantId = survivorId;
}

/// <summary>Stewardship status of a patient identity.</summary>
public sealed class PatientStewardshipRecord
{
    public PatientStewardshipRecord(TenantId tenantId, ParticipantId participantId)
    {
        TenantId = tenantId;
        ParticipantId = participantId;
    }

    public TenantId TenantId { get; }

    public ParticipantId ParticipantId { get; }

    public bool IsVoided { get; private set; }

    public ParticipantId? SupersededByParticipantId { get; private set; }

    public string? VoidReason { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }

    internal void SupersedeBy(ParticipantId survivorId, string reason, DateTimeOffset at)
    {
        IsVoided = true;
        SupersededByParticipantId = survivorId;
        VoidReason = reason;
        VoidedAt = at;
    }
}

/// <summary>Provenance record capturing each clinical record moved during duplicate consolidation (<c>WORK-FEAT-745</c>).</summary>
public sealed record MovedRecordLink(
    string RecordKind,
    Guid RecordId,
    ParticipantId FromParticipantId,
    ParticipantId ToParticipantId,
    string MovedBy,
    DateTimeOffset MovedAt);

/// <summary>Outcome of consolidating a duplicate patient identity into a survivor (<c>WORK-FEAT-745</c>).</summary>
public sealed record ConsolidationOutcome(
    ParticipantId SurvivorId,
    ParticipantId DuplicateId,
    IReadOnlyList<MovedRecordLink> MovedLinks);

/// <summary>Persistence port for <c>bc-07</c> patient identity stewardship.</summary>
public interface IPatientIdentityStewardshipStore
{
    Task<PatientIdentifierRecord?> FindIdentifierAsync(TenantId tenantId, Guid identifierId, CancellationToken ct);

    Task<ParticipantId?> FindActivePatientByIdentifierAsync(TenantId tenantId, string identifierType, string value, CancellationToken ct);

    Task<PatientStewardshipRecord?> FindPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct);

    Task<IReadOnlyList<ClinicalVisit>> ListVisitsForPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct);

    Task<IReadOnlyList<ClinicalEncounter>> ListEncountersForPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct);

    Task<IReadOnlyList<PatientObservationLink>> ListObservationsForPatientAsync(TenantId tenantId, ParticipantId participantId, CancellationToken ct);

    Task SaveIdentifierAsync(PatientIdentifierRecord identifier, CancellationToken ct);

    Task CommitConsolidationAsync(
        TenantId tenantId,
        PatientStewardshipRecord duplicate,
        IReadOnlyList<ClinicalVisit> movedVisits,
        IReadOnlyList<ClinicalEncounter> movedEncounters,
        IReadOnlyList<PatientObservationLink> movedObservations,
        IReadOnlyList<MovedRecordLink> movedLinks,
        CancellationToken ct);
}

/// <summary>
/// Kernel application service implementing <c>WORK-FEAT-744</c> (reasoned patient identifier withdrawal)
/// and <c>WORK-FEAT-745</c> (atomic duplicate patient consolidation preserving observation group hierarchy).
/// </summary>
public sealed class PatientIdentityStewardshipService(IPatientIdentityStewardshipStore store, IClock clock)
{
    /// <summary>Withdraws a single active patient identifier with a nonblank reason (<c>WORK-FEAT-744</c>).</summary>
    public async Task<CommandResult<PatientIdentifierRecord>> WithdrawIdentifierAsync(
        TenantId tenantId,
        Guid identifierId,
        string? reason,
        string actorId,
        IReadOnlySet<string> callerGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(callerGrants);
        if (!callerGrants.Contains(PatientStewardshipCapabilities.WithdrawIdentifier))
        {
            return PatientStewardshipErrors.Unauthorized;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return PatientStewardshipErrors.WithdrawalReasonRequired;
        }

        var identifier = await store.FindIdentifierAsync(tenantId, identifierId, ct).ConfigureAwait(false);
        if (identifier is null)
        {
            return PatientStewardshipErrors.IdentifierNotFound;
        }

        identifier.Withdraw(reason.Trim(), actorId, clock.UtcNow);
        await store.SaveIdentifierAsync(identifier, ct).ConfigureAwait(false);
        return CommandResult<PatientIdentifierRecord>.Success(identifier);
    }

    /// <summary>Resolves an active patient by identifier, excluding withdrawn identifiers (<c>WORK-FEAT-744</c>).</summary>
    public Task<ParticipantId?> LookupActivePatientByIdentifierAsync(
        TenantId tenantId,
        string identifierType,
        string value,
        CancellationToken ct = default) =>
        store.FindActivePatientByIdentifierAsync(tenantId, identifierType, value, ct);

    /// <summary>
    /// Atomically consolidates <paramref name="duplicateId"/> into <paramref name="survivorId"/>, transferring
    /// visits, encounters, and grouped observations (preserving parent/child hierarchy), voiding the duplicate,
    /// and recording moved-link provenance (<c>WORK-FEAT-745</c>).
    /// </summary>
    public async Task<CommandResult<ConsolidationOutcome>> ConsolidateDuplicatePatientsAsync(
        TenantId tenantId,
        ParticipantId survivorId,
        ParticipantId duplicateId,
        string reason,
        string actorId,
        IReadOnlySet<string> callerGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(callerGrants);
        if (!callerGrants.Contains(PatientStewardshipCapabilities.ConsolidatePatients))
        {
            return PatientStewardshipErrors.Unauthorized;
        }

        if (survivorId.IsEmpty || duplicateId.IsEmpty || survivorId == duplicateId)
        {
            return PatientStewardshipErrors.SelfConsolidationForbidden;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return PatientStewardshipErrors.WithdrawalReasonRequired;
        }

        var survivor = await store.FindPatientAsync(tenantId, survivorId, ct).ConfigureAwait(false);
        var duplicate = await store.FindPatientAsync(tenantId, duplicateId, ct).ConfigureAwait(false);
        if (survivor is null || duplicate is null)
        {
            return PatientStewardshipErrors.PatientNotFound;
        }

        if (duplicate.IsVoided)
        {
            return PatientStewardshipErrors.DuplicateAlreadyVoided;
        }

        var at = clock.UtcNow;
        var visits = await store.ListVisitsForPatientAsync(tenantId, duplicateId, ct).ConfigureAwait(false);
        var encounters = await store.ListEncountersForPatientAsync(tenantId, duplicateId, ct).ConfigureAwait(false);
        var observations = await store.ListObservationsForPatientAsync(tenantId, duplicateId, ct).ConfigureAwait(false);

        var movedLinks = new List<MovedRecordLink>(visits.Count + encounters.Count + observations.Count);

        foreach (var visit in visits)
        {
            visit.ReassignParticipant(survivorId);
            movedLinks.Add(new MovedRecordLink("Visit", visit.Id.Value, duplicateId, survivorId, actorId, at));
        }

        foreach (var encounter in encounters)
        {
            encounter.ReassignParticipant(survivorId);
            movedLinks.Add(new MovedRecordLink("Encounter", encounter.Id.Value, duplicateId, survivorId, actorId, at));
        }

        foreach (var obs in observations)
        {
            obs.ReassignTo(survivorId);
            movedLinks.Add(new MovedRecordLink("Observation", obs.Id.Value, duplicateId, survivorId, actorId, at));
        }

        duplicate.SupersedeBy(survivorId, reason.Trim(), at);

        await store.CommitConsolidationAsync(
            tenantId,
            duplicate,
            visits,
            encounters,
            observations,
            movedLinks,
            ct).ConfigureAwait(false);

        return CommandResult<ConsolidationOutcome>.Success(
            new ConsolidationOutcome(survivorId, duplicateId, movedLinks));
    }
}
