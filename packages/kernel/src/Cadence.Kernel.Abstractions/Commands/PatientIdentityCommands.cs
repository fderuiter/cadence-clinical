using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

using Cadence.Kernel.Authorization;
using Cadence.Kernel.Events;
using Cadence.Kernel.Identity;

namespace Cadence.Kernel.Commands;

/// <summary>
/// Configures or updates a tenant-scoped non-PII identifier type policy (<c>WORK-FEAT-740</c>, <c>WORK-FEAT-741</c>).
/// </summary>
[KernelCapability(PatientIdentityCapabilities.ConfigureIdentifierType, VerbClass.Execute)]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists))]
[RaisesKernelErrors(
    typeof(PatientIdentityErrors),
    nameof(PatientIdentityErrors.IdentifierTypeCodeRequired),
    nameof(PatientIdentityErrors.IdentifierTypeNameRequired),
    nameof(PatientIdentityErrors.IdentifierTypeRegexInvalid),
    nameof(PatientIdentityErrors.IdentifierTypeMinSearchLengthInvalid))]
public sealed record ConfigureIdentifierType(
    TenantId TenantId,
    Guid IdentifierTypeId,
    string Code,
    string DisplayName,
    string? RegexPattern,
    CheckDigitAlgorithm CheckDigitAlgorithm,
    IdentifierUniquenessScope UniquenessScope,
    int MinSearchLength,
    bool IsRequiredForRegistration,
    bool IsActive,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<IdentifierTypePolicyView>;

/// <summary>
/// Atomically registers a general patient with a pseudonymous <see cref="ParticipantId"/>, sealed demographics in
/// <c>identity_vault.identity_records</c>, and one or more validated, blind-indexed identifiers (<c>WORK-FEAT-739..742</c>).
/// Direct demographics and identifier values are excluded from serialization so zero PII enters audit/idempotency tables.
/// </summary>
[KernelCapability(PatientIdentityCapabilities.RegisterPatient, VerbClass.Execute)]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists))]
[RaisesKernelErrors(
    typeof(IdentityVaultErrors),
    nameof(IdentityVaultErrors.DetailsRequired),
    nameof(IdentityVaultErrors.DetailsInvalid),
    nameof(IdentityVaultErrors.ResidencyMismatch))]
[RaisesKernelErrors(
    typeof(PatientIdentityErrors),
    nameof(PatientIdentityErrors.IdentifierRequired),
    nameof(PatientIdentityErrors.IdentifierTypeUnknown),
    nameof(PatientIdentityErrors.IdentifierValueInvalid),
    nameof(PatientIdentityErrors.LocationRequiredForScopedIdentifier),
    nameof(PatientIdentityErrors.DuplicateIdentifier),
    nameof(PatientIdentityErrors.MultiplePreferredIdentifiers))]
public sealed record RegisterPatient(
    TenantId TenantId,
    ParticipantId ParticipantId,
    [property: JsonIgnore] IdentityDetails Demographics,
    [property: JsonIgnore] IReadOnlyList<PatientIdentifierInput> Identifiers,
    string IdempotencyKey,
    string ReasonForChange,
    [property: JsonIgnore] IReadOnlyList<IdentityDetails>? AdditionalNames = null) : ICommand<RegisteredPatientIdentity>;

