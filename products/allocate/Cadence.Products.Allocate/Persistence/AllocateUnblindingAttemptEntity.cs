using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>
/// Append-only restricted evidence record for failed, denied, or replayed emergency unblinding attempts
/// in schema <c>allocate</c>, protected by <c>cadence_allocate_role</c>, RESTRICTIVE blinding RLS,
/// and a PostgreSQL <c>23000</c> insert-only immutability trigger.
/// Never stores treatment arm codes, labels, or ciphertext.
/// </summary>
public sealed class AllocateUnblindingAttempt : IGxPAuditable
{
    public const string OutcomeDenied = "DENIED";
    public const string OutcomeReplayedOrInvalidAttestation = "ATTESTATION_FAILED_OR_REPLAYED";
    public const string OutcomeInvalidRequest = "INVALID_REQUEST";
    public const string OutcomeNotFound = "ALLOCATION_NOT_FOUND";

    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public string StudyCode { get; init; } = string.Empty;

    public Guid? AllocationId { get; init; }

    public string ActorId { get; init; } = string.Empty;

    public string Outcome { get; init; } = OutcomeDenied;

    public string FailureReason { get; init; } = string.Empty;

    public string? AttestationTokenHash { get; init; }

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset AttemptedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
