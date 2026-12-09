using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Allocate.Contracts;

/// <summary>Request to draft a study randomization scheme version (<c>permuted_block</c> or <c>minimization</c>).</summary>
public sealed record RandomizationSchemeDraftRequest(
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("arms")] Dictionary<string, int> Arms,
    [property: JsonPropertyName("stratification_factors")] Dictionary<string, List<string>>? StratificationFactors = null,
    [property: JsonPropertyName("block_sizes")] List<int>? BlockSizes = null,
    [property: JsonPropertyName("slots_per_stratum")] int? SlotsPerStratum = null,
    [property: JsonPropertyName("preferred_arm_probability")] double? PreferredArmProbability = null,
    [property: JsonPropertyName("requires_kit")] bool RequiresKit = false,
    [property: JsonPropertyName("reason_for_change")] string? ReasonForChange = null);

/// <summary>Request to randomize an enrolled participant with optional stratification factor values.</summary>
public sealed record RandomizeSubjectRequest(
    [property: JsonPropertyName("stratification_factors")] Dictionary<string, string>? StratificationFactors = null,
    [property: JsonPropertyName("site_code")] string? SiteCode = null,
    [property: JsonPropertyName("reason_for_change")] string? ReasonForChange = null,
    [property: JsonPropertyName("study_code")] string? StudyCode = null);

/// <summary>Blinded-safe summary of a versioned randomization scheme without its allocation list or plaintext arm ratios for blinded callers.</summary>
public sealed record RandomizationSchemeResponse(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("arms")] IReadOnlyDictionary<string, int> Arms,
    [property: JsonPropertyName("stratification_factors")] IReadOnlyDictionary<string, IReadOnlyList<string>> StratificationFactors,
    [property: JsonPropertyName("block_sizes")] IReadOnlyList<int> BlockSizes,
    [property: JsonPropertyName("slots_per_stratum")] int SlotsPerStratum,
    [property: JsonPropertyName("preferred_arm_probability")] double PreferredArmProbability,
    [property: JsonPropertyName("requires_kit")] bool RequiresKit,
    [property: JsonPropertyName("list_size")] int ListSize,
    [property: JsonPropertyName("configuration_hash")] string ConfigurationHash,
    [property: JsonPropertyName("drafted_by")] string DraftedBy,
    [property: JsonPropertyName("drafted_at")] DateTimeOffset DraftedAt,
    [property: JsonPropertyName("approved_by")] string? ApprovedBy,
    [property: JsonPropertyName("approved_at")] DateTimeOffset? ApprovedAt,
    [property: JsonPropertyName("retired_at")] DateTimeOffset? RetiredAt,
    [property: JsonPropertyName("arm_count")] int ArmCount = 0);

/// <summary>Blinded-safe randomization receipt containing zero treatment arm disclosure.</summary>
public sealed record RandomizationResponse(
    [property: JsonPropertyName("randomization_id")] Guid RandomizationId,
    [property: JsonPropertyName("subject_code")] string SubjectCode,
    [property: JsonPropertyName("study_code")] string StudyCode,
    [property: JsonPropertyName("scheme_version")] int SchemeVersion,
    [property: JsonPropertyName("stratum_key")] string StratumKey,
    [property: JsonPropertyName("kit_number")] string? KitNumber,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("randomized_at")] DateTimeOffset RandomizedAt);

/// <summary>Unblinded allocation projection for authorized emergency or pharmacy review.</summary>
public sealed record RevealedAllocation(
    [property: JsonPropertyName("arm")] string Arm,
    [property: JsonPropertyName("kit_number")] string? KitNumber);

/// <summary>Method signatures for governing versioned randomization schemes and participant allocations.</summary>
public interface IAllocateSchemeGovernanceService
{
    /// <summary>Drafts a new versioned randomization scheme configuration.</summary>
    Task<Result<RandomizationSchemeResponse>> DraftSchemeAsync(
        GxPCallerContext caller,
        RandomizationSchemeDraftRequest request,
        string? reasonForChange,
        CancellationToken cancellationToken = default);

    /// <summary>Approves a drafted randomization scheme and seals its allocation list.</summary>
    Task<Result<RandomizationSchemeResponse>> ApproveSchemeAsync(
        GxPCallerContext caller,
        Guid schemeId,
        string changeReason,
        CancellationToken cancellationToken = default);

    /// <summary>Lists randomization schemes visible to the caller, optionally filtered by study code.</summary>
    Task<Result<IReadOnlyList<RandomizationSchemeResponse>>> ListSchemesAsync(
        GxPCallerContext caller,
        string? studyCode,
        CancellationToken cancellationToken = default);

    /// <summary>Assigns an enrolled participant to a treatment arm and kit using the active scheme.</summary>
    Task<Result<RandomizationResponse>> RandomizeAsync(
        GxPCallerContext caller,
        string subjectCode,
        RandomizeSubjectRequest request,
        string changeReason,
        CancellationToken cancellationToken = default);

    /// <summary>Lists blinded-safe randomization receipts for a study without disclosing treatment arms.</summary>
    Task<Result<IReadOnlyList<RandomizationResponse>>> ListBlindedAllocationsAsync(
        GxPCallerContext caller,
        string studyCode,
        CancellationToken cancellationToken = default);

    /// <summary>Reveals an unblinded participant allocation for authorized emergency or pharmacy workflows.</summary>
    Task<RevealedAllocation?> RevealAsync(
        GxPCallerContext caller,
        string subjectCode,
        CancellationToken cancellationToken = default);

    /// <summary>Resolves the owning study code for a randomization scheme identifier.</summary>
    Task<string?> GetSchemeStudyAsync(
        GxPCallerContext caller,
        Guid schemeId,
        CancellationToken cancellationToken = default);
}
