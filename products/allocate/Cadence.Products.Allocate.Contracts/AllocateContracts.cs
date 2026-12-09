using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Contracts;

/// <summary>
/// Definition of a treatment arm registered inside a randomization scheme.
/// Internal to scheme registration; never returned on blinded randomization receipts.
/// </summary>
/// <param name="ArmCode">Unique arm code within the scheme (e.g. <c>ARM-A</c>).</param>
/// <param name="ArmLabel">Descriptive treatment arm label (e.g. <c>Active 100mg</c> or <c>Placebo</c>).</param>
/// <param name="AllocationRatio">Positive integer allocation ratio weight.</param>
public sealed record TreatmentArmDefinition(
    string ArmCode,
    string ArmLabel,
    int AllocationRatio);

/// <summary>
/// Request to register a study randomization scheme with block size and arm ratios.
/// </summary>
/// <param name="TenantKey">Tenant scope identifier.</param>
/// <param name="StudyKey">Clinical study identifier.</param>
/// <param name="SchemeCode">Unique scheme code within the study.</param>
/// <param name="BlockSize">Positive randomization block size.</param>
/// <param name="Arms">Ordered treatment arm definitions.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record RandomizationSchemeRegistration(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string SchemeCode,
    int BlockSize,
    IReadOnlyList<TreatmentArmDefinition> Arms,
    string ReasonForChange);

/// <summary>
/// Blinded-safe summary of a registered randomization scheme.
/// Exposes structural metadata only and never discloses treatment arm identities.
/// </summary>
/// <param name="SchemeId">Unique UUIDv7 scheme identifier.</param>
/// <param name="TenantKey">Tenant scope identifier.</param>
/// <param name="StudyKey">Clinical study identifier.</param>
/// <param name="SchemeCode">Registered scheme code.</param>
/// <param name="BlockSize">Configured block size.</param>
/// <param name="ArmCount">Number of configured treatment arms.</param>
/// <param name="AuditBlockHash">Merkle audit block hash for scheme registration.</param>
/// <param name="RegisteredAtUtc">UTC timestamp when the scheme was registered.</param>
public sealed record RandomizationSchemeSummary(
    Guid SchemeId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string SchemeCode,
    int BlockSize,
    int ArmCount,
    string AuditBlockHash,
    DateTimeOffset RegisteredAtUtc);

/// <summary>
/// Request to assign a participant to a blinded randomization slot and supply kit reference.
/// </summary>
/// <param name="TenantKey">Tenant scope identifier.</param>
/// <param name="StudyKey">Clinical study identifier.</param>
/// <param name="SchemeId">Registered randomization scheme identifier.</param>
/// <param name="ParticipantKey">Pseudonymous participant identifier.</param>
/// <param name="StratumKey">Stratification key for block assignment.</param>
/// <param name="KitReference">Blinded clinical supply kit reference.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record RandomizationAssignmentRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid SchemeId,
    ClinicalParticipantId ParticipantKey,
    string StratumKey,
    string KitReference,
    string ReasonForChange);

/// <summary>
/// Blinded-safe receipt returned after participant randomization.
/// Contains opaque identifiers only and zero treatment arm or drug disclosure fields.
/// </summary>
/// <param name="AllocationId">Opaque UUIDv7 allocation identifier.</param>
/// <param name="KitReference">Blinded clinical supply kit reference.</param>
/// <param name="StratumKey">Stratification key used for allocation.</param>
/// <param name="SequenceNumber">Monotonic sequence number within the scheme.</param>
/// <param name="AuditBlockHash">Merkle audit block hash for the allocation event.</param>
/// <param name="AllocatedAtUtc">UTC timestamp when randomization occurred.</param>
public sealed record RandomizationReceipt(
    Guid AllocationId,
    string KitReference,
    string StratumKey,
    int SequenceNumber,
    string AuditBlockHash,
    DateTimeOffset AllocatedAtUtc);

/// <summary>
/// Blinded-safe projection of a participant randomization allocation for general staff read paths.
/// Exposes zero treatment arm or drug disclosure fields.
/// </summary>
/// <param name="AllocationId">Opaque UUIDv7 allocation identifier.</param>
/// <param name="TenantKey">Tenant scope identifier.</param>
/// <param name="StudyKey">Clinical study identifier.</param>
/// <param name="ParticipantKey">Pseudonymous participant identifier.</param>
/// <param name="KitReference">Blinded clinical supply kit reference.</param>
/// <param name="StratumKey">Stratification key used for allocation.</param>
/// <param name="SequenceNumber">Monotonic sequence number within the scheme.</param>
/// <param name="AuditBlockHash">Merkle audit block hash for the allocation event.</param>
/// <param name="AllocatedAtUtc">UTC timestamp when randomization occurred.</param>
public sealed record BlindedAllocationSummary(
    Guid AllocationId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalParticipantId ParticipantKey,
    string KitReference,
    string StratumKey,
    int SequenceNumber,
    string AuditBlockHash,
    DateTimeOffset AllocatedAtUtc);

/// <summary>
/// Request to register receipt of a clinical supply kit at a site.
/// </summary>
/// <param name="TenantKey">Tenant scope identifier.</param>
/// <param name="StudyKey">Clinical study identifier.</param>
/// <param name="SiteKey">Receiving clinical site identifier.</param>
/// <param name="KitReference">Blinded kit identifier or barcode.</param>
/// <param name="LotNumber">Manufacturing lot number.</param>
/// <param name="ExpiresAtUtc">UTC expiration timestamp of the kit.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record SupplyKitReceiptRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string KitReference,
    string LotNumber,
    DateTimeOffset ExpiresAtUtc,
    string ReasonForChange);

