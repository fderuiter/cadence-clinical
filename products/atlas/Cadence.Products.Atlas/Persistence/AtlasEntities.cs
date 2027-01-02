using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Atlas.Persistence;

/// <summary>
/// Persisted site greenlight checklist and activation readiness record in schema <c>atlas</c>.
/// </summary>
public sealed class AtlasSiteGreenlightRecord : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalSiteId SiteKey { get; init; }

    public string CountryCode { get; set; } = string.Empty;

    public string? StudyCode { get; set; }

    public string? SiteCode { get; set; }

    public bool RegulatoryApproved { get; set; }

    public bool ContractExecuted { get; set; }

    public bool EssentialDocumentsFiled { get; set; }

    public bool StaffDelegated { get; set; }

    public bool TrainingComplete { get; set; }

    public bool SupplyReady { get; set; }

    public int CompletedFacetCount { get; set; }

    public bool IsGreenlit { get; set; }

    public string Status { get; set; } = "Pending";

    public string? GreenlightToken { get; set; }

    public string? CertifiedBy { get; set; }

    public DateTimeOffset? CertifiedAtUtc { get; set; }

    public string? SignatureReceiptId { get; set; }

    public bool IsOverridden { get; set; }

    public string? OverrideJustification { get; set; }

    public string AuditBlockHash { get; set; } = string.Empty;

    public DateTimeOffset EvaluatedAtUtc { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted Delegation of Authority (DoA) assignment or revocation record in schema <c>atlas</c>.
/// </summary>
public sealed class AtlasDoaAssignmentRecord : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalSiteId SiteKey { get; init; }

    public string AssigneeActorId { get; init; } = string.Empty;

    public string Capability { get; init; } = string.Empty;

    public string? ScopeKey { get; init; }

    public Guid? KernelGrantId { get; set; }

    public string Status { get; set; } = "Active";

    public bool EffectiveImmediately { get; set; }

    public double PropagationLatencyMs { get; set; }

    public string SignatureReceiptId { get; set; } = string.Empty;

    public string AuditBlockHash { get; set; } = string.Empty;

    public DateTimeOffset RecordedAtUtc { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted risk-based clinical monitoring visit record in schema <c>atlas</c>.
/// </summary>
public sealed class AtlasMonitoringVisitRecord : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalSiteId SiteKey { get; init; }

    public string VisitType { get; init; } = string.Empty;

    public string MonitorActorId { get; init; } = string.Empty;

    public string Status { get; set; } = "Scheduled";

    public DateTimeOffset ScheduledDateUtc { get; init; }

    public DateTimeOffset? CompletedAtUtc { get; set; }

    public string FindingsJson { get; set; } = "[]";

    public string AuditBlockHash { get; set; } = string.Empty;

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted eTMF/eISF essential document metadata record in schema <c>atlas</c>.
/// </summary>
public sealed class AtlasEssentialDocumentRecord : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalSiteId SiteKey { get; init; }

    public string TmfZoneCode { get; init; } = string.Empty;

    public int TmfZone { get; init; }

    public string TmfSection { get; init; } = string.Empty;

    public string ArtifactName { get; init; } = string.Empty;

    public string Status { get; set; } = "DRAFT";

    public string Title { get; init; } = string.Empty;

    public string FileName { get; init; } = string.Empty;

    public string ContentType { get; init; } = "application/pdf";

    public long SizeBytes { get; init; }

    public string Sha256Digest { get; init; } = string.Empty;

    public string StorageKey { get; init; } = string.Empty;

    public string AuditBlockHash { get; set; } = string.Empty;

    public string? Signer { get; set; }

    public DateTimeOffset? SignedAtUtc { get; set; }

    public string? SignatureReceiptId { get; set; }

    public string? SignatureManifestation { get; set; }

    public DateTimeOffset FiledAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted tenant-isolated binary payload for an eTMF/eISF essential document in schema <c>atlas</c>,
/// protected by forced PostgreSQL Row-Level Security.
/// </summary>
public sealed class AtlasEssentialDocumentBlobRecord : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public Guid DocumentId { get; init; }

    public string StorageKey { get; init; } = string.Empty;

    public string ContentType { get; init; } = "application/pdf";

    public long SizeBytes { get; init; }

    public string Sha256Digest { get; init; } = string.Empty;

    public byte[] ContentBytes { get; init; } = [];

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
