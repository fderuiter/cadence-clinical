using System;
using System.Collections.Generic;

using Cadence.Kernel.Identity;

namespace Cadence.Kernel.Api;

/// <summary>Request body for configuring a tenant-scoped patient identifier type.</summary>
public sealed record KernelConfigureIdentifierTypeRequest(
    Guid? IdentifierTypeId,
    string Code,
    string DisplayName,
    string? RegexPattern,
    string? CheckDigitAlgorithm,
    string? UniquenessScope,
    int? MinSearchLength,
    bool? IsRequiredForRegistration,
    bool? IsActive,
    string? Reason);

/// <summary>Response body listing active tenant identifier types.</summary>
public sealed record KernelIdentifierTypeListResponse(
    IReadOnlyList<IdentifierTypePolicyView> Items);

/// <summary>Identifier input inside <see cref="KernelRegisterPatientRequest"/>.</summary>
public sealed record KernelPatientIdentifierRequest(
    Guid IdentifierTypeId,
    string Value,
    Guid? LocationId,
    bool IsPreferred);

/// <summary>Request body for registering a new patient.</summary>
public sealed record KernelRegisterPatientRequest(
    Guid? ParticipantId,
    string GivenName,
    string FamilyName,
    DateOnly? BirthDate,
    string? Email,
    string? Phone,
    IReadOnlyList<KernelPatientIdentifierRequest> Identifiers,
    string? Reason);

/// <summary>Request body for setting a preferred patient identifier.</summary>
public sealed record KernelSetPreferredIdentifierRequest(
    Guid IdentifierId,
    string? Reason);

/// <summary>Request body for withdrawing an active patient identifier.</summary>
public sealed record KernelWithdrawIdentifierRequest(
    string? Reason);

/// <summary>Request body for consolidating a duplicate patient into a surviving patient.</summary>
public sealed record KernelConsolidatePatientsRequest(
    Guid SurvivingParticipantId,
    Guid DuplicateParticipantId,
    string? Reason);

/// <summary>Preferred identifier summary returned in patient search results.</summary>
public sealed record KernelPatientIdentifierSummary(
    Guid IdentifierId,
    Guid IdentifierTypeId,
    string IdentifierTypeCode,
    string IdentifierTypeName,
    Guid? LocationId,
    bool IsPreferred,
    string? Value);

/// <summary>One deduplicated active patient candidate returned by patient search.</summary>
public sealed record KernelPatientSearchCandidate(
    Guid ParticipantId,
    string ParticipantRef,
    string? DisplayName,
    KernelPatientIdentifierSummary? PreferredIdentifier,
    int ActiveIdentifierCount);

/// <summary>Response body for unified blind-indexed patient candidate search.</summary>
public sealed record KernelPatientSearchResponse(
    IReadOnlyList<KernelPatientSearchCandidate> Items,
    int TotalDistinctPatients,
    int Limit,
    bool IdentityRevealed);

/// <summary>Request body for audited single-participant direct identity reveal.</summary>
public sealed record KernelRevealPatientIdentityRequest(
    string? Reason);

/// <summary>Response body for audited single-participant direct identity reveal.</summary>
public sealed record KernelRevealedPatientIdentityResponse(
    Guid ParticipantId,
    string ParticipantRef,
    string? DisplayName,
    IReadOnlyList<KernelPatientIdentifierSummary> Identifiers,
    DateTimeOffset RevealedAt);
