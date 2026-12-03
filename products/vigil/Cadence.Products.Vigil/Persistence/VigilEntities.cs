using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Vigil.Persistence;

/// <summary>Auditable safety case linked to a scoped pseudonymous participant.</summary>
internal sealed class SafetyCase : IGxPAuditable
{
    public Guid Id { get; init; }
    public ClinicalTenantId TenantId { get; init; }
    public ClinicalStudyId StudyKey { get; init; }
    public ClinicalSiteId SiteKey { get; init; }
    public ClinicalParticipantId ParticipantKey { get; init; }
    public required string EventCode { get; init; }
    public required string ReportedTerm { get; init; }
    public DateOnly OnsetDate { get; init; }
    public bool IsSerious { get; init; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>Audit record for one comparison of an immutable Folio revision with a safety case.</summary>
internal sealed class SaeReconciliation : IGxPAuditable
{
    public Guid Id { get; init; }
    public ClinicalTenantId TenantId { get; init; }
    public ClinicalStudyId StudyKey { get; init; }
    public ClinicalSiteId SiteKey { get; init; }
    public Guid SafetyCaseId { get; init; }
    public Guid FolioFormId { get; init; }
    public long FolioRevision { get; init; }
    public required string FolioAuditBlockHash { get; init; }
    public long CaseRevision { get; init; }
    public required string ComparisonVersion { get; init; }
    public required string DiscrepanciesJson { get; init; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>Blinded CEC dossier with a separately scoped and signed determination.</summary>
internal sealed class CecDossier : IGxPAuditable
{
    public Guid Id { get; init; }
    public ClinicalTenantId TenantId { get; init; }
    public ClinicalStudyId StudyKey { get; init; }
    public ClinicalSiteId SiteKey { get; init; }
    public Guid SafetyCaseId { get; init; }
    public required string DossierCode { get; init; }
    public required string MaskedSubjectCode { get; init; }
    public required string ReportedTerm { get; init; }
    public DateOnly ReportedOnsetDate { get; init; }
    public required string ReaderOneClassification { get; init; }
    public required string ReaderTwoClassification { get; init; }
    public string? DeterminationJson { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}
