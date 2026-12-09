using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Contracts;

/// <summary>
/// Governed emergency unblinding request requiring explicit <c>allocate.unblind.emergency</c> authority,
/// single-use Part 11 attestation, mandatory clinical justification, and applicable approvals.
/// </summary>
public sealed record EmergencyUnblindingRequest(
    [property: JsonPropertyName("tenant_key")] ClinicalTenantId TenantKey,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("allocation_id")] Guid AllocationId,
    [property: JsonPropertyName("signer_display_name")] string SignerDisplayName,
    [property: JsonPropertyName("clinical_justification")] string ClinicalJustification,
    [property: JsonPropertyName("step_up_verification_token")] string StepUpVerificationToken,
    [property: JsonPropertyName("reason_for_change")] string ReasonForChange,
    [property: JsonPropertyName("approvals")] IReadOnlyList<string>? Approvals = null,
    [property: JsonPropertyName("policy_version")] string PolicyVersion = "v1",
    [property: JsonPropertyName("disclosure_window_minutes")] int DisclosureWindowMinutes = 15);

/// <summary>
/// Audited receipt returned exclusively for authorized emergency unblinding under <c>allocate.unblind.emergency</c>
/// after the immutable evidence record and 60-second opaque notification duty commit.
/// </summary>
public sealed record EmergencyUnblindingReceipt(
    [property: JsonPropertyName("unblinding_event_id")] Guid UnblindingEventId,
    [property: JsonPropertyName("allocation_id")] Guid AllocationId,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("treatment_arm_code")] string TreatmentArmCode,
    [property: JsonPropertyName("kit_number")] string? KitNumber,
    [property: JsonPropertyName("signature_receipt_id")] string SignatureReceiptId,
    [property: JsonPropertyName("signature_hash")] string SignatureHash,
    [property: JsonPropertyName("audit_block_hash")] string AuditBlockHash,
    [property: JsonPropertyName("unblinded_at_utc")] DateTimeOffset UnblindedAtUtc,
    [property: JsonPropertyName("disclosure_expires_at_utc")] DateTimeOffset DisclosureExpiresAtUtc);

/// <summary>
/// Restricted governance evidence projection returned to authorized safety/oversight recipients
/// after re-evaluating current study and oversight authority. Exposes zero plaintext treatment arm values.
/// </summary>
public sealed record RestrictedUnblindingEvidence(
    [property: JsonPropertyName("unblinding_event_id")] Guid UnblindingEventId,
    [property: JsonPropertyName("allocation_id")] Guid AllocationId,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("actor_id")] string ActorId,
    [property: JsonPropertyName("signer_display_name")] string SignerDisplayName,
    [property: JsonPropertyName("clinical_justification")] string ClinicalJustification,
    [property: JsonPropertyName("approvals")] IReadOnlyList<string> Approvals,
    [property: JsonPropertyName("policy_version")] string PolicyVersion,
    [property: JsonPropertyName("decision")] string Decision,
    [property: JsonPropertyName("signature_receipt_id")] string SignatureReceiptId,
    [property: JsonPropertyName("audit_block_hash")] string AuditBlockHash,
    [property: JsonPropertyName("opaque_notification_reference")] string? OpaqueNotificationReference,
    [property: JsonPropertyName("notification_status")] string? NotificationStatus,
    [property: JsonPropertyName("unblinded_at_utc")] DateTimeOffset UnblindedAtUtc,
    [property: JsonPropertyName("disclosure_expires_at_utc")] DateTimeOffset DisclosureExpiresAtUtc);
