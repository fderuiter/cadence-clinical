using System;
using System.Text.Json.Serialization;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Contracts;

/// <summary>
/// Governed emergency unblinding request requiring explicit <c>allocate.unblind.emergency</c> authority,
/// single-use <c>X-Sig-Token</c> attestation, clinical justification, and 21 CFR Part 11 reason for change.
/// </summary>
/// <param name="TenantKey">Tenant scope identifier.</param>
/// <param name="StudyCode">Clinical study code owning the target randomization allocation.</param>
/// <param name="AllocationId">Target governed randomization allocation identifier.</param>
/// <param name="SignerDisplayName">Printed name of the signing authorized clinician (overridden by verified X-Sig-Token on HTTP).</param>
/// <param name="ClinicalJustification">Mandatory clinical emergency justification for breaking the blind.</param>
/// <param name="StepUpVerificationToken">Single-use verified attestation token identifier.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
/// <param name="PolicyVersion">Study unblinding policy version governing this disclosure.</param>
public sealed record EmergencyUnblindingRequest(
    [property: JsonPropertyName("tenant_key")] ClinicalTenantId TenantKey,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("allocation_id")] Guid AllocationId,
    [property: JsonPropertyName("signer_display_name")] string SignerDisplayName,
    [property: JsonPropertyName("clinical_justification")] string ClinicalJustification,
    [property: JsonPropertyName("step_up_verification_token")] string StepUpVerificationToken,
    [property: JsonPropertyName("reason_for_change")] string ReasonForChange,
    [property: JsonPropertyName("policy_version")] string PolicyVersion = "v1");

/// <summary>
/// Audited receipt returned exclusively for authorized emergency unblinding under <c>allocate.unblind.emergency</c>,
/// after immutable disclosure evidence and durable 60-second opaque safety notifications have committed.
/// </summary>
/// <param name="UnblindingEventId">Unique UUIDv7 unblinding event identifier.</param>
/// <param name="AllocationId">Target governed randomization allocation identifier.</param>
/// <param name="StudyCode">Clinical study code.</param>
/// <param name="SubjectCode">Pseudonymous participant subject code.</param>
/// <param name="TreatmentArm">Disclosed treatment arm identifier.</param>
/// <param name="KitNumber">Dispensed kit number when applicable.</param>
/// <param name="SignatureReceiptId">21 CFR Part 11 electronic signature receipt identifier.</param>
/// <param name="SignatureHash">Cryptographic signature binding hash.</param>
/// <param name="AuditBlockHash">Merkle audit block hash for the unblinding event.</param>
/// <param name="UnblindedAtUtc">UTC timestamp when emergency unblinding committed.</param>
public sealed record EmergencyUnblindingReceipt(
    [property: JsonPropertyName("unblinding_event_id")] Guid UnblindingEventId,
    [property: JsonPropertyName("allocation_id")] Guid AllocationId,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("treatment_arm")] string TreatmentArm,
    [property: JsonPropertyName("kit_number")] string? KitNumber,
    [property: JsonPropertyName("signature_receipt_id")] string SignatureReceiptId,
    [property: JsonPropertyName("signature_hash")] string SignatureHash,
    [property: JsonPropertyName("audit_block_hash")] string AuditBlockHash,
    [property: JsonPropertyName("unblinded_at_utc")] DateTimeOffset UnblindedAtUtc);

/// <summary>
/// Restricted oversight evidence record for an emergency unblinding event, readable only after
/// re-evaluating current study and oversight authority. Exposes zero treatment arm details.
/// </summary>
public sealed record RestrictedUnblindingEvidence(
    [property: JsonPropertyName("unblinding_event_id")] Guid UnblindingEventId,
    [property: JsonPropertyName("allocation_id")] Guid AllocationId,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("actor_id")] string ActorId,
    [property: JsonPropertyName("signer_display_name")] string SignerDisplayName,
    [property: JsonPropertyName("clinical_justification")] string ClinicalJustification,
    [property: JsonPropertyName("policy_version")] string PolicyVersion,
    [property: JsonPropertyName("signature_receipt_id")] string SignatureReceiptId,
    [property: JsonPropertyName("signature_hash")] string SignatureHash,
    [property: JsonPropertyName("audit_block_hash")] string AuditBlockHash,
    [property: JsonPropertyName("notification_status")] string NotificationStatus,
    [property: JsonPropertyName("notification_due_by_utc")] DateTimeOffset? NotificationDueByUtc,
    [property: JsonPropertyName("unblinded_at_utc")] DateTimeOffset UnblindedAtUtc);
