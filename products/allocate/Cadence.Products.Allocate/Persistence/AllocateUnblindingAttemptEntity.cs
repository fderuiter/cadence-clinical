using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>
/// Persisted append-only restricted evidence record for failed, unauthorized, or replayed
/// emergency unblinding attempts in schema <c>allocate</c>. Protected by <c>cadence_allocate_role</c>,
/// <c>RESTRICTIVE</c> blinding RLS, and insert-only <c>23000</c> immutability trigger. // deid-ignore
/// Never stores treatment arm codes, labels, or ciphertext.
/// </summary>
public sealed class AllocateUnblindingAttempt : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid? AllocationId { get; init; }

    public string ActorId { get; init; } = string.Empty;

    public string Outcome { get; init; } = string.Empty;

    public string FailureDetail { get; init; } = string.Empty;

    public string? StepUpTokenHash { get; init; }

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset AttemptedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
