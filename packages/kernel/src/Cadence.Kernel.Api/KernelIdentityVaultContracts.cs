using System;
using System.Collections.Generic;

using Cadence.Kernel.Identity;

namespace Cadence.Kernel.Api;

/// <summary>Request payload for crypto-shredding a person or participant identity record.</summary>
public sealed record KernelEraseIdentityRequest(string? Reason = null);

/// <summary>Response returned after crypto-shredding a person or participant identity record.</summary>
public sealed record KernelEraseIdentityResponse(
    Guid SubjectId,
    string Layer,
    bool Erased);

/// <summary>Request payload for linking a participant to a person across studies (<c>K-IDN-2</c>).</summary>
public sealed record KernelLinkParticipantRequest(
    Guid ParticipantId,
    Guid PersonId,
    string? Reason = null);

/// <summary>Response returned after linking a participant to a person.</summary>
public sealed record KernelLinkParticipantResponse(
    Guid ParticipantId,
    Guid PersonId);

/// <summary>Request payload for audited reveal of a person's cross-study linked participants.</summary>
public sealed record KernelRevealPersonLinksRequest(string? Reason = null);

/// <summary>Response returned after audited reveal of a person's linked participants.</summary>
public sealed record KernelRevealedPersonLinksResponse(
    Guid PersonId,
    IReadOnlyList<Guid> ParticipantIds,
    DateTimeOffset RevealedAtUtc);

/// <summary>Request payload for registering or updating a GDPR/HIPAA personal-field inventory entry.</summary>
public sealed record KernelRegisterPersonalFieldInventoryRequest(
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
    Guid? EntryId = null,
    string? Reason = null);

/// <summary>Response containing tenant-scoped personal-field inventory entries.</summary>
public sealed record KernelPersonalFieldInventoryListResponse(
    IReadOnlyList<PersonalFieldInventoryEntry> Entries);

/// <summary>Request payload for creating a DSAR privacy disposition workflow.</summary>
public sealed record KernelCreatePrivacyDispositionRequest(
    string RequestType,
    string SubjectKind,
    Guid SubjectId,
    string JurisdictionalFramework,
    Guid? DispositionId = null,
    string? Reason = null);

/// <summary>Request payload for completing or refusing a DSAR privacy disposition workflow.</summary>
public sealed record KernelCompletePrivacyDispositionRequest(
    string OutcomeStatus,
    string? OutcomeNotes = null,
    string? Reason = null);

/// <summary>Response evaluating whether the caller's tenant residency is served by the active IdentityVault region.</summary>
public sealed record KernelIdentityResidencyResponse(
    Guid TenantId,
    string? TenantResidency,
    string? VaultRegion,
    bool IsAllowed,
    string? Reason);
