using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Identity;

/// <summary>Canonical data domains tracked in <c>identity_vault.personal_field_inventory</c> (<c>CORE-NFR-714</c>).</summary>
public static class PrivacyDataDomains
{
    /// <summary>Kernel person direct identifiers layer.</summary>
    public const string KernelPerson = "kernel.person";

    /// <summary>Kernel site-local participant identifiers layer.</summary>
    public const string KernelSiteLocal = "kernel.site_local";

    /// <summary>Kernel configurable patient identifiers layer.</summary>
    public const string KernelPatientIdentifier = "kernel.patient_identifier";

    /// <summary>Beacon encrypted subject demographics layer.</summary>
    public const string BeaconSubjectDemographics = "beacon.subject_demographics";

    /// <summary>Every valid canonical data domain value.</summary>
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        KernelPerson,
        KernelSiteLocal,
        KernelPatientIdentifier,
        BeaconSubjectDemographics,
    };
}

/// <summary>Applicable regulatory regimes for personal-field inventory entries (<c>CORE-NFR-714</c>).</summary>
public static class PrivacyRegulatoryRegimes
{
    /// <summary>EU/UK GDPR.</summary>
    public const string Gdpr = "GDPR";

    /// <summary>US HIPAA Privacy Rule.</summary>
    public const string Hipaa = "HIPAA";

    /// <summary>Both GDPR and HIPAA apply.</summary>
    public const string GdprAndHipaa = "GDPR_AND_HIPAA";

    /// <summary>Every valid regulatory regime value.</summary>
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Gdpr,
        Hipaa,
        GdprAndHipaa,
    };
}

/// <summary>Approved disposition methods for personal-field inventory entries (<c>CORE-NFR-714</c>).</summary>
public static class PrivacyDispositionMethods
{
    /// <summary>Cryptographic erasure of per-record data keys and ciphertext.</summary>
    public const string CryptoShred = "crypto_shred";

    /// <summary>Irreversible anonymization retaining statistical utility only.</summary>
    public const string Anonymize = "anonymize";

    /// <summary>Retention under statutory/regulatory obligation (e.g. 21 CFR 312.62 / EU CTR).</summary>
    public const string RetainUnderLegalObligation = "retain_under_legal_obligation";

    /// <summary>Every valid disposition method value.</summary>
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        CryptoShred,
        Anonymize,
        RetainUnderLegalObligation,
    };
}

/// <summary>DSAR request types supported by <c>identity_vault.privacy_dispositions</c>.</summary>
public enum DsarRequestType
{
    /// <summary>Right of access (GDPR Art. 15 / HIPAA 45 CFR 164.524).</summary>
    Access,

    /// <summary>Right to rectification / amendment (GDPR Art. 16 / HIPAA 45 CFR 164.526).</summary>
    Rectification,

    /// <summary>Right to restriction of processing (GDPR Art. 18 / HIPAA 45 CFR 164.522).</summary>
    Restriction,

    /// <summary>Right to data portability (GDPR Art. 20).</summary>
    Portability,

    /// <summary>Right to erasure / crypto-shredding (GDPR Art. 17).</summary>
    Erasure,
}

/// <summary>Subject reference kind for a DSAR disposition.</summary>
public enum DsarSubjectKind
{
    /// <summary>A person identified by <see cref="PersonId"/>.</summary>
    Person,

    /// <summary>A study participant identified by <see cref="ParticipantId"/>.</summary>
    Participant,
}

/// <summary>Jurisdictional framework governing a DSAR disposition.</summary>
public enum DsarJurisdictionalFramework
{
    /// <summary>EU/UK GDPR.</summary>
    GDPR,

    /// <summary>US HIPAA Privacy Rule.</summary>
    HIPAA,
}

/// <summary>Legal-hold evaluation status recorded on a DSAR disposition.</summary>
public enum DsarLegalHoldStatus
{
    /// <summary>Legal-hold check has not yet been evaluated.</summary>
    Pending,

    /// <summary>Legal-hold guard confirmed no active holds apply.</summary>
    Clear,

    /// <summary>Legal-hold guard blocked disposition due to an active hold.</summary>
    BlockedActive,

    /// <summary>Legal-hold guard could not confirm hold state (fail-closed).</summary>
    Unconfirmed,
}

/// <summary>Lifecycle state machine for a DSAR disposition.</summary>
public enum DsarDispositionStatus
{
    /// <summary>Initial requested state.</summary>
    Requested,

    /// <summary>Under privacy officer / DPO review.</summary>
    InReview,

    /// <summary>Fulfilled with a verified disposition receipt.</summary>
    Completed,

    /// <summary>Refused due to an active or unconfirmed legal hold.</summary>
    RefusedLegalHold,

    /// <summary>Refused due to jurisdictional / residency limits.</summary>
    RefusedJurisdiction,
}

