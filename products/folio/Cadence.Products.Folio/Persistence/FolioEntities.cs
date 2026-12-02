using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Folio.Persistence;

/// <summary>Persisted eCRF form record in schema <c>folio</c>.</summary>
public sealed class FolioFormRecord : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalSiteId SiteKey { get; init; }

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string VisitCode { get; init; } = string.Empty;

    public string FormCode { get; init; } = string.Empty;

    public string Status { get; set; } = "Draft";

    public string ObservationsJson { get; set; } = "{}";

    public string? SignatureReceiptId { get; set; }

    public string AuditBlockHash { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>Persisted deterministic edit-check result linked to a <see cref="FolioFormRecord"/> in schema <c>folio</c>.</summary>
public sealed class FolioEditCheckResult : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid FormId { get; init; }

    public FolioFormRecord? Form { get; init; }

    public string RuleCode { get; init; } = string.Empty;

    public string FieldCode { get; init; } = string.Empty;

    public bool Passed { get; init; }

    public string Severity { get; init; } = "Info";

    public string Message { get; init; } = string.Empty;

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset EvaluatedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>Persisted discrepancy query record linked to a <see cref="FolioFormRecord"/> in schema <c>folio</c>.</summary>
public sealed class FolioQueryRecord : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid FormId { get; init; }

    public FolioFormRecord? Form { get; init; }

    public string FieldCode { get; init; } = string.Empty;

    public string Status { get; set; } = "Open";

    public string QuestionText { get; init; } = string.Empty;

    public string? ResponseText { get; set; }

    public string? ResolutionNote { get; set; }

    public string AuditBlockHash { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>Persisted Source Data Verification record linked to a <see cref="FolioFormRecord"/> in schema <c>folio</c>.</summary>
public sealed class FolioSdvVerification : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid FormId { get; init; }

    public FolioFormRecord? Form { get; init; }

    public long FormVersionIndex { get; init; }

    public string SourceReference { get; init; } = string.Empty;

    public string VerificationOutcome { get; init; } = string.Empty;

    public string VerifiedBy { get; init; } = string.Empty;

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset VerifiedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>Persisted 21 CFR Part 11 eSource attestation linked to a <see cref="FolioFormRecord"/> in schema <c>folio</c>.</summary>
public sealed class FolioESourceAttestation : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public Guid FormId { get; init; }

    public FolioFormRecord? Form { get; init; }

    public string SourceSystem { get; init; } = string.Empty;

    public string ExternalRecordId { get; init; } = string.Empty;

    public string PayloadSha256 { get; init; } = string.Empty;

    public string SignatureReceiptId { get; init; } = string.Empty;

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset AttestedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
