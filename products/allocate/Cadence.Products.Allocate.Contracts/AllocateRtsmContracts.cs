using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;

namespace Cadence.Products.Allocate.Contracts;

/// <summary>Request to validate an investigational product kit barcode against expected lot metadata.</summary>
public sealed record IpKitScanValidateRequest(
    [property: JsonPropertyName("kit_number")] string KitNumber,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("scanned_lot_number")] string? ScannedLotNumber = null);

/// <summary>Barcode validation result indicating lot match and dispensation eligibility.</summary>
public sealed record IpKitScanValidateResponse(
    [property: JsonPropertyName("kit_number")] string KitNumber,
    [property: JsonPropertyName("expected_lot_number")] string ExpectedLotNumber,
    [property: JsonPropertyName("scanned_lot_number")] string? ScannedLotNumber,
    [property: JsonPropertyName("is_lot_match")] bool IsLotMatch,
    [property: JsonPropertyName("is_valid")] bool IsValid,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("message")] string Message);

/// <summary>Individual kit reconciliation payload within an IP kit reconciliation batch.</summary>
public sealed record IpKitItemReconcileRequest(
    [property: JsonPropertyName("kit_number")] string KitNumber,
    [property: JsonPropertyName("lot_number")] string LotNumber,
    [property: JsonPropertyName("expected_lot_number")] string ExpectedLotNumber,
    [property: JsonPropertyName("residual_volume_ml")] double? ResidualVolumeMl,
    [property: JsonPropertyName("residual_volume_percentage")] double? ResidualVolumePercentage,
    [property: JsonPropertyName("disposition")] string Disposition,
    [property: JsonPropertyName("disposition_reason")] string DispositionReason,
    [property: JsonPropertyName("notes")] string? Notes = null);

/// <summary>Batch request to reconcile investigational product kits at a study site.</summary>
public sealed record IpKitBatchReconciliationRequest(
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("items")] List<IpKitItemReconcileRequest> Items,
    [property: JsonPropertyName("processed_by")] string? ProcessedBy = null,
    [property: JsonPropertyName("notes")] string? Notes = null,
    [property: JsonPropertyName("reason_for_change")] string ReasonForChange = "Batch IP kit reconciliation");

/// <summary>Reconciled investigational product kit line-item projection.</summary>
public sealed record IpKitItemResponse(
    [property: JsonPropertyName("kit_number")] string KitNumber,
    [property: JsonPropertyName("lot_number")] string LotNumber,
    [property: JsonPropertyName("expected_lot_number")] string ExpectedLotNumber,
    [property: JsonPropertyName("residual_volume_ml")] double? ResidualVolumeMl,
    [property: JsonPropertyName("residual_volume_percentage")] double? ResidualVolumePercentage,
    [property: JsonPropertyName("disposition")] string Disposition,
    [property: JsonPropertyName("disposition_reason")] string DispositionReason,
    [property: JsonPropertyName("is_quarantined")] bool IsQuarantined);

/// <summary>Digitally signed IP kit batch reconciliation certificate projection.</summary>
public sealed record IpKitCertificateResponse(
    [property: JsonPropertyName("certificate_id")] string CertificateId,
    [property: JsonPropertyName("batch_id")] string BatchId,
    [property: JsonPropertyName("batch_number")] string BatchNumber,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("issued_by")] string IssuedBy,
    [property: JsonPropertyName("issued_at")] DateTimeOffset IssuedAt,
    [property: JsonPropertyName("kit_numbers")] List<string> KitNumbers,
    [property: JsonPropertyName("digital_signature")] string DigitalSignature);

/// <summary>Batch IP kit reconciliation summary and issued certificate projection.</summary>
public sealed record IpKitReconciliationBatchResponse(
    [property: JsonPropertyName("batch_id")] string BatchId,
    [property: JsonPropertyName("batch_number")] string BatchNumber,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("processed_by")] string ProcessedBy,
    [property: JsonPropertyName("processed_at")] DateTimeOffset ProcessedAt,
    [property: JsonPropertyName("total_kits")] int TotalKits,
    [property: JsonPropertyName("quarantined_kits")] int QuarantinedKits,
    [property: JsonPropertyName("certificate_id")] string CertificateId,
    [property: JsonPropertyName("items")] List<IpKitItemResponse> Items,
    [property: JsonPropertyName("certificate")] IpKitCertificateResponse Certificate);

/// <summary>Site investigational product kit inventory projection.</summary>
public sealed record IpKitInventoryResponse(
    [property: JsonPropertyName("kit_number")] string KitNumber,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("lot_number")] string LotNumber,
    [property: JsonPropertyName("expiration_date")] DateTimeOffset ExpirationDate,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("residual_volume_ml")] double? ResidualVolumeMl = null,
    [property: JsonPropertyName("residual_volume_percentage")] double? ResidualVolumePercentage = null);

/// <summary>Seed item definition for initializing site IP kit inventory.</summary>
public sealed record IpKitSeedItem(
    [property: JsonPropertyName("kit_number")] string KitNumber,
    [property: JsonPropertyName("lot_number")] string LotNumber,
    [property: JsonPropertyName("expiration_date")] DateTimeOffset ExpirationDate,
    [property: JsonPropertyName("status")] string? Status = null,
    [property: JsonPropertyName("residual_volume_ml")] double? ResidualVolumeMl = null,
    [property: JsonPropertyName("residual_volume_percentage")] double? ResidualVolumePercentage = null,
    [property: JsonPropertyName("treatment_arm")] string? TreatmentArm = null);

/// <summary>Request to seed investigational product kits for a study site.</summary>
public sealed record SeedInventoryRequest(
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("kits")] List<IpKitSeedItem> Kits);

/// <summary>RTSM investigational product kit inventory, barcode validation, and batch reconciliation service.</summary>
public interface IAllocateIpKitService
{
    /// <summary>Validates a scanned IP kit barcode against assigned inventory metadata.</summary>
    Task<IpKitScanValidateResponse> ValidateScannedBarcodeAsync(
        GxPCallerContext caller,
        IpKitScanValidateRequest request,
        CancellationToken ct = default);

    /// <summary>Processes a batch IP kit reconciliation and issues a signed reconciliation certificate.</summary>
    Task<IpKitReconciliationBatchResponse> ProcessBatchReconciliationAsync(
        GxPCallerContext caller,
        IpKitBatchReconciliationRequest request,
        CancellationToken ct = default);

    /// <summary>Retrieves a previously issued IP kit reconciliation certificate by identifier.</summary>
    Task<IpKitCertificateResponse?> GetCertificateAsync(
        GxPCallerContext caller,
        string certificateId,
        CancellationToken ct = default);

    /// <summary>Lists IP kit inventory units assigned to a study site.</summary>
    Task<IReadOnlyList<IpKitInventoryResponse>> GetSiteInventoryAsync(
        GxPCallerContext caller,
        string studyCode,
        string siteCode,
        CancellationToken ct = default);

    /// <summary>Seeds initial IP kit inventory items for a study site.</summary>
    Task<IReadOnlyList<IpKitInventoryResponse>> SeedSiteInventoryAsync(
        GxPCallerContext caller,
        string studyCode,
        string siteCode,
        IReadOnlyList<IpKitSeedItem> kits,
        string reasonForChange,
        CancellationToken ct = default);

    /// <summary>Returns the distinct site codes owning the requested kit numbers in a study.</summary>
    Task<IReadOnlyList<string>> GetExistingKitSitesAsync(
        GxPCallerContext caller,
        string studyCode,
        IEnumerable<string> kitNumbers,
        CancellationToken ct = default);
}
