using System;

using Cadence.Kernel.Authorization;
using Cadence.Kernel.Events;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Identity;

namespace Cadence.Kernel.Commands;

/// <summary>
/// Registers or updates a tenant-scoped GDPR/HIPAA personal-field inventory entry in
/// <c>identity_vault.personal_field_inventory</c> (<c>CORE-NFR-714</c>).
/// </summary>
[KernelCapability("privacy.inventory.manage", VerbClass.Execute)]
[RaisesKernelErrors(
    typeof(PrivacyGovernanceErrors),
    nameof(PrivacyGovernanceErrors.FieldInventoryInvalid))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
[BaselineKernelCommand]
public sealed record RegisterPersonalFieldInventory(
    TenantId TenantId,
    Guid EntryId,
    string FieldKey,
    string DataDomain,
    string ProcessingPurpose,
    string RegulatoryRegime,
    string? GdprLawfulBasis,
    string? HipaaAuthorizationRef,
    string RetentionPeriod,
    string RetentionTrigger,
    string RequiredAccessCapability,
    string DispositionMethod,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<PersonalFieldInventoryEntry>;

/// <summary>
/// Creates a tenant-scoped DSAR disposition workflow record in <c>identity_vault.privacy_dispositions</c> (<c>CORE-NFR-714</c>).
/// </summary>
[KernelCapability("privacy.disposition.manage", VerbClass.Execute)]
[RaisesKernelErrors(
    typeof(PrivacyGovernanceErrors),
    nameof(PrivacyGovernanceErrors.DispositionInvalid),
    nameof(PrivacyGovernanceErrors.DispositionAlreadyExists))]
[RaisesKernelErrors(
    typeof(IdentityVaultErrors),
    nameof(IdentityVaultErrors.SubjectUnknown))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
[BaselineKernelCommand]
public sealed record CreatePrivacyDisposition(
    TenantId TenantId,
    Guid DispositionId,
    DsarRequestType RequestType,
    DsarSubjectKind SubjectKind,
    Guid SubjectId,
    DsarJurisdictionalFramework JurisdictionalFramework,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<PrivacyDispositionRecord>;

/// <summary>
/// Transitions an open DSAR disposition to a terminal state (<c>Completed</c>, <c>RefusedLegalHold</c>, or
/// <c>RefusedJurisdiction</c>), evaluating <see cref="ILegalHoldGuard"/> fail-closed and recording an immutable
/// SHA-256 verification receipt (<c>CORE-NFR-714</c>).
/// </summary>
[KernelCapability("privacy.disposition.approve", VerbClass.Approve)]
[RaisesKernelErrors(
    typeof(PrivacyGovernanceErrors),
    nameof(PrivacyGovernanceErrors.DispositionNotFound),
    nameof(PrivacyGovernanceErrors.DispositionAlreadyTerminal),
    nameof(PrivacyGovernanceErrors.DispositionInvalid))]
[RaisesKernelErrors(
    typeof(IdentityErrors),
    nameof(IdentityErrors.TenantUnknown))]
[RaisesKernelErrors(
    typeof(IdentityVaultErrors),
    nameof(IdentityVaultErrors.SubjectUnknown),
    nameof(IdentityVaultErrors.NotRecorded),
    nameof(IdentityVaultErrors.Erased),
    nameof(IdentityVaultErrors.ResidencyMismatch))]
[RaisesKernelErrors(
    typeof(LegalHoldErrors),
    nameof(LegalHoldErrors.DispositionBlocked),
    nameof(LegalHoldErrors.HoldStateUnconfirmed))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
[BaselineKernelCommand]
public sealed record CompletePrivacyDisposition(
    TenantId TenantId,
    Guid DispositionId,
    DsarDispositionStatus OutcomeStatus,
    string? OutcomeNotes,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<PrivacyDispositionRecord>;

/// <summary>Pseudonymous domain event emitted when a personal-field inventory entry is registered or updated.</summary>
[KernelEvent("PersonalFieldInventoryRecorded", 1)]
public sealed record PersonalFieldInventoryRecorded(
    TenantId TenantId,
    Guid EntryId,
    string DataDomain,
    string FieldKey,
    string RegulatoryRegime);

/// <summary>Pseudonymous domain event emitted when a DSAR disposition workflow is created.</summary>
[KernelEvent("PrivacyDispositionCreated", 1)]
public sealed record PrivacyDispositionCreated(
    TenantId TenantId,
    Guid DispositionId,
    string RequestType,
    string SubjectKind,
    Guid SubjectId,
    string JurisdictionalFramework);

/// <summary>Pseudonymous domain event emitted when a DSAR disposition reaches a terminal state with a verified receipt.</summary>
[KernelEvent("PrivacyDispositionCompleted", 1)]
public sealed record PrivacyDispositionCompleted(
    TenantId TenantId,
    Guid DispositionId,
    string Status,
    string LegalHoldStatus,
    string VerificationDigest);
