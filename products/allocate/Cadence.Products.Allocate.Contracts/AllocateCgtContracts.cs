using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;

namespace Cadence.Products.Allocate.Contracts;

/// <summary>Request to initialize apheresis collection for a CGT chain of custody record.</summary>
public sealed record CgtApheresisCreateRequest(
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("collection_site_code")] string CollectionSiteCode,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("din")] string? Din = null,
    [property: JsonPropertyName("collection_timestamp")] DateTimeOffset? CollectionTimestamp = null,
    [property: JsonPropertyName("apheresis_bag_identifier")] string? ApheresisBagIdentifier = null,
    [property: JsonPropertyName("volume_ml")] double? VolumeMl = null,
    [property: JsonPropertyName("cell_count_billions")] double? CellCountBillions = null,
    [property: JsonPropertyName("custodian_id")] string? CustodianId = null,
    [property: JsonPropertyName("custodian_name")] string? CustodianName = null,
    [property: JsonPropertyName("custodian_role")] string? CustodianRole = null,
    [property: JsonPropertyName("notes")] string? Notes = null);

/// <summary>Vein-to-vein Cell and Gene Therapy chain of custody projection.</summary>
public sealed record CgtChainOfCustodyResponse(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("din")] string Din,
    [property: JsonPropertyName("batch_id")] string? BatchId,
    [property: JsonPropertyName("collection_site_code")] string? CollectionSiteCode,
    [property: JsonPropertyName("manufacturing_facility_id")] string? ManufacturingFacilityId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("current_stage")] string CurrentStage,
    [property: JsonPropertyName("cryo_temp_excursion_count")] int CryoTempExcursionCount,
    [property: JsonPropertyName("lowest_temp_celsius")] double? LowestTempCelsius,
    [property: JsonPropertyName("unlock_token")] string? UnlockToken,
    [property: JsonPropertyName("harvested_at")] DateTimeOffset? HarvestedAt,
    [property: JsonPropertyName("infused_at")] DateTimeOffset? InfusedAt,
    [property: JsonPropertyName("reconciled_at")] DateTimeOffset? ReconciledAt,
    [property: JsonPropertyName("created_at")] DateTime CreatedAt,
    [property: JsonPropertyName("created_by")] string CreatedBy);

/// <summary>Request to append a chain of custody transit or cold-chain milestone.</summary>
public sealed record CgtMilestoneCreateRequest(
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("chain_of_custody_id")] Guid ChainOfCustodyId,
    [property: JsonPropertyName("stage")] string Stage,
    [property: JsonPropertyName("milestone_type")] string MilestoneType,
    [property: JsonPropertyName("timestamp")] DateTimeOffset? Timestamp = null,
    [property: JsonPropertyName("location_name")] string? LocationName = null,
    [property: JsonPropertyName("facility_id")] string? FacilityId = null,
    [property: JsonPropertyName("latitude")] double? Latitude = null,
    [property: JsonPropertyName("longitude")] double? Longitude = null,
    [property: JsonPropertyName("temperature_celsius")] double? TemperatureCelsius = null,
    [property: JsonPropertyName("custodian_id")] string? CustodianId = null,
    [property: JsonPropertyName("custodian_name")] string? CustodianName = null,
    [property: JsonPropertyName("custodian_role")] string? CustodianRole = null,
    [property: JsonPropertyName("carrier")] string? Carrier = null,
    [property: JsonPropertyName("tracking_number")] string? TrackingNumber = null,
    [property: JsonPropertyName("seal_intact")] bool SealIntact = true,
    [property: JsonPropertyName("seal_id")] string? SealId = null,
    [property: JsonPropertyName("dry_shipper_id")] string? DryShipperId = null,
    [property: JsonPropertyName("notes")] string? Notes = null);

