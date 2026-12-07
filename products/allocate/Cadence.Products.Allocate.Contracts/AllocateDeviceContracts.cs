using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;

namespace Cadence.Products.Allocate.Contracts;

/// <summary>Request to parse a raw GS1 or HIBCC medical device UDI barcode.</summary>
public sealed record UdiParseRequest(string RawBarcode);

/// <summary>Parsed UDI components and validation status for an investigational device barcode.</summary>
public sealed record ParsedUdiResponse(
    string RawBarcode,
    string UdiCarrierFormat,
    string UdiDi,
    string? LotNumber,
    string? SerialNumber,
    string? ExpirationDate,
    string? ManufacturingDate,
    string? SoftwareVersion,
    bool IsValid,
    IReadOnlyList<string> ValidationErrors);

/// <summary>Request to register one or more investigational medical device inventory units.</summary>
public sealed record DeviceInventoryCreateRequest(
    string StudyCode,
    string SiteCode,
    string BrandName,
    string UdiDi,
    string LotNumber,
    string? SerialNumber = null,
    string? DeviceIdentifier = null,
    string? DeviceModel = null,
    string DeviceType = "THERAPEUTIC",
    string DeviceClassification = "CLASS_IIA",
    string? RawBarcode = null,
    DateTimeOffset? ExpirationDate = null,
    DateTimeOffset? ManufacturingDate = null,
    string? SoftwareVersion = null,
    int Quantity = 1,
    string ReasonForChange = "Investigational medical device inventory intake");

/// <summary>Investigational medical device inventory projection.</summary>
public sealed record DeviceInventoryResponse(
    string Id,
    string StudyCode,
    string SiteCode,
    string DeviceIdentifier,
    string BrandName,
    string? DeviceModel,
    string DeviceType,
    string DeviceClassification,
    string UdiDi,
    string? UdiPi,
    string UdiCarrierFormat,
    string LotNumber,
    string? SerialNumber,
    DateTimeOffset? ExpirationDate,
    DateTimeOffset? ManufacturingDate,
    string? SoftwareVersion,
    string Status,
    bool IsDispensationBlocked,
    string? AllocatedSubjectCode,
    DateTimeOffset? DispensedAt,
    string? DispensedBy,
    DateTimeOffset? QuarantinedAt,
    string? QuarantinedBy,
    string? QuarantineReason,
    DateTime CreatedAt,
    string CreatedBy,
    string ReasonForChange,
    long VersionIndex);

/// <summary>Request to dispense an investigational medical device unit to a participant.</summary>
public sealed record DeviceDispensationRequest(
    string StudyCode,
    string SiteCode,
    string SubjectCode,
    string? DeviceInventoryId = null,
    string? SerialNumber = null,
    string? ScannedBarcode = null,
    string ReasonForChange = "Investigational device dispensation to participant");

/// <summary>Result of dispensing an investigational medical device unit.</summary>
public sealed record DeviceDispensationResponse(
    string Status,
    string Message,
    DeviceInventoryResponse Device,
    DateTimeOffset DispensedAt);

/// <summary>Request to report an investigational medical device deficiency or malfunction.</summary>
public sealed record DeviceDeficiencyCreateRequest(
    string StudyCode,
    string SiteCode,
    string UdiDi,
    string LotNumber,
    string DeficiencyDescription,
    DateTimeOffset IncidentDate,
    DateTimeOffset AwarenessDate,
    string? SubjectCode = null,
    string? DeviceInventoryId = null,
    string? SerialNumber = null,
    string DeviceName = "Investigational Medical Device",
    string DeficiencyType = "MALFUNCTION",
    bool CouldLeadToSade = false,
    bool PatientInvolved = false,
    string HealthImpact = "NONE",
    string ActionTakenDevice = "QUARANTINED_AT_SITE",
    bool DeviceReturnedToSponsor = false,
    string? ReturnTrackingNumber = null,
    string QuarantineScope = "DEVICE_SERIAL",
    string ReasonForChange = "Report investigational medical device deficiency / malfunction",
    string? SignatureToken = null);

