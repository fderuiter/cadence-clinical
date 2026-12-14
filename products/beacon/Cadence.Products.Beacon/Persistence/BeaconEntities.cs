using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Beacon.Persistence;

/// <summary>
/// Persisted electronic informed consent record in schema <c>beacon</c>.
/// </summary>
public sealed class BeaconConsentRecord : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalSiteId SiteKey { get; init; }

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string TemplateCode { get; init; } = string.Empty;

    public string ConsentRevision { get; init; } = string.Empty;

    public string Locale { get; init; } = "en-US";

    public int ComprehensionScore { get; init; }

    public decimal? LivenessScore { get; init; }

    public string LivenessMode { get; init; } = "camera";

    public string? LivenessAttestedBy { get; init; }

    public string LivenessTokenHash { get; init; } = string.Empty;

    public string DocumentDigestSha256 { get; init; } = string.Empty;

    public string SignatureReceiptId { get; init; } = string.Empty;

    public string AuditBlockHash { get; init; } = string.Empty;

    public string Status { get; set; } = "Active";

    public DateTimeOffset SignedAtUtc { get; init; }

    public DateTimeOffset? WithdrawnAtUtc { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted idempotent offline eCOA/ePRO submission receipt in schema <c>beacon</c>.
/// </summary>
public sealed class BeaconOfflineSubmissionReceipt : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string IdempotencyKey { get; init; } = string.Empty;

    public string ConsentRevision { get; init; } = string.Empty;

    public string PayloadHash { get; init; } = string.Empty;

    public string Locale { get; init; } = "en-US";

    public DateTimeOffset CapturedAtUtc { get; init; }

    public DateTimeOffset ConfirmedAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}

/// <summary>
/// Persisted amendment re-consent gate in schema <c>beacon</c>.
/// </summary>
public sealed class BeaconReconsentRequirement : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public ClinicalParticipantId ParticipantKey { get; init; }

    public string TemplateCode { get; init; } = string.Empty;

    public string RequiredRevision { get; init; } = string.Empty;

    public bool IsSatisfied { get; set; }

    public DateTimeOffset RequestedAtUtc { get; init; }

    public DateTimeOffset? SatisfiedAtUtc { get; set; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
