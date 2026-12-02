using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Assure.Persistence;

/// <summary>
/// Persisted ICH E6(R3) Critical-to-Quality (CtQ) factor in schema <c>assure</c>.
/// </summary>
public sealed class AssureCtqFactor : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public string FactorCode { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string RiskLevel { get; init; } = string.Empty;

    public string ToleranceLimit { get; init; } = string.Empty;

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset RegisteredAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted CAPA record linked to an <see cref="AssureCtqFactor"/> in schema <c>assure</c>.
/// </summary>
public sealed class AssureCapaRecord : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid CtqFactorId { get; init; }

    public AssureCtqFactor? CtqFactor { get; init; }

    public string CapaCode { get; init; } = string.Empty;

    public string Severity { get; init; } = string.Empty;

    public string Status { get; set; } = "Open";

    public string Summary { get; init; } = string.Empty;

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset OpenedAtUtc { get; init; }

    public DateTimeOffset? ClosedAtUtc { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted live database lock-readiness snapshot in schema <c>assure</c>.
/// </summary>
public sealed class AssureLockReadinessSnapshot : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public int ReadinessScorePercent { get; init; }

    public bool IsLockReady { get; init; }

    public string BlockersJson { get; init; } = "[]";

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset EvaluatedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