/// <summary>Reported investigational medical device deficiency projection.</summary>
public sealed record DeviceDeficiencyResponse(
    string Id,
    string StudyCode,
    string SiteCode,
    string? SubjectCode,
    string? DeviceInventoryId,
    string UdiDi,
    string LotNumber,
    string? SerialNumber,
    string DeviceName,
    string DeficiencyType,
    string DeficiencyDescription,
    DateTimeOffset IncidentDate,
    DateTimeOffset AwarenessDate,
    bool CouldLeadToSade,
    bool PatientInvolved,
    string HealthImpact,
    string ActionTakenDevice,
    bool DeviceReturnedToSponsor,
    string? ReturnTrackingNumber,
    string? RootCauseAnalysis,
    string? SponsorEvaluation,
    bool QuarantineTriggered,
    string QuarantineScope,
    string? SafetyCaseCode,
    string? SafetyClassification,
    string InvestigationStatus,
    DateTime CreatedAt,
    string CreatedBy,
    string ReasonForChange,
    long VersionIndex);

/// <summary>Request to place an investigational device lot, serial, or unit under quarantine.</summary>
public sealed record DeviceQuarantineCreateRequest(
    string StudyCode,
    string SiteCode,
    string Reason,
    string Scope = "DEVICE_SERIAL",
    string? DeviceInventoryId = null,
    string? LotNumber = null,
    string? SerialNumber = null,
    string ReasonForChange = "Initiate medical device quarantine");

/// <summary>Signed request to release an active investigational device quarantine.</summary>
public sealed record DeviceQuarantineReleaseRequest(
    string QuarantineId,
    string ReleaseJustification,
    string SignatureToken,
    string ReasonForChange = "Authorized medical device quarantine release");

/// <summary>Investigational medical device quarantine record projection.</summary>
public sealed record DeviceQuarantineResponse(
    string Id,
    string StudyCode,
    string SiteCode,
    string? DeficiencyId,
    string? DeviceInventoryId,
    string Scope,
    string? LotNumber,
    string? SerialNumber,
    string Reason,
    string Status,
    DateTimeOffset QuarantinedAt,
    string QuarantinedBy,
    DateTimeOffset? ReleasedAt,
    string? ReleasedBy,
    string? ReleaseJustification,
    DateTime CreatedAt,
    string CreatedBy,
    string ReasonForChange,
    long VersionIndex);

/// <summary>Study-level summary of device inventory, deficiencies, and active quarantines.</summary>
public sealed record DeviceInvestigationSummaryResponse(
    string StudyCode,
    int TotalDevices,
    int AvailableDevices,
    int DispensedDevices,
    int QuarantinedDevices,
    int TotalDeficiencies,
    int OpenSafetyCases,
    int SadeCount,
    int ActiveQuarantines);

/// <summary>Notification raised when an investigational device deficiency is reported.</summary>
public sealed record DeviceDeficiencyReportedNotification(
    Guid DeficiencyId,
    string StudyCode,
    string SiteCode,
    string? SubjectCode,
    string UdiDi,
    string LotNumber,
    string? SerialNumber,
    string DeficiencyType,
    string DeficiencyDescription,
    bool CouldLeadToSade,
    string? SafetyCaseCode,
    DateTimeOffset ReportedAt,
    string ReportedBy);

/// <summary>Notification raised when an investigational device unit or lot is quarantined.</summary>
public sealed record DeviceQuarantinedNotification(
    Guid QuarantineId,
    string StudyCode,
    string SiteCode,
    string Scope,
    string? UdiDi,
    string? LotNumber,
    string? SerialNumber,
    string Reason,
    DateTimeOffset QuarantinedAt,
    string QuarantinedBy);

