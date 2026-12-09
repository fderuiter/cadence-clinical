using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>
/// Persisted append-only restricted evidence record for every emergency unblinding attempt
/// (granted, replayed attestation, unauthorized, or invalid), protected by
/// <c>cadence_allocate_role</c>, <c>RESTRICTIVE</c> blinding RLS, and <c>23000</c> insert-only trigger.
/// Never stores treatment arm codes, labels, or ciphertexts.
/// </summary>
public sealed class AllocateUnblindingAttempt : IGxPAuditable
{
    public const string OutcomeGranted = "GRANTED";
    public const string OutcomeReplayedAttestation = "REPLAYED_ATTESTATION";
    public const string OutcomeMissingAttestation = "MISSING_ATTESTATION";
    public const string OutcomeUnauthorized = "UNAUTHORIZED";
    public const string OutcomeInvalidRequest = "INVALID_REQUEST";
    public const string OutcomeNotFound = "NOT_FOUND";

    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid? AllocationId { get; init; }

    public string ActorId { get; init; } = string.Empty;

    public string Outcome { get; init; } = string.Empty;

    public string FailureDetail { get; init; } = string.Empty;

    public string? StepUpTokenHash { get; init; }

    public string FailureCode { get; init; } = string.Empty;

    public string AttestationTokenHash { get; init; } = string.Empty;

    public string ClinicalJustification { get; init; } = string.Empty;

    public string PolicyVersion { get; init; } = string.Empty;

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset AttemptedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
