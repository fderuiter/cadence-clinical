using System;

namespace Cadence.Kernel.Persistence.Runtime;

/// <summary>
/// Insert-only configuration revision activation/rejection row stored in <c>kernel.configuration_revisions</c>
/// with forced PostgreSQL Tenant RLS (<c>CORE-FEAT-751</c>).
/// </summary>
internal sealed class ConfigurationRevisionEntityRecord
{
    public long Sequence { get; init; }
    public Guid RecordId { get; init; }
    public TenantId TenantId { get; init; }
    public string RevisionId { get; init; } = string.Empty;
    public string EnvironmentName { get; init; } = string.Empty;
    public string SchemaVersion { get; init; } = string.Empty;
    public string ContentSha256 { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public Guid? PreviousRecordId { get; init; }
    public string? PreviousRevisionId { get; init; }
    public string ActorId { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; init; }
}

/// <summary>
/// Insert-only release promotion / drift-rejection row stored in <c>kernel.release_promotions</c>
/// with forced PostgreSQL Tenant RLS (<c>CORE-FEAT-756</c>, <c>CORE-FEAT-757</c>).
/// </summary>
internal sealed class ReleasePromotionEntityRecord
{
    public Guid PromotionId { get; init; }
    public TenantId TenantId { get; init; }
    public string ReleaseTag { get; init; } = string.Empty;
    public string ImageDigestSha256 { get; init; } = string.Empty;
    public string ConfigRevisionId { get; init; } = string.Empty;
    public string ConfigRevisionSha256 { get; init; } = string.Empty;
    public string TargetEnvironment { get; init; } = string.Empty;
    public string MinCompatibleReaderVersion { get; init; } = string.Empty;
    public string MaxWriterVersion { get; init; } = string.Empty;
    public string AcceptedStateFormat { get; init; } = string.Empty;
    public string QualificationId { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string ActorId { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; init; }
}

/// <summary>
/// Insert-only operational incident row stored in <c>kernel.operational_incidents</c>
/// with forced PostgreSQL Tenant RLS (<c>CORE-FEAT-758</c>).
/// </summary>
internal sealed class OperationalIncidentEntityRecord
{
    public Guid IncidentId { get; init; }
    public TenantId TenantId { get; init; }
    public string CorrelationId { get; init; } = string.Empty;
    public string AffectedFamily { get; init; } = string.Empty;
    public string Severity { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string? ScopeKey { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }
    public DateTimeOffset? ResolvedAtUtc { get; init; }
}

/// <summary>
/// Cluster-wide insert-only requalification latch transition row stored in <c>kernel.operation_family_latch_events</c>
/// (<c>CORE-FEAT-750</c>). Persists latch state across host restarts and propagates platform-scoped requalification
/// across all replicas.
/// </summary>
internal sealed class OperationFamilyLatchEventRecord
{
    public long Sequence { get; init; }
    public string Family { get; init; } = string.Empty;
    public bool RequiresRequalification { get; init; }
    public string ActorId { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public string SourceHost { get; init; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; init; }
}