/// <summary>Event publisher port for Allocate medical device deficiencies and quarantine actions.</summary>
public interface IAllocateDeviceEventPublisher
{
    /// <summary>Publishes a deficiency-reported notification to downstream safety subscribers.</summary>
    Task PublishDeficiencyReportedAsync(DeviceDeficiencyReportedNotification notification, CancellationToken ct = default);
    /// <summary>Publishes a device-quarantined notification to downstream clinical subscribers.</summary>
    Task PublishDeviceQuarantinedAsync(DeviceQuarantinedNotification notification, CancellationToken ct = default);
}

/// <summary>Investigational medical device UDI parsing, inventory, dispensation gating, deficiency, and quarantine service.</summary>
public interface IAllocateDeviceService
{
    /// <summary>Parses a raw GS1 or HIBCC UDI barcode into structured identifiers.</summary>
    ParsedUdiResponse ParseUdi(UdiParseRequest request);
    /// <summary>Registers investigational device inventory units for a study site.</summary>
    Task<IReadOnlyList<DeviceInventoryResponse>> RegisterInventoryAsync(GxPCallerContext caller, DeviceInventoryCreateRequest request, CancellationToken ct = default);
    /// <summary>Lists investigational device inventory units filtered by study, site, status, or UDI attributes.</summary>
    Task<IReadOnlyList<DeviceInventoryResponse>> ListInventoryAsync(GxPCallerContext caller, string studyCode, string? siteCode, string? status, string? udiDi, string? lotNumber, string? serialNumber, CancellationToken ct = default);
    /// <summary>Dispenses an unblocked investigational device unit to a participant.</summary>
    Task<DeviceDispensationResponse> DispenseDeviceAsync(GxPCallerContext caller, DeviceDispensationRequest request, CancellationToken ct = default);
    /// <summary>Logs an investigational device deficiency and triggers safety or quarantine workflows when applicable.</summary>
    Task<DeviceDeficiencyResponse> LogDeficiencyAsync(GxPCallerContext caller, DeviceDeficiencyCreateRequest request, CancellationToken ct = default);
    /// <summary>Lists device deficiency reports for a study and optional site or status filter.</summary>
    Task<IReadOnlyList<DeviceDeficiencyResponse>> ListDeficienciesAsync(GxPCallerContext caller, string studyCode, string? siteCode, string? status, CancellationToken ct = default);
    /// <summary>Retrieves a single device deficiency report by identifier.</summary>
    Task<DeviceDeficiencyResponse?> GetDeficiencyByIdAsync(GxPCallerContext caller, Guid id, CancellationToken ct = default);
    /// <summary>Initiates a quarantine hold on an investigational device unit, serial, or lot.</summary>
    Task<DeviceQuarantineResponse> InitiateQuarantineAsync(GxPCallerContext caller, DeviceQuarantineCreateRequest request, CancellationToken ct = default);
    /// <summary>Lists device quarantine records for a study and optional site or status filter.</summary>
    Task<IReadOnlyList<DeviceQuarantineResponse>> ListQuarantinesAsync(GxPCallerContext caller, string studyCode, string? siteCode, string? status, CancellationToken ct = default);
    /// <summary>Releases an active device quarantine after signed justification.</summary>
    Task<DeviceQuarantineResponse> ReleaseQuarantineAsync(GxPCallerContext caller, DeviceQuarantineReleaseRequest request, CancellationToken ct = default);
    /// <summary>Computes a study summary of device inventory, deficiencies, and quarantines.</summary>
    Task<DeviceInvestigationSummaryResponse> GetInvestigationSummaryAsync(GxPCallerContext caller, string studyCode, IReadOnlySet<string>? siteFilter = null, CancellationToken ct = default);
    /// <summary>Resolves the study and site scope for a device inventory lookup.</summary>
    Task<(string StudyCode, string SiteCode)?> GetInventoryScopeAsync(GxPCallerContext caller, string studyCode, string? deviceInventoryId, string? scannedBarcode, CancellationToken ct = default);
    /// <summary>Retrieves a device quarantine record by identifier.</summary>
    Task<DeviceQuarantineResponse?> GetQuarantineByIdAsync(GxPCallerContext caller, Guid id, CancellationToken ct = default);
}
