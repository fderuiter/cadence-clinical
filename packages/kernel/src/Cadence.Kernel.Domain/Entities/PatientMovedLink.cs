using System;

using Cadence.Core.Domain;

namespace Cadence.Kernel.Domain.Entities;

/// <summary>
/// Pseudonymous provenance record capturing a clinical record moved from a superseded duplicate participant
/// to a surviving participant during consolidation (<c>kernel.patient_moved_links</c>, <c>WORK-FEAT-745</c>).
/// Holds zero direct PII (<c>K-IDN-1</c>).
/// </summary>
public sealed class PatientMovedLink : AggregateRoot<Guid>
{
    private PatientMovedLink() { }

    private PatientMovedLink(
        Guid id,
        TenantId tenantId,
        string recordKind,
        Guid recordId,
        ParticipantId fromParticipantId,
        ParticipantId toParticipantId,
        string movedBy,
        DateTimeOffset movedAt)
        : base(id)
    {
        TenantId = tenantId;
        RecordKind = recordKind;
        RecordId = recordId;
        FromParticipantId = fromParticipantId;
        ToParticipantId = toParticipantId;
        MovedBy = movedBy;
        MovedAt = movedAt;
    }

    public TenantId TenantId { get; private set; }

    public string RecordKind { get; private set; } = string.Empty;

    public Guid RecordId { get; private set; }

    public ParticipantId FromParticipantId { get; private set; }

    public ParticipantId ToParticipantId { get; private set; }

    public string MovedBy { get; private set; } = string.Empty;

    public DateTimeOffset MovedAt { get; private set; }

    /// <summary>Creates a pseudonymous moved-record provenance link.</summary>
    public static PatientMovedLink Record(
        Guid id,
        TenantId tenantId,
        string recordKind,
        Guid recordId,
        ParticipantId fromParticipantId,
        ParticipantId toParticipantId,
        string movedBy,
        DateTimeOffset movedAt) =>
        new(id, tenantId, recordKind.Trim(), recordId, fromParticipantId, toParticipantId, movedBy.Trim(), movedAt);
}
