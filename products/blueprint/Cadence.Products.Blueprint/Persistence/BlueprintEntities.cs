using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Blueprint.Persistence;

/// <summary>
/// Persisted version-pinned protocol compilation build record in schema <c>blueprint</c>.
/// </summary>
public sealed class BlueprintProtocolBuild : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public string ProtocolVersion { get; init; } = string.Empty;

    public string BuildFingerprint { get; init; } = string.Empty;

    public int ScheduleOfActivitiesCount { get; init; }

    public int EditCheckCount { get; init; }

    public string AuditBlockHash { get; init; } = string.Empty;

    public string? CompiledFormId { get; init; }

    public string? CompiledFormHash { get; init; }

    public DateTimeOffset CompiledAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted protocol amendment blast-radius assessment in schema <c>blueprint</c>.
/// </summary>
public sealed class BlueprintAmendmentImpact : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public string BaselineVersion { get; init; } = string.Empty;

    public string TargetVersion { get; init; } = string.Empty;

    public string AffectedVisitsJson { get; init; } = "[]";

    public string AffectedFormsJson { get; init; } = "[]";

    public string AffectedEditChecksJson { get; init; } = "[]";

    public string RegressedRuleIdsJson { get; init; } = "[]";

    public bool PreservesPriorEvidence { get; init; }

    public string AuditBlockHash { get; init; } = string.Empty;

    public Guid? SimulationReportArtifactId { get; init; }

    public Guid? SimulationReportArtifactVersionId { get; init; }

    public string? SimulationResultHash { get; init; }

    public int? MaskedDependentsCount { get; init; }

    public int? StructuralDiffCount { get; init; }

    public int? AffectedParticipantCount { get; init; }

    public int? ReconsentParticipantCount { get; init; }

    public DateTimeOffset EvaluatedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
