using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>
/// Append-only restricted evidence record capturing every granted, denied, or replayed emergency unblinding attempt
/// in schema <c>allocate</c>, protected by <c>cadence_allocate_role</c>, RESTRICTIVE blinding RLS, and <c>23000</c>
/// insert-only immutability trigger. Never stores treatment arm values.
/// </summary>
public sealed class AllocateUnblindingAttempt : IGxPAuditable
{
    public const string DecisionGranted = "GRANTED";
    public const string DecisionDeniedAuthority = "DENIED_AUTHORITY";
    public const string DecisionDeniedReplay = "DENIED_REPLAY";
    public const string DecisionDeniedInvalidRequest = "DENIED_INVALID_REQUEST";
    public const string DecisionFailedEvidenceUnavailable = "FAILED_EVIDENCE_UNAVAILABLE";

    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public string StudyCode { get; init; } = string.Empty;

    public Guid? AllocationId { get; init; }

    public string? SubjectCode { get; init; }

    public string ActorId { get; init; } = string.Empty;

    public string Decision { get; init; } = string.Empty;

    public string? FailureReason { get; init; }

    public string? AttestationTokenHash { get; init; }

    public string? ClinicalJustification { get; init; }

    public string PolicyVersion { get; init; } = "v1";

    public DateTimeOffset AttemptedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
