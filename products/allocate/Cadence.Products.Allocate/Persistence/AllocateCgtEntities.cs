using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>Vein-to-vein Cell and Gene Therapy chain-of-custody record persisted in schema <c>allocate</c>.</summary>
public sealed class AllocateCgtCustodyChain : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string StudyCode { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public string SubjectCode { get; set; } = string.Empty;
    public string Din { get; set; } = string.Empty;
    public string? BatchId { get; set; }
    public string? CollectionSiteCode { get; set; }
    public string? ManufacturingFacilityId { get; set; }
    public string Status { get; set; } = "ACTIVE";
    public string CurrentStage { get; set; } = "APHERESIS";
    public int CryoTempExcursionCount { get; set; }
    public double? LowestTempCelsius { get; set; }
    public string? UnlockToken { get; set; }
    public DateTimeOffset? HarvestedAt { get; set; }
    public DateTimeOffset? InfusedAt { get; set; }
    public DateTimeOffset? ReconciledAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>Append-only CGT custody handoff / cryogenic temperature milestone event.</summary>
public sealed class AllocateCgtMilestoneEvent : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string StudyCode { get; set; } = string.Empty;
    public Guid ChainOfCustodyId { get; set; }
    public string Stage { get; set; } = string.Empty;
    public string MilestoneType { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; }
    public string? LocationName { get; set; }
    public string? FacilityId { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? TemperatureCelsius { get; set; }
    public string? TemperatureStatus { get; set; }
    public string? CustodianId { get; set; }
    public string? CustodianName { get; set; }
    public string? CustodianRole { get; set; }
    public string? Carrier { get; set; }
    public string? TrackingNumber { get; set; }
    public bool SealIntact { get; set; } = true;
    public string? SealId { get; set; }
    public string? DryShipperId { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>Immutable dual-witness bedside identity verification record.</summary>
public sealed class AllocateCgtBedsideVerification : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string StudyCode { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public string SubjectCode { get; set; } = string.Empty;
    public string Din { get; set; } = string.Empty;
    public string? BatchId { get; set; }
    public string PatientWristbandId { get; set; } = string.Empty;
    public string PrimaryVerifierId { get; set; } = string.Empty;
    public string? PrimaryVerifierName { get; set; }
    public string? PrimaryVerifierRole { get; set; }
    public string PrimarySignatureToken { get; set; } = string.Empty;
    public string SecondaryVerifierId { get; set; } = string.Empty;
    public string? SecondaryVerifierName { get; set; }
    public string? SecondaryVerifierRole { get; set; }
    public string SecondarySignatureToken { get; set; } = string.Empty;
    public string UnlockToken { get; set; } = string.Empty;
    public DateTimeOffset VerifiedAt { get; set; }
    public bool IsMatch { get; set; }
    public string Status { get; set; } = "VERIFIED";
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>CGT vial return reconciliation entry.</summary>
public sealed class AllocateCgtVialReconciliation : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string StudyCode { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public string SubjectCode { get; set; } = string.Empty;
    public string KitNumber { get; set; } = string.Empty;
    public string VialIdentifier { get; set; } = string.Empty;
    public int ReturnedQuantity { get; set; }
    public int IntactVials { get; set; }
    public int UsedVials { get; set; }
    public double? ResidualVolumeMl { get; set; }
    public double AdherencePercentage { get; set; }
    public string Disposition { get; set; } = "RETURNED_USED";
    public string LoggedBy { get; set; } = string.Empty;
    public DateTimeOffset LoggedAt { get; set; }
    public string? CertificateId { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>Immutable dual-witness CGT biohazard destruction certificate.</summary>
public sealed class AllocateCgtDestructionCertificate : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string CertificateNumber { get; set; } = string.Empty;
    public string StudyCode { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public Guid? ChainOfCustodyId { get; set; }
    public string? SubjectCode { get; set; }
    public string? Din { get; set; }
    public string LotNumber { get; set; } = string.Empty;
    public string KitNumbersJson { get; set; } = "[]";
    public string VialIdentifiersJson { get; set; } = "[]";
    public int QuantityDestroyed { get; set; }
    public string UnitOfMeasure { get; set; } = "vials";
    public double? ResidualVolumeMl { get; set; }
    public string DestructionReason { get; set; } = string.Empty;
    public string DestructionMethod { get; set; } = string.Empty;
    public string DestructionFacility { get; set; } = string.Empty;
    public DateTimeOffset DestructionTimestamp { get; set; }
    public string Witness1Id { get; set; } = string.Empty;
    public string? Witness1Name { get; set; }
    public string? Witness1Role { get; set; }
    public string Witness1SignatureToken { get; set; } = string.Empty;
    public string Witness2Id { get; set; } = string.Empty;
    public string? Witness2Name { get; set; }
    public string? Witness2Role { get; set; }
    public string Witness2SignatureToken { get; set; } = string.Empty;
    public string CryptographicSeal { get; set; } = string.Empty;
    public string Status { get; set; } = "ISSUED";
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}
