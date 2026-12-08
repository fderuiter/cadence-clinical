using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>RTSM investigational product kit inventory item persisted in schema <c>allocate</c>.</summary>
public sealed class AllocateIpKitItem : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string KitNumber { get; set; } = string.Empty;
    public string StudyCode { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public string LotNumber { get; set; } = string.Empty;
    public DateTimeOffset ExpirationDate { get; set; }
    public string Status { get; set; } = "AVAILABLE";
    public string? TreatmentArm { get; set; }
    public string? AssignedSubjectCode { get; set; }
    public Guid? AssignedRandomizationId { get; set; }
    public DateTimeOffset? DispensedAt { get; set; }
    public double? ResidualVolumeMl { get; set; }
    public double? ResidualVolumePercentage { get; set; }
    public string? DispositionReason { get; set; }
    public string? LastReconciledBatchId { get; set; }
    public DateTimeOffset? LastReconciledAt { get; set; }
    public string? LastReconciledBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>Immutable RTSM IP kit batch reconciliation record.</summary>
public sealed class AllocateIpKitBatch : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string BatchNumber { get; set; } = string.Empty;
    public string StudyCode { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public string ProcessedBy { get; set; } = string.Empty;
    public DateTimeOffset ProcessedAt { get; set; }
    public int TotalKits { get; set; }
    public int QuarantinedKits { get; set; }
    public string CertificateId { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public string ItemsJson { get; set; } = "[]";
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>Immutable signed RTSM IP kit reconciliation certificate.</summary>
public sealed class AllocateIpKitCertificate : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string CertificateId { get; set; } = string.Empty;
    public string BatchId { get; set; } = string.Empty;
    public string BatchNumber { get; set; } = string.Empty;
    public string StudyCode { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public string IssuedBy { get; set; } = string.Empty;
    public DateTimeOffset IssuedAt { get; set; }
    public string KitNumbersJson { get; set; } = "[]";
    public string SummaryJson { get; set; } = "{}";
    public string DigitalSignature { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}