/// <summary>Recorded CGT chain of custody transit or cold-chain milestone projection.</summary>
public sealed record CgtMilestoneResponse(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("chain_of_custody_id")] Guid ChainOfCustodyId,
    [property: JsonPropertyName("stage")] string Stage,
    [property: JsonPropertyName("milestone_type")] string MilestoneType,
    [property: JsonPropertyName("timestamp")] DateTimeOffset Timestamp,
    [property: JsonPropertyName("location_name")] string? LocationName,
    [property: JsonPropertyName("facility_id")] string? FacilityId,
    [property: JsonPropertyName("latitude")] double? Latitude,
    [property: JsonPropertyName("longitude")] double? Longitude,
    [property: JsonPropertyName("temperature_celsius")] double? TemperatureCelsius,
    [property: JsonPropertyName("temperature_status")] string? TemperatureStatus,
    [property: JsonPropertyName("custodian_id")] string? CustodianId,
    [property: JsonPropertyName("custodian_name")] string? CustodianName,
    [property: JsonPropertyName("custodian_role")] string? CustodianRole,
    [property: JsonPropertyName("carrier")] string? Carrier,
    [property: JsonPropertyName("tracking_number")] string? TrackingNumber,
    [property: JsonPropertyName("seal_intact")] bool SealIntact,
    [property: JsonPropertyName("seal_id")] string? SealId,
    [property: JsonPropertyName("dry_shipper_id")] string? DryShipperId,
    [property: JsonPropertyName("notes")] string? Notes);

/// <summary>Request to bind a manufactured batch identifier to an active CGT chain of custody.</summary>
public sealed record CgtManufacturingBindRequest(
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("chain_of_custody_id")] Guid ChainOfCustodyId,
    [property: JsonPropertyName("batch_id")] string BatchId,
    [property: JsonPropertyName("manufacturing_facility_id")] string ManufacturingFacilityId,
    [property: JsonPropertyName("synthesis_start")] DateTimeOffset? SynthesisStart = null,
    [property: JsonPropertyName("synthesis_end")] DateTimeOffset? SynthesisEnd = null,
    [property: JsonPropertyName("release_qc_status")] string? ReleaseQcStatus = null,
    [property: JsonPropertyName("qualified_person_signoff_id")] string? QualifiedPersonSignoffId = null,
    [property: JsonPropertyName("notes")] string? Notes = null);

/// <summary>Dual-witness bedside barcode verification request prior to CGT infusion.</summary>
public sealed record CgtBedsideVerificationRequest(
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("din")] string Din,
    [property: JsonPropertyName("batch_id")] string? BatchId,
    [property: JsonPropertyName("bag_barcode_payload")] string BagBarcodePayload,
    [property: JsonPropertyName("patient_wristband_id")] string PatientWristbandId,
    [property: JsonPropertyName("primary_verifier_id")] string PrimaryVerifierId,
    [property: JsonPropertyName("primary_verifier_name")] string? PrimaryVerifierName = null,
    [property: JsonPropertyName("primary_verifier_role")] string? PrimaryVerifierRole = null,
    [property: JsonPropertyName("primary_signature_token")] string PrimarySignatureToken = "",
    [property: JsonPropertyName("secondary_verifier_id")] string SecondaryVerifierId = "",
    [property: JsonPropertyName("secondary_verifier_name")] string? SecondaryVerifierName = null,
    [property: JsonPropertyName("secondary_verifier_role")] string? SecondaryVerifierRole = null,
    [property: JsonPropertyName("secondary_signature_token")] string SecondarySignatureToken = "",
    [property: JsonPropertyName("notes")] string? Notes = null)
{
    /// <summary>Builds the canonical signature target binding identifier for bedside verification.</summary>
    public string TargetRecordBindingId() =>
        $"{(StudyCode ?? string.Empty).Trim()}:{(SubjectCode ?? string.Empty).Trim()}:{(Din ?? string.Empty).Trim()}:{(BatchId ?? string.Empty).Trim()}";
}

/// <summary>Result of dual-witness bedside verification including one-time infusion unlock token.</summary>
public sealed record CgtBedsideVerificationResponse(
    [property: JsonPropertyName("verification_id")] Guid VerificationId,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("din")] string Din,
    [property: JsonPropertyName("batch_id")] string? BatchId,
    [property: JsonPropertyName("patient_wristband_id")] string PatientWristbandId,
    [property: JsonPropertyName("primary_verifier_id")] string PrimaryVerifierId,
    [property: JsonPropertyName("secondary_verifier_id")] string SecondaryVerifierId,
    [property: JsonPropertyName("unlock_token")] string UnlockToken,
    [property: JsonPropertyName("verified_at")] DateTimeOffset VerifiedAt,
    [property: JsonPropertyName("is_match")] bool IsMatch,
    [property: JsonPropertyName("status")] string Status);

