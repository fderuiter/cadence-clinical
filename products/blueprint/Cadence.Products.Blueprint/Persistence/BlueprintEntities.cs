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

    public Guid? KernelProtocolVersionId { get; set; }

    public int? KernelProtocolVersionNumber { get; set; }

    public DateTimeOffset? PromotedAtUtc { get; set; }

    public string? PromotedBy { get; set; }

    public string? PromotionSignatureTokenId { get; set; }

    public string? PromotionAuditBlockHash { get; set; }

    public string? CanonicalUsdmSha256 { get; init; }

    public string? OpenRosaSha256 { get; init; }

    public string? DdfIrSha256 { get; init; }

    public string? OdmXmlSha256 { get; init; }

    public string? StagedTerminologySha256 { get; init; }

    public DateTimeOffset CompiledAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Append-only, immutable compiled artifact bundle bound 1:1 to a <see cref="BlueprintProtocolBuild"/>
/// in schema <c>blueprint</c>. Enforced by forced PostgreSQL tenant RLS and a <c>BEFORE UPDATE OR DELETE</c> trigger.
/// </summary>
public sealed class BlueprintCompilationArtifactRecord : IGxPAuditable
{
    public Guid BuildId { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public string CanonicalUsdmJson { get; init; } = string.Empty;

    public string? OpenRosaXml { get; init; }

    public string? DdfIrJson { get; init; }

    public string? OdmXml { get; init; }

    public string ImportNotesJson { get; init; } = "[]";

    public string StagedConceptsJson { get; init; } = "[]";

    public string StagedTerminologyJson { get; init; } = "[]";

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