/// <summary>
/// Distinguishes whether a terminal DSAR disposition receipt attests automated vault execution
/// (e.g., crypto-shredding) or privacy-officer-attested out-of-band fulfillment performed outside
/// the IdentityVault (e.g., delivering an access/portability export or rectifying records).
/// </summary>
public enum DsarFulfillmentMode
{
    /// <summary>The Kernel executed automated cryptographic erasure inside <c>identity_vault</c>.</summary>
    AutomatedVaultErasure,

    /// <summary>
    /// Records an accountable privacy officer's attestation that fulfillment (access export,
    /// rectification, restriction, or portability transfer) was performed out-of-band; this receipt
    /// does not prove automated export or mutation by the Kernel.
    /// </summary>
    AttestedExternalFulfillment,

    /// <summary>The disposition was refused (legal hold or jurisdictional residency); no fulfillment occurred.</summary>
    Refused,
}

/// <summary>A tenant-scoped GDPR/HIPAA personal-field inventory entry stored in <c>identity_vault.personal_field_inventory</c>.</summary>
public sealed record PersonalFieldInventoryEntry(
    Guid Id,
    TenantId TenantId,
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
    int VersionIndex,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc);

/// <summary>Immutable tamper-evident receipt emitted when a DSAR disposition reaches a terminal state.</summary>
public sealed record PrivacyDispositionReceipt(
    string VerificationDigest,
    DateTimeOffset CompletedAtUtc,
    string CompletedBy,
    string LinkedAuditEventId,
    string? OutcomeNotes,
    DsarFulfillmentMode FulfillmentMode);

/// <summary>A tenant-scoped DSAR disposition record stored in <c>identity_vault.privacy_dispositions</c>.</summary>
public sealed record PrivacyDispositionRecord(
    Guid Id,
    TenantId TenantId,
    DsarRequestType RequestType,
    DsarSubjectKind SubjectKind,
    Guid SubjectId,
    DsarJurisdictionalFramework JurisdictionalFramework,
    DsarLegalHoldStatus LegalHoldStatus,
    DsarDispositionStatus Status,
    string RequestedBy,
    DateTimeOffset RequestedAtUtc,
    PrivacyDispositionReceipt? Receipt);

/// <summary>Read port for <c>identity_vault.personal_field_inventory</c> and <c>identity_vault.privacy_dispositions</c>.</summary>
public interface IPrivacyGovernanceStore
{
    /// <summary>Lists personal-field inventory entries for <paramref name="tenant"/>, optionally filtered by <paramref name="dataDomain"/>.</summary>
    Task<IReadOnlyList<PersonalFieldInventoryEntry>> ListPersonalFieldInventoryAsync(
        TenantId tenant,
        string? dataDomain,
        CancellationToken cancellationToken);

    /// <summary>Finds one personal-field inventory entry by id for <paramref name="tenant"/>.</summary>
    Task<PersonalFieldInventoryEntry?> FindPersonalFieldInventoryAsync(
        TenantId tenant,
        Guid entryId,
        CancellationToken cancellationToken);

    /// <summary>Finds one DSAR disposition record by id for <paramref name="tenant"/>.</summary>
    Task<PrivacyDispositionRecord?> FindDispositionAsync(
        TenantId tenant,
        Guid dispositionId,
        CancellationToken cancellationToken);

    /// <summary>Lists DSAR disposition records for <paramref name="tenant"/>, optionally filtered by <paramref name="status"/>.</summary>
    Task<IReadOnlyList<PrivacyDispositionRecord>> ListDispositionsAsync(
        TenantId tenant,
        DsarDispositionStatus? status,
        CancellationToken cancellationToken);
}

/// <summary>Errors raised by Kernel privacy governance commands (<c>CORE-NFR-714</c>).</summary>
public static class PrivacyGovernanceErrors
{
    /// <summary>A personal-field inventory entry is missing required GDPR/HIPAA governance metadata or uses an unsupported value.</summary>
    public static readonly KernelError FieldInventoryInvalid =
        new("K.Privacy.FieldInventoryInvalid", 422, "Personal-field inventory entry is missing required governance metadata or uses an invalid domain, regime, lawful basis, or disposition method.");

    /// <summary>The requested DSAR disposition record does not exist in this tenant.</summary>
    public static readonly KernelError DispositionNotFound =
        new("K.Privacy.DispositionNotFound", 404, "The requested privacy disposition record does not exist in this tenant.");

    /// <summary>A DSAR disposition request or completion payload is invalid.</summary>
    public static readonly KernelError DispositionInvalid =
        new("K.Privacy.DispositionInvalid", 422, "The privacy disposition request or completion parameters are invalid.");

    /// <summary>The DSAR disposition has already reached a terminal state and cannot be modified.</summary>
    public static readonly KernelError DispositionAlreadyTerminal =
        new("K.Privacy.DispositionAlreadyTerminal", 409, "The privacy disposition has already reached a terminal state.");

    /// <summary>A DSAR disposition with this identifier already exists in this tenant.</summary>
    public static readonly KernelError DispositionAlreadyExists =
        new("K.Privacy.DispositionAlreadyExists", 409, "A privacy disposition with this identifier already exists in this tenant.");
}