/// <summary>Request to execute CGT infusion using a valid bedside verification unlock token.</summary>
public sealed record CgtInfusionExecuteRequest(
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("chain_of_custody_id")] Guid ChainOfCustodyId,
    [property: JsonPropertyName("unlock_token")] string UnlockToken,
    [property: JsonPropertyName("primary_verifier_id")] string PrimaryVerifierId,
    [property: JsonPropertyName("infusion_start")] DateTimeOffset? InfusionStart = null,
    [property: JsonPropertyName("infusion_end")] DateTimeOffset? InfusionEnd = null,
    [property: JsonPropertyName("volume_infused_ml")] double? VolumeInfusedMl = null,
    [property: JsonPropertyName("adverse_event_observed")] bool AdverseEventObserved = false,
    [property: JsonPropertyName("notes")] string? Notes = null);

/// <summary>Request to reconcile returned CGT vials or residual infusion materials.</summary>
public sealed record CgtVialReturnReconciliationRequest(
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("kit_number")] string KitNumber,
    [property: JsonPropertyName("vial_identifier")] string VialIdentifier,
    [property: JsonPropertyName("returned_quantity")] int ReturnedQuantity = 1,
    [property: JsonPropertyName("intact_vials")] int IntactVials = 0,
    [property: JsonPropertyName("used_vials")] int UsedVials = 1,
    [property: JsonPropertyName("residual_volume_ml")] double? ResidualVolumeMl = null,
    [property: JsonPropertyName("logged_by")] string? LoggedBy = null,
    [property: JsonPropertyName("notes")] string? Notes = null);

/// <summary>Reconciled CGT vial return projection.</summary>
public sealed record CgtVialReturnReconciliationResponse(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("kit_number")] string KitNumber,
    [property: JsonPropertyName("vial_identifier")] string VialIdentifier,
    [property: JsonPropertyName("returned_quantity")] int ReturnedQuantity,
    [property: JsonPropertyName("intact_vials")] int IntactVials,
    [property: JsonPropertyName("used_vials")] int UsedVials,
    [property: JsonPropertyName("residual_volume_ml")] double? ResidualVolumeMl,
    [property: JsonPropertyName("adherence_percentage")] double AdherencePercentage,
    [property: JsonPropertyName("disposition")] string Disposition,
    [property: JsonPropertyName("logged_by")] string LoggedBy,
    [property: JsonPropertyName("logged_at")] DateTimeOffset LoggedAt,
    [property: JsonPropertyName("certificate_id")] string? CertificateId,
    [property: JsonPropertyName("notes")] string? Notes);

/// <summary>Dual-witness request to generate a cryptographically sealed CGT destruction certificate.</summary>
public sealed record CgtDestructionCertificateCreateRequest(
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("lot_number")] string LotNumber,
    [property: JsonPropertyName("kit_numbers")] List<string> KitNumbers,
    [property: JsonPropertyName("vial_identifiers")] List<string> VialIdentifiers,
    [property: JsonPropertyName("destruction_reason")] string DestructionReason,
    [property: JsonPropertyName("destruction_method")] string DestructionMethod,
    [property: JsonPropertyName("destruction_facility")] string DestructionFacility,
    [property: JsonPropertyName("witness_1_id")] string Witness1Id,
    [property: JsonPropertyName("witness_1_name")] string? Witness1Name = null,
    [property: JsonPropertyName("witness_1_role")] string? Witness1Role = null,
    [property: JsonPropertyName("witness_1_signature_token")] string Witness1SignatureToken = "",
    [property: JsonPropertyName("witness_2_id")] string Witness2Id = "",
    [property: JsonPropertyName("witness_2_name")] string? Witness2Name = null,
    [property: JsonPropertyName("witness_2_role")] string? Witness2Role = null,
    [property: JsonPropertyName("witness_2_signature_token")] string Witness2SignatureToken = "",
    [property: JsonPropertyName("quantity_destroyed")] int QuantityDestroyed = 1,
    [property: JsonPropertyName("residual_volume_ml")] double? ResidualVolumeMl = null,
    [property: JsonPropertyName("subject_code")] string? SubjectCode = null,
    [property: JsonPropertyName("din")] string? Din = null,
    [property: JsonPropertyName("coc_id")] Guid? CocId = null,
    [property: JsonPropertyName("notes")] string? Notes = null)
{
    /// <summary>Builds the canonical signature target binding identifier for witnessed destruction.</summary>
    public string TargetRecordBindingId() =>
        $"{(StudyCode ?? string.Empty).Trim()}:{(SiteCode ?? string.Empty).Trim()}:{(LotNumber ?? string.Empty).Trim()}:{(Din ?? string.Empty).Trim()}";
}

