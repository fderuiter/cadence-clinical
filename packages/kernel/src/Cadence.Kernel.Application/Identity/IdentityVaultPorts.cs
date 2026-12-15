using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Identity;
using Cadence.Kernel.Modules;

namespace Cadence.Kernel.Application.Identity;

/// <summary>
/// A write to the IdentityVault that a command stages with <see cref="IdentityVaultStaging.StageVaultWrite"/>.
/// Kernel persistence applies it in the command's own transaction (K-TX-2), after the kernel rows and before the
/// commit, so the vault never drifts from the audited command (ADR-2253 driver 4).
/// </summary>
public interface IIdentityVaultWrite;

/// <summary>
/// The kernel unit of work's IdentityVault staging (ADR-2458). Only kernel persistence implements it, so a module's
/// unit of work cannot stage vault writes (ADR-2600).
/// </summary>
public interface IIdentityVaultStaging
{
    /// <summary>
    /// Stages a write to the IdentityVault, applied in this command's transaction after the kernel rows and before the
    /// commit (ADR-2458). Only the IdentityVault handlers stage vault writes.
    /// </summary>
    void StageVaultWrite(IIdentityVaultWrite write);
}

/// <summary>Lets an IdentityVault handler stage a vault write through its command's unit of work.</summary>
public static class IdentityVaultStaging
{
    /// <summary>Stages <paramref name="write"/> on the kernel unit of work (ADR-2458).</summary>
    /// <exception cref="InvalidOperationException">The unit of work is not the kernel's.</exception>
    public static void StageVaultWrite(this IKernelUnitOfWork work, IIdentityVaultWrite write)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (work is not IIdentityVaultStaging staging)
        {
            throw new InvalidOperationException("Only the kernel's unit of work stages IdentityVault writes (ADR-2458).");
        }

        staging.StageVaultWrite(write);
    }
}

/// <summary>Stores or replaces the sealed details of a subject in a layer.</summary>
public sealed record PutIdentityRecord(IdentityLayer Layer, Guid SubjectId, SealedIdentity Sealed) : IIdentityVaultWrite;

/// <summary>Crypto-shreds a subject's record in a layer: its data key and ciphertext are deleted.</summary>
public sealed record ShredIdentityRecord(IdentityLayer Layer, Guid SubjectId) : IIdentityVaultWrite;

/// <summary>Links a participant to a person (K-IDN-2).</summary>
public sealed record PutParticipantLink(ParticipantId ParticipantId, PersonId PersonId) : IIdentityVaultWrite;

/// <summary>Sealed patient identifier value with its HMAC-SHA256 blind index.</summary>
public sealed record SealedPatientIdentifier(
    string KeyId,
    byte[] WrappedDataKey,
    byte[] Ciphertext,
    byte[] ValueBlindIndex);

/// <summary>Stores a sealed, blind-indexed patient identifier in <c>identity_vault.patient_identifiers</c>.</summary>
public sealed record PutPatientIdentifier(
    Guid IdentifierId,
    ParticipantId ParticipantId,
    Guid IdentifierTypeId,
    Guid? LocationId,
    string UniquenessScope,
    SealedPatientIdentifier Sealed,
    bool IsPreferred) : IIdentityVaultWrite;

/// <summary>Stores HMAC-SHA256 blind-index tokens for one name version in <c>identity_vault.patient_name_tokens</c>.</summary>
public sealed record PutPatientNameTokens(
    ParticipantId ParticipantId,
    int NameVersion,
    IReadOnlyList<byte[]> TokenBlindIndexes) : IIdentityVaultWrite;

/// <summary>Updates the single active preferred identifier for a participant.</summary>
public sealed record SetPreferredPatientIdentifierWrite(
    ParticipantId ParticipantId,
    Guid IdentifierId) : IIdentityVaultWrite;

/// <summary>Voids an active patient identifier with a mandatory reason.</summary>
public sealed record WithdrawPatientIdentifierWrite(
    Guid IdentifierId,
    string Reason,
    string VoidedBy,
    DateTimeOffset VoidedAt) : IIdentityVaultWrite;

/// <summary>Upserts patient stewardship status (active or superseded/voided) in <c>identity_vault.patient_stewardship_state</c>.</summary>
public sealed record PutPatientStewardshipState(
    ParticipantId ParticipantId,
    bool IsVoided,
    ParticipantId? SupersededByParticipantId,
    string? VoidReason,
    DateTimeOffset? VoidedAt) : IIdentityVaultWrite;

/// <summary>Upserts a GDPR/HIPAA personal-field inventory entry in <c>identity_vault.personal_field_inventory</c>.</summary>
public sealed record PutPersonalFieldInventoryWrite(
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
    string RecordedBy,
    DateTimeOffset RecordedAtUtc) : IIdentityVaultWrite;

