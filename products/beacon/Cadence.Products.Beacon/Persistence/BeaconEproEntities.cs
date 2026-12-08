using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Beacon.Persistence;

/// <summary>
/// Persisted durable ePRO submission record in schema <c>beacon</c>.
/// </summary>
public sealed class BeaconEproSubmission : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string DiaryId { get; init; } = string.Empty;

    public string IdempotencyKey { get; init; } = string.Empty;

    public string ConsentRevision { get; init; } = string.Empty;

    public DateTimeOffset DeviceTimestampUtc { get; init; }

    public DateTimeOffset ServerTimestampUtc { get; init; }

    public string AnswersJson { get; init; } = "{}";

    public string OfflineSyncMarkersJson { get; init; } = "{}";

    public string SyncStatus { get; set; } = "RESOLVED";

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = "ePRO participant submission";

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted quarantined ePRO submission awaiting clinical triage in schema <c>beacon</c>.
/// </summary>
public sealed class BeaconEproQuarantinedSubmission : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string DiaryId { get; init; } = string.Empty;

    public string IdempotencyKey { get; init; } = string.Empty;

    public DateTimeOffset DeviceTimestampUtc { get; init; }

    public string AnswersJson { get; set; } = "{}";

    public string OriginalAnswersJson { get; init; } = "{}";

    public string OfflineSyncMarkersJson { get; init; } = "{}";

    public string ValidationErrorsJson { get; init; } = "[]";

    public string Status { get; set; } = "QUARANTINED";

    public string TriageHistoryJson { get; set; } = "[]";

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = "ePRO submission quarantined for validation triage";

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted defeated ePRO submission preserved for ALCOA+ conflict-resolution auditability in schema <c>beacon</c>.
/// </summary>
public sealed class BeaconEproDefeatedSubmission : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string DiaryId { get; init; } = string.Empty;

    public string IdempotencyKey { get; init; } = string.Empty;

    public Guid WinningSubmissionId { get; init; }

    public DateTimeOffset DeviceTimestampUtc { get; init; }

    public string AnswersJson { get; init; } = "{}";

    public string OfflineSyncMarkersJson { get; init; } = "{}";

    public string Status { get; set; } = "DEFEATED_BY_CONFLICT_RESOLUTION";

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = "Defeated by online-merge conflict resolution";

    public long VersionIndex { get; set; } = 1;
}
