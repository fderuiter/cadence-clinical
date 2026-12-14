using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Identity;

/// <summary>Kernel capability tokens for BC-07 patient identity, identifiers, and candidate search.</summary>
public static class PatientIdentityCapabilities
{
    /// <summary>Configures tenant identifier type policies (<c>WORK-FEAT-740</c>, <c>WORK-FEAT-741</c>).</summary>
    public const string ConfigureIdentifierType = "patient.identifier_type.configure";

    /// <summary>Registers a new patient identity with demographics and identifiers (<c>WORK-FEAT-739</c>).</summary>
    public const string RegisterPatient = "patient.register";

    /// <summary>Manages preferred patient identifiers (<c>WORK-FEAT-742</c>).</summary>
    public const string ManageIdentifier = "patient.identifier.manage";

    /// <summary>Withdraws an active patient identifier with a reason (<c>WORK-FEAT-744</c>).</summary>
    public const string WithdrawIdentifier = "patient.identifier.withdraw";

    /// <summary>Consolidates a duplicate patient identity into a survivor (<c>WORK-FEAT-745</c>).</summary>
    public const string ConsolidatePatients = "patient.consolidate";

    /// <summary>Searches active patient candidates by name or identifier (<c>WORK-FEAT-743</c>).</summary>
    public const string SearchPatients = "patient.search";

    /// <summary>Reveals a patient's display name during audited candidate lookup.</summary>
    public const string RevealPersonName = "identity.person.reveal";
}

/// <summary>Strongly typed kernel errors for BC-07 patient identity registration, validation, and search.</summary>
public static class PatientIdentityErrors
{
    public static readonly KernelError IdentifierTypeCodeRequired =
        new("K.PatientIdentity.IdentifierTypeCodeRequired", 422, "An identifier type code is required.");

    public static readonly KernelError IdentifierTypeNameRequired =
        new("K.PatientIdentity.IdentifierTypeNameRequired", 422, "An identifier type display name is required.");

    public static readonly KernelError IdentifierTypeRegexInvalid =
        new("K.PatientIdentity.IdentifierTypeRegexInvalid", 422, "The configured identifier regex pattern is invalid.");

    public static readonly KernelError IdentifierTypeMinSearchLengthInvalid =
        new("K.PatientIdentity.IdentifierTypeMinSearchLengthInvalid", 422, "Minimum search length must be between 1 and 64.");

    public static readonly KernelError IdentifierTypeUnknown =
        new("K.PatientIdentity.IdentifierTypeUnknown", 422, "One or more referenced identifier types do not exist or are inactive.");

    public static readonly KernelError IdentifierRequired =
        new("K.PatientIdentity.IdentifierRequired", 422, "At least one active patient identifier is required for registration.");

    public static readonly KernelError IdentifierValueInvalid =
        new("K.PatientIdentity.IdentifierValueInvalid", 422, "An identifier value is blank or failed configured format/check-digit validation.");

    public static readonly KernelError LocationRequiredForScopedIdentifier =
        new("K.PatientIdentity.LocationRequiredForScopedIdentifier", 422, "A location identifier is required for location-scoped identifier types.");

    public static readonly KernelError DuplicateIdentifier =
        new("K.PatientIdentity.DuplicateIdentifier", 409, "An active identifier with this value already exists in the configured uniqueness scope.");

    public static readonly KernelError MultiplePreferredIdentifiers =
        new("K.PatientIdentity.MultiplePreferredIdentifiers", 422, "At most one active identifier may be marked as preferred.");

    public static readonly KernelError IdentifierNotFound =
        new("K.PatientIdentity.IdentifierNotFound", 404, "The specified active patient identifier was not found.");

    public static readonly KernelError PatientNotFound =
        new("K.PatientIdentity.PatientNotFound", 404, "The specified patient identity was not found.");