/// <summary>Cryptographically sealed CGT vial destruction certificate projection.</summary>
public sealed record CgtDestructionCertificateResponse(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("certificate_number")] string CertificateNumber,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("site_code")] string SiteCode,
    [property: JsonPropertyName("chain_of_custody_id")] Guid? ChainOfCustodyId,
    [property: JsonPropertyName("subject_code")] string? SubjectCode,
    [property: JsonPropertyName("din")] string? Din,
    [property: JsonPropertyName("lot_number")] string LotNumber,
    [property: JsonPropertyName("kit_numbers")] List<string> KitNumbers,
    [property: JsonPropertyName("vial_identifiers")] List<string> VialIdentifiers,
    [property: JsonPropertyName("quantity_destroyed")] int QuantityDestroyed,
    [property: JsonPropertyName("unit_of_measure")] string UnitOfMeasure,
    [property: JsonPropertyName("residual_volume_ml")] double? ResidualVolumeMl,
    [property: JsonPropertyName("destruction_reason")] string DestructionReason,
    [property: JsonPropertyName("destruction_method")] string DestructionMethod,
    [property: JsonPropertyName("destruction_facility")] string DestructionFacility,
    [property: JsonPropertyName("destruction_timestamp")] DateTimeOffset DestructionTimestamp,
    [property: JsonPropertyName("witness_1_id")] string Witness1Id,
    [property: JsonPropertyName("witness_2_id")] string Witness2Id,
    [property: JsonPropertyName("cryptographic_seal")] string CryptographicSeal,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("notes")] string? Notes);

/// <summary>Request to verify an HMAC-protected CGT chain of custody barcode payload.</summary>
public sealed record CgtBarcodeVerifyRequest(
    [property: JsonPropertyName("barcode_payload")] string BarcodePayload,
    [property: JsonPropertyName("expected_subject_code")] string? ExpectedSubjectCode = null,
    [property: JsonPropertyName("expected_din")] string? ExpectedDin = null,
    [property: JsonPropertyName("expected_batch_id")] string? ExpectedBatchId = null);

/// <summary>Barcode authenticity and identity match verification result.</summary>
public sealed record CgtBarcodeVerifyResponse(
    [property: JsonPropertyName("is_valid")] bool IsValid,
    [property: JsonPropertyName("failure_reason")] string? FailureReason,
    [property: JsonPropertyName("barcode_id")] string? BarcodeId,
    [property: JsonPropertyName("study_code")] string? StudyCode,
    [property: JsonPropertyName("site_code")] string? SiteCode,
    [property: JsonPropertyName("subject_code")] string? SubjectCode,
    [property: JsonPropertyName("din")] string? Din,
    [property: JsonPropertyName("batch_id")] string? BatchId);

/// <summary>Complete vein-to-vein CGT chain of custody dossier projection.</summary>
public sealed record CgtFullTraceabilityResponse(
    [property: JsonPropertyName("chain_of_custody")] CgtChainOfCustodyResponse? ChainOfCustody,
    [property: JsonPropertyName("milestones")] List<CgtMilestoneResponse> Milestones,
    [property: JsonPropertyName("bedside_verification")] CgtBedsideVerificationResponse? BedsideVerification,
    [property: JsonPropertyName("destruction_certificate")] CgtDestructionCertificateResponse? DestructionCertificate);