/// <summary>Inserts a new DSAR privacy disposition record in <c>identity_vault.privacy_dispositions</c> (insert-only; rejects duplicate ids).</summary>
public sealed record InsertPrivacyDispositionWrite(
    Guid DispositionId,
    string RequestType,
    string SubjectKind,
    Guid SubjectId,
    string JurisdictionalFramework,
    string LegalHoldStatus,
    string Status,
    string RequestedBy,
    DateTimeOffset RequestedAtUtc) : IIdentityVaultWrite;

/// <summary>Transitions an open DSAR privacy disposition to a terminal state in <c>identity_vault.privacy_dispositions</c> (guarded update).</summary>
public sealed record CompletePrivacyDispositionWrite(
    Guid DispositionId,
    string LegalHoldStatus,
    string Status,
    string CompletedBy,
    DateTimeOffset CompletedAtUtc,
    string VerificationDigest,
    string LinkedAuditEventId,
    string? OutcomeNotes,
    string FulfillmentMode) : IIdentityVaultWrite;

/// <summary>Metadata row returned from <c>identity_vault.patient_identifiers</c>.</summary>
public sealed record StoredPatientIdentifier(
    Guid IdentifierId,
    ParticipantId ParticipantId,
    Guid IdentifierTypeId,
    Guid? LocationId,
    string UniquenessScope,
    string? KeyId,
    byte[]? WrappedDataKey,
    byte[]? Ciphertext,
    bool IsPreferred,
    bool IsVoided,
    string? VoidReason,
    string? VoidedBy,
    DateTimeOffset? VoidedAt,
    DateTimeOffset RecordedAt,
    DateTimeOffset? ErasedAt);

/// <summary>Stewardship status row returned from <c>identity_vault.patient_stewardship_state</c>.</summary>
public sealed record StoredPatientStewardshipState(
    ParticipantId ParticipantId,
    bool IsVoided,
    ParticipantId? SupersededByParticipantId,
    string? VoidReason,
    DateTimeOffset? VoidedAt);

/// <summary>
/// Read port for configurable identifier types, vault-backed patient identifiers, and deduplicated candidate search
/// (<c>WORK-FEAT-739..743</c>). Zero cross-schema SQL joins: kernel tables and vault functions are queried separately.
/// </summary>
public interface IPatientIdentityReadStore
{
    Task<IReadOnlyList<IdentifierTypePolicyView>> ListIdentifierTypesAsync(TenantId tenant, CancellationToken cancellationToken);

    Task<IdentifierTypePolicyView?> FindIdentifierTypeByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken);

    Task<IReadOnlyList<StoredPatientIdentifier>> ListIdentifiersForPatientAsync(
        TenantId tenant,
        ParticipantId participantId,
        CancellationToken cancellationToken);

    Task<StoredPatientIdentifier?> FindIdentifierAsync(TenantId tenant, Guid identifierId, CancellationToken cancellationToken);

    Task<ParticipantId?> FindActiveDuplicateIdentifierAsync(
        TenantId tenant,
        Guid identifierTypeId,
        IdentifierUniquenessScope scope,
        Guid? locationId,
        byte[] valueBlindIndex,
        CancellationToken cancellationToken);

    Task<StoredPatientStewardshipState?> GetStewardshipStateAsync(
        TenantId tenant,
        ParticipantId participantId,
        CancellationToken cancellationToken);

    Task<ParticipantId> ResolveCanonicalParticipantAsync(
        TenantId tenant,
        ParticipantId participantId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ParticipantId>> SearchActivePatientsAsync(
        TenantId tenant,
        IReadOnlyList<byte[]> nameTokenHashes,
        IReadOnlyList<byte[]> identifierHashes,
        Guid? identifierTypeId,
        Guid? locationId,
        int limit,
        CancellationToken cancellationToken);
}

/// <summary>A vault record as stored: the sealed details, or null once erased.</summary>
public sealed record StoredIdentity(SealedIdentity? Sealed, DateTimeOffset RecordedAt, DateTimeOffset? ErasedAt)
{
    public bool IsErased => ErasedAt is not null;
}

/// <summary>
/// Reads the IdentityVault for one tenant. Implemented by kernel persistence through the vault's functions, the only
/// access the application role has to the vault schema. Only the vault's handlers and <see cref="IIdentityVault"/>
/// use it; the details stay sealed until <see cref="IdentitySealer.Unseal"/>.
/// </summary>
public interface IIdentityVaultStore
{
    /// <summary>The subject's record in the layer, or null when none was ever recorded.</summary>
    Task<StoredIdentity?> FindAsync(TenantId tenant, IdentityLayer layer, Guid subjectId, CancellationToken cancellationToken);

    /// <summary>The person a participant is linked to, or null.</summary>
    Task<PersonId?> LinkedPersonAsync(TenantId tenant, ParticipantId participant, CancellationToken cancellationToken);

    /// <summary>Every participant linked to the person, in id order.</summary>
    Task<IReadOnlyList<ParticipantId>> LinkedParticipantsAsync(TenantId tenant, PersonId person, CancellationToken cancellationToken);
}
