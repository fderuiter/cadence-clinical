using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>
/// Persisted study randomization scheme in schema <c>allocate</c>.
/// </summary>
public sealed class AllocateRandomizationScheme : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public string SchemeCode { get; init; } = string.Empty;

    public int BlockSize { get; init; }

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset RegisteredAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted blinded treatment arm definition in schema <c>allocate</c>, protected by
/// <c>cadence_allocate_role</c> and RESTRICTIVE blinding RLS.
/// </summary>
public sealed class AllocateTreatmentArm : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid SchemeId { get; init; }

    public AllocateRandomizationScheme? Scheme { get; init; }

    public string ArmCode { get; init; } = string.Empty;

    public string ArmLabel { get; init; } = string.Empty;

    public int AllocationRatio { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted append-only participant randomization allocation in schema <c>allocate</c>,
/// protected by <c>cadence_allocate_role</c>, RESTRICTIVE blinding RLS, and insert-only trigger.
/// </summary>
public sealed class AllocateRandomizationAllocation : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid SchemeId { get; init; }

    public AllocateRandomizationScheme? Scheme { get; init; }

    public Guid TreatmentArmId { get; init; }

    public AllocateTreatmentArm? TreatmentArm { get; init; }

    public string ArmCiphertext { get; init; } = string.Empty;

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string StratumKey { get; init; } = string.Empty;

    public string KitReference { get; init; } = string.Empty;

    public int SequenceNumber { get; init; }

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset AllocatedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted append-only emergency unblinding event in schema <c>allocate</c>,
/// bound to a 21 CFR Part 11 e-signature receipt and protected by insert-only trigger.
/// </summary>
public sealed class AllocateUnblindingEvent : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public string StudyCode { get; init; } = string.Empty;

    public Guid AllocationId { get; init; }

    public AllocateSubjectAllocation? Allocation { get; init; }

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string SubjectCode { get; init; } = string.Empty;

    public string SignerDisplayName { get; init; } = string.Empty;

    public string ClinicalJustification { get; init; } = string.Empty;

    public string ApprovalsJson { get; init; } = "[]";

    public string PolicyVersion { get; init; } = "v1";

    public string Decision { get; init; } = "GRANTED";

    public string SignatureReceiptId { get; init; } = string.Empty;

    public string SignatureHash { get; init; } = string.Empty;

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset UnblindedAtUtc { get; init; }

    public DateTimeOffset DisclosureExpiresAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted clinical supply kit custody record in schema <c>allocate</c>.
/// </summary>
public sealed class AllocateSupplyKit : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalSiteId SiteKey { get; init; }

    public string KitReference { get; init; } = string.Empty;

    public string LotNumber { get; init; } = string.Empty;

    public string Status { get; set; } = "Received";

    public ClinicalParticipantId? DispensedToParticipantKey { get; set; }

    public DateTimeOffset ExpiresAtUtc { get; init; }

    public string AuditBlockHash { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