/// <summary>Cell and Gene Therapy vein-to-vein chain of custody service contract.</summary>
public interface IAllocateCgtService
{
    /// <summary>Initializes an apheresis collection and creates a vein-to-vein CGT chain of custody record.</summary>
    Task<CgtChainOfCustodyResponse> InitializeApheresisAsync(GxPCallerContext caller, CgtApheresisCreateRequest request, CancellationToken ct = default);
    /// <summary>Appends a chain of custody transit or cold-chain milestone.</summary>
    Task<CgtMilestoneResponse> RecordMilestoneAsync(GxPCallerContext caller, CgtMilestoneCreateRequest request, CancellationToken ct = default);
    /// <summary>Binds a manufacturing batch and release status to an existing CGT chain of custody.</summary>
    Task<CgtChainOfCustodyResponse> BindManufacturingBatchAsync(GxPCallerContext caller, CgtManufacturingBindRequest request, CancellationToken ct = default);
    /// <summary>Performs dual-witness bedside barcode and wristband verification.</summary>
    Task<CgtBedsideVerificationResponse> VerifyBedsideAsync(GxPCallerContext caller, CgtBedsideVerificationRequest request, CancellationToken ct = default);
    /// <summary>Executes CGT infusion after validating the bedside unlock token.</summary>
    Task<CgtChainOfCustodyResponse> ExecuteInfusionAsync(GxPCallerContext caller, CgtInfusionExecuteRequest request, CancellationToken ct = default);
    /// <summary>Logs returned CGT vial counts and residual volume reconciliation.</summary>
    Task<CgtVialReturnReconciliationResponse> LogVialReturnAsync(GxPCallerContext caller, CgtVialReturnReconciliationRequest request, CancellationToken ct = default);
    /// <summary>Generates a dual-witnessed cryptographic destruction certificate.</summary>
    Task<CgtDestructionCertificateResponse> GenerateDestructionCertificateAsync(GxPCallerContext caller, CgtDestructionCertificateCreateRequest request, CancellationToken ct = default);
    /// <summary>Verifies an HMAC-protected CGT barcode payload and optional expected subject, DIN, or batch.</summary>
    CgtBarcodeVerifyResponse VerifyBarcode(CgtBarcodeVerifyRequest request);
    /// <summary>Retrieves the complete vein-to-vein traceability dossier for a participant.</summary>
    Task<CgtFullTraceabilityResponse> GetFullTraceabilityAsync(GxPCallerContext caller, string studyCode, string subjectCode, CancellationToken ct = default);
    /// <summary>Lists sealed CGT destruction certificates for a study.</summary>
    Task<IReadOnlyList<CgtDestructionCertificateResponse>> ListDestructionCertificatesAsync(GxPCallerContext caller, string studyCode, CancellationToken ct = default);
    /// <summary>Lists CGT vial return reconciliation records for a study.</summary>
    Task<IReadOnlyList<CgtVialReturnReconciliationResponse>> ListVialReconciliationsAsync(GxPCallerContext caller, string studyCode, CancellationToken ct = default);
    /// <summary>Resolves the study and site scope for a CGT chain of custody record.</summary>
    Task<(string StudyCode, string SiteCode)?> GetChainOfCustodyScopeAsync(GxPCallerContext caller, Guid chainOfCustodyId, CancellationToken ct = default);
    /// <summary>Resolves the study, site, and subject lock scope for a CGT chain of custody record.</summary>
    Task<(string StudyCode, string SiteCode, string SubjectCode)?> GetChainOfCustodyLockScopeAsync(GxPCallerContext caller, Guid chainOfCustodyId, CancellationToken ct = default);
    /// <summary>Resolves the study and site scope for a participant's CGT chain of custody record.</summary>
    Task<(string StudyCode, string SiteCode)?> GetSubjectChainOfCustodyScopeAsync(GxPCallerContext caller, string studyCode, string subjectCode, CancellationToken ct = default);
}