    public static readonly KernelError WithdrawalReasonRequired =
        new("K.PatientIdentity.WithdrawalReasonRequired", 422, "A nonblank withdrawal reason is required.");

    public static readonly KernelError SelfConsolidationForbidden =
        new("K.PatientIdentity.SelfConsolidationForbidden", 422, "Survivor and duplicate patient identities must be distinct.");

    public static readonly KernelError DuplicateAlreadyVoided =
        new("K.PatientIdentity.DuplicateAlreadyVoided", 409, "The duplicate patient identity is already voided.");

    public static readonly KernelError SurvivorNotActive =
        new("K.PatientIdentity.SurvivorNotActive", 409, "The surviving patient identity is voided or superseded and cannot receive consolidated records.");

    public static readonly KernelError ConsolidationCycleForbidden =
        new("K.PatientIdentity.ConsolidationCycleForbidden", 409, "Consolidation would create a cycle in patient supersession links.");

    public static readonly KernelError SearchQueryTooShort =
        new("K.PatientIdentity.SearchQueryTooShort", 422, "Search query does not meet the configured minimum search length.");

    public static readonly KernelError SearchUnauthorized =
        new("K.PatientIdentity.SearchUnauthorized", 403, "Caller lacks the patient.search operation grant.");
}

/// <summary>
/// Input describing one identifier submitted during patient registration.
/// <see cref="Value"/> is never serialized to audit trails or events and <see cref="ToString"/> omits it.
/// </summary>
public sealed record PatientIdentifierInput(
    Guid IdentifierTypeId,
    [property: JsonIgnore] string Value,
    Guid? LocationId = null,
    bool IsPreferred = false,
    Guid? IdentifierId = null)
{
    /// <summary>Prints non-PII metadata only.</summary>
    public override string ToString() =>
        $"PatientIdentifierInput {{ IdentifierTypeId = {IdentifierTypeId}, LocationId = {LocationId}, IsPreferred = {IsPreferred} }}";
}

/// <summary>Read model of a configured tenant identifier type policy.</summary>
public sealed record IdentifierTypePolicyView(
    Guid Id,
    TenantId TenantId,
    string Code,
    string DisplayName,
    string? RegexPattern,
    CheckDigitAlgorithm CheckDigitAlgorithm,
    IdentifierUniquenessScope UniquenessScope,
    int MinSearchLength,
    bool IsRequiredForRegistration,
    bool IsActive);

/// <summary>Metadata of a registered patient identifier returned to authorized callers.</summary>
public sealed record RegisteredPatientIdentifier(
    Guid IdentifierId,
    Guid IdentifierTypeId,
    string IdentifierTypeCode,
    Guid? LocationId,
    bool IsPreferred,
    bool IsVoided);

/// <summary>Result of registering a new patient identity (<c>WORK-FEAT-739</c>).</summary>
public sealed record RegisteredPatientIdentity(
    ParticipantId ParticipantId,
    Guid? PreferredIdentifierId,
    IReadOnlyList<RegisteredPatientIdentifier> Identifiers);

/// <summary>Summary of a deduplicated active patient candidate returned by search (<c>WORK-FEAT-743</c>).</summary>
public sealed record PatientCandidateItem(
    ParticipantId ParticipantId,
    Guid? PreferredIdentifierId,
    string? PreferredIdentifierTypeCode,
    Guid? PreferredLocationId,
    string? DisplayName,
    bool NameRevealed);

/// <summary>Deduplicated, visibility-filtered patient candidate search result (<c>WORK-FEAT-743</c>).</summary>
public sealed record PatientCandidateSearchResult(
    IReadOnlyList<PatientCandidateItem> Items,
    int TotalDistinctPatients);

/// <summary>Outcome of consolidating a duplicate patient into a survivor via the kernel command pipeline.</summary>
public sealed record PatientConsolidationResult(
    ParticipantId SurvivorId,
    ParticipantId DuplicateId,
    int MovedLinkCount);