/// <summary>
/// Request to dispense an available clinical supply kit to a participant.
/// </summary>
/// <param name="TenantKey">Tenant scope identifier.</param>
/// <param name="StudyKey">Clinical study identifier.</param>
/// <param name="KitId">Supply kit identifier.</param>
/// <param name="ParticipantKey">Pseudonymous participant identifier receiving the kit.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record SupplyKitDispenseRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid KitId,
    ClinicalParticipantId ParticipantKey,
    string ReasonForChange);

/// <summary>
/// Blinded-safe custody summary for a clinical supply kit.
/// </summary>
/// <param name="KitId">Unique UUIDv7 supply kit identifier.</param>
/// <param name="TenantKey">Tenant scope identifier.</param>
/// <param name="StudyKey">Clinical study identifier.</param>
/// <param name="SiteKey">Clinical site identifier holding custody.</param>
/// <param name="KitReference">Blinded kit reference.</param>
/// <param name="LotNumber">Manufacturing lot number.</param>
/// <param name="Status">Current custody status (<c>Received</c>, <c>Dispensed</c>, or <c>Reconciled</c>).</param>
/// <param name="DispensedToParticipantKey">Participant identifier when dispensed; otherwise null.</param>
/// <param name="ExpiresAtUtc">UTC expiration timestamp.</param>
/// <param name="AuditBlockHash">Latest Merkle audit block hash for this kit.</param>
/// <param name="UpdatedAtUtc">UTC timestamp of the latest custody transition.</param>
public sealed record SupplyKitCustodySummary(
    Guid KitId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string KitReference,
    string LotNumber,
    string Status,
    ClinicalParticipantId? DispensedToParticipantKey,
    DateTimeOffset ExpiresAtUtc,
    string AuditBlockHash,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// Governed emergency unblinding request requiring explicit <c>allocate.unblind.emergency</c> authority,
/// step-up verification, clinical justification, and 21 CFR Part 11 e-signature attestation.
/// </summary>
/// <param name="TenantKey">Tenant scope identifier.</param>
/// <param name="StudyKey">Clinical study identifier.</param>
/// <param name="AllocationId">Target randomization allocation identifier.</param>
/// <param name="SignerDisplayName">Printed name of the signing authorized clinician.</param>
/// <param name="ClinicalJustification">Clinical emergency justification for breaking the blind.</param>
/// <param name="StepUpVerificationToken">Non-empty step-up MFA verification token.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record EmergencyUnblindingRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid AllocationId,
    string SignerDisplayName,
    string ClinicalJustification,
    string StepUpVerificationToken,
    string ReasonForChange);

/// <summary>
/// Audited receipt returned exclusively for authorized emergency unblinding under <c>allocate.unblind.emergency</c>.
/// </summary>
/// <param name="UnblindingEventId">Unique UUIDv7 unblinding event identifier.</param>
/// <param name="AllocationId">Target randomization allocation identifier.</param>
/// <param name="ParticipantKey">Pseudonymous participant identifier.</param>
/// <param name="TreatmentArmCode">Disclosed treatment arm code.</param>
/// <param name="TreatmentArmLabel">Disclosed treatment arm label.</param>
/// <param name="SignatureReceiptId">21 CFR Part 11 electronic signature receipt identifier.</param>
/// <param name="SignatureHash">Cryptographic signature binding hash.</param>
/// <param name="AuditBlockHash">Merkle audit block hash for the unblinding event.</param>
/// <param name="UnblindedAtUtc">UTC timestamp when emergency unblinding occurred.</param>
public sealed record EmergencyUnblindingReceipt(
    Guid UnblindingEventId,
    Guid AllocationId,
    ClinicalParticipantId ParticipantKey,
    string TreatmentArmCode,
    string TreatmentArmLabel,
    string SignatureReceiptId,
    string SignatureHash,
    string AuditBlockHash,
    DateTimeOffset UnblindedAtUtc);

/// <summary>
/// Restricted oversight evidence summary returned when an authorized safety or oversight recipient
/// inspects an emergency unblinding event via its opaque notification reference.
/// Exposes zero treatment arm disclosure fields.
/// </summary>
/// <param name="UnblindingEventId">Unique UUIDv7 unblinding event identifier.</param>
/// <param name="TenantKey">Tenant scope identifier.</param>
/// <param name="StudyKey">Clinical study identifier.</param>
/// <param name="AllocationId">Target randomization allocation identifier.</param>
/// <param name="ParticipantKey">Pseudonymous participant identifier.</param>
/// <param name="SignerDisplayName">Verified clinician display name from the consumed Part 11 signature.</param>
/// <param name="ClinicalJustification">Clinical emergency justification recorded at unblinding.</param>
/// <param name="SignatureReceiptId">21 CFR Part 11 electronic signature receipt identifier.</param>
/// <param name="SignatureHash">Cryptographic signature binding hash.</param>
/// <param name="AuditBlockHash">Merkle audit block hash for the unblinding event.</param>
/// <param name="UnblindedAtUtc">UTC timestamp when emergency unblinding occurred.</param>
public sealed record RestrictedUnblindingEvidenceSummary(
    Guid UnblindingEventId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid AllocationId,
    ClinicalParticipantId ParticipantKey,
    string SignerDisplayName,
    string ClinicalJustification,
    string SignatureReceiptId,
    string SignatureHash,
    string AuditBlockHash,
    DateTimeOffset UnblindedAtUtc);