/// <summary>Designates an active identifier as the patient's single preferred identifier (<c>WORK-FEAT-742</c>).</summary>
[KernelCapability(PatientIdentityCapabilities.ManageIdentifier, VerbClass.Execute, Resource = nameof(ParticipantId))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
[RaisesKernelErrors(
    typeof(PatientIdentityErrors),
    nameof(PatientIdentityErrors.PatientNotFound),
    nameof(PatientIdentityErrors.IdentifierNotFound))]
public sealed record SetPreferredPatientIdentifier(
    TenantId TenantId,
    ParticipantId ParticipantId,
    Guid IdentifierId,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<RegisteredPatientIdentifier>;

/// <summary>Withdraws (voids) an active patient identifier with a mandatory reason (<c>WORK-FEAT-744</c>).</summary>
[KernelCapability(PatientIdentityCapabilities.WithdrawIdentifier, VerbClass.Execute, Resource = nameof(ParticipantId))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
[RaisesKernelErrors(
    typeof(PatientIdentityErrors),
    nameof(PatientIdentityErrors.WithdrawalReasonRequired),
    nameof(PatientIdentityErrors.IdentifierNotFound))]
public sealed record WithdrawPatientIdentifier(
    TenantId TenantId,
    ParticipantId ParticipantId,
    Guid IdentifierId,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<RegisteredPatientIdentifier>;

/// <summary>Consolidates a duplicate patient identity into a survivor identity (<c>WORK-FEAT-745</c>).</summary>
[KernelCapability(PatientIdentityCapabilities.ConsolidatePatients, VerbClass.Approve, Resource = nameof(SurvivorParticipantId))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
[RaisesKernelErrors(
    typeof(PatientIdentityErrors),
    nameof(PatientIdentityErrors.SelfConsolidationForbidden),
    nameof(PatientIdentityErrors.WithdrawalReasonRequired),
    nameof(PatientIdentityErrors.PatientNotFound),
    nameof(PatientIdentityErrors.DuplicateAlreadyVoided),
    nameof(PatientIdentityErrors.SurvivorNotActive),
    nameof(PatientIdentityErrors.ConsolidationCycleForbidden))]
public sealed record ConsolidateDuplicatePatients(
    TenantId TenantId,
    ParticipantId SurvivorParticipantId,
    ParticipantId DuplicateParticipantId,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<PatientConsolidationResult>;

/// <summary>
/// Audits the explicit single-participant disclosure of a patient's direct name and active identifiers
/// (<c>WORK-AMB-716</c>, 21 CFR Part 11). Writes an immutable audit record in the command transaction
/// before the caller unseals vault ciphertext.
/// </summary>
[KernelCapability(PatientIdentityCapabilities.RevealPersonName, VerbClass.Execute, Resource = nameof(ParticipantId))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
[RaisesKernelErrors(
    typeof(IdentityErrors),
    nameof(IdentityErrors.TenantUnknown))]
[RaisesKernelErrors(
    typeof(PatientIdentityErrors),
    nameof(PatientIdentityErrors.PatientNotFound))]
[RaisesKernelErrors(
    typeof(IdentityVaultErrors),
    nameof(IdentityVaultErrors.ResidencyMismatch),
    nameof(IdentityVaultErrors.NotRecorded),
    nameof(IdentityVaultErrors.Erased))]
public sealed record RevealPatientIdentity(
    TenantId TenantId,
    ParticipantId ParticipantId,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<IdentityRevealReceipt>;

/// <summary>Pseudonymous domain event emitted when a tenant identifier type policy is configured.</summary>
[KernelEvent("IdentifierTypeConfigured", 1)]
public sealed record IdentifierTypeConfigured(TenantId TenantId, Guid IdentifierTypeId, string Code);

/// <summary>Pseudonymous domain event emitted when a patient is registered (zero PII).</summary>
[KernelEvent("PatientRegistered", 1)]
public sealed record PatientRegistered(TenantId TenantId, ParticipantId ParticipantId, int ActiveIdentifierCount);

/// <summary>Pseudonymous domain event emitted when a patient's preferred identifier changes.</summary>
[KernelEvent("PreferredPatientIdentifierUpdated", 1)]
public sealed record PreferredPatientIdentifierUpdated(TenantId TenantId, ParticipantId ParticipantId, Guid IdentifierId);

/// <summary>Pseudonymous domain event emitted when a patient identifier is withdrawn.</summary>
[KernelEvent("PatientIdentifierWithdrawn", 1)]
public sealed record PatientIdentifierWithdrawn(TenantId TenantId, ParticipantId ParticipantId, Guid IdentifierId);

/// <summary>Pseudonymous domain event emitted when a duplicate patient is consolidated into a survivor.</summary>
[KernelEvent("DuplicatePatientsConsolidated", 1)]
public sealed record DuplicatePatientsConsolidated(
    TenantId TenantId,
    ParticipantId SurvivorParticipantId,
    ParticipantId DuplicateParticipantId,
    int MovedLinkCount);

/// <summary>Pseudonymous domain event emitted when a patient's direct identity is explicitly revealed.</summary>
[KernelEvent("PatientIdentityRevealed", 1)]
public sealed record PatientIdentityRevealed(TenantId TenantId, ParticipantId ParticipantId);
