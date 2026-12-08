using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>Investigational medical device unit inventory record persisted in schema <c>allocate</c>.</summary>
public sealed class AllocateDeviceInventoryItem : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string StudyCode { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public string DeviceIdentifier { get; set; } = string.Empty;
    public string BrandName { get; set; } = string.Empty;
    public string? DeviceModel { get; set; }
    public string DeviceType { get; set; } = "THERAPEUTIC";
    public string DeviceClassification { get; set; } = "CLASS_IIA";
    public string UdiDi { get; set; } = string.Empty;
    public string? UdiPi { get; set; }
    public string UdiCarrierFormat { get; set; } = "GS1_HRI";
    public string LotNumber { get; set; } = string.Empty;
    public string? SerialNumber { get; set; }
    public DateTimeOffset? ExpirationDate { get; set; }
    public DateTimeOffset? ManufacturingDate { get; set; }
    public string? SoftwareVersion { get; set; }
    public string Status { get; set; } = "AVAILABLE";
    public bool IsDispensationBlocked { get; set; }
    public string? AllocatedSubjectCode { get; set; }
    public DateTimeOffset? DispensedAt { get; set; }
    public string? DispensedBy { get; set; }
    public DateTimeOffset? QuarantinedAt { get; set; }
    public string? QuarantinedBy { get; set; }
    public string? QuarantineReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>Investigational medical device deficiency / SADE vigilance report.</summary>
public sealed class AllocateDeviceDeficiency : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string StudyCode { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public string? SubjectCode { get; set; }
    public string? DeviceInventoryId { get; set; }
    public string UdiDi { get; set; } = string.Empty;
    public string LotNumber { get; set; } = string.Empty;
    public string? SerialNumber { get; set; }
    public string DeviceName { get; set; } = string.Empty;
    public string DeficiencyType { get; set; } = "MALFUNCTION";
    public string DeficiencyDescription { get; set; } = string.Empty;
    public DateTimeOffset IncidentDate { get; set; }
    public DateTimeOffset AwarenessDate { get; set; }
    public bool CouldLeadToSade { get; set; }
    public bool PatientInvolved { get; set; }
    public string HealthImpact { get; set; } = "NONE";
    public string ActionTakenDevice { get; set; } = "QUARANTINED_AT_SITE";
    public bool DeviceReturnedToSponsor { get; set; }
    public string? ReturnTrackingNumber { get; set; }
    public string? RootCauseAnalysis { get; set; }
    public string? SponsorEvaluation { get; set; }
    public bool QuarantineTriggered { get; set; }
    public string QuarantineScope { get; set; } = "DEVICE_SERIAL";
    public string? SafetyCaseCode { get; set; }
    public string? SafetyClassification { get; set; }
    public string InvestigationStatus { get; set; } = "OPEN";
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>Investigational medical device quarantine lock and release record.</summary>
public sealed class AllocateDeviceQuarantineRecord : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string StudyCode { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public string? DeficiencyId { get; set; }
    public string? DeviceInventoryId { get; set; }
    public string Scope { get; set; } = "DEVICE_SERIAL";
    public string? LotNumber { get; set; }
    public string? SerialNumber { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string Status { get; set; } = "ACTIVE";
    public DateTimeOffset QuarantinedAt { get; set; }
    public string QuarantinedBy { get; set; } = string.Empty;
    public DateTimeOffset? ReleasedAt { get; set; }
    public string? ReleasedBy { get; set; }
    public string? ReleaseJustification { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}
