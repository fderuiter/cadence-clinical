using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Runtime;

/// <summary>
/// Declared compatibility envelope governing concurrent predecessor/candidate operation and rollback readability
/// (<c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>).
/// </summary>
/// <param name="MinCompatibleReaderVersion">Minimum semantic version capable of reading state accepted under this envelope.</param>
/// <param name="MaxWriterVersion">Maximum semantic version permitted to write under this envelope.</param>
/// <param name="AcceptedStateFormat">Canonical identifier of the persisted schema/state format accepted during overlap.</param>
public sealed record VersionCompatibilityEnvelope(
    string MinCompatibleReaderVersion,
    string MaxWriterVersion,
    string AcceptedStateFormat);

/// <summary>Pinned qualification decision binding release image digest, configuration revision, and compatibility envelope.</summary>
/// <param name="QualificationId">Immutable qualification run identifier.</param>
/// <param name="ImageDigestSha256">Digest-pinned container image reference (<c>sha256:...</c>).</param>
/// <param name="ConfigRevisionId">Qualified target configuration revision identifier.</param>
/// <param name="ConfigRevisionSha256">SHA-256 digest of the qualified configuration revision.</param>
/// <param name="TargetEnvironment">Target environment for which qualification passed.</param>
/// <param name="Envelope">Qualified version-overlap compatibility envelope.</param>
/// <param name="QualifiedBy">Actor or CI pipeline identity that issued the qualification decision.</param>
/// <param name="QualifiedAtUtc">UTC timestamp when qualification completed.</param>
public sealed record ReleaseQualificationEvidence(
    string QualificationId,
    string ImageDigestSha256,
    string ConfigRevisionId,
    string ConfigRevisionSha256,
    string TargetEnvironment,
    VersionCompatibilityEnvelope Envelope,
    string QualifiedBy,
    DateTimeOffset QualifiedAtUtc);

/// <summary>Request to promote an identified release into a target environment (<c>CORE-FEAT-756</c>).</summary>
/// <param name="ReleaseTag">Release version tag (e.g., <c>2.4.0</c>).</param>
/// <param name="ImageDigestSha256">Digest-pinned container image digest to deploy.</param>
/// <param name="ConfigRevisionId">Target configuration revision identifier to bind.</param>
/// <param name="ConfigRevisionSha256">SHA-256 digest of the target configuration revision.</param>
/// <param name="TargetEnvironment">Target environment name.</param>
/// <param name="Envelope">Declared compatibility envelope for the release.</param>
/// <param name="PromotedBy">Authenticated release approver actor ID.</param>
/// <param name="Qualification">Qualification decision that must match every pinned artifact verbatim.</param>
public sealed record ReleasePromotionRequest(
    string ReleaseTag,
    string ImageDigestSha256,
    string ConfigRevisionId,
    string ConfigRevisionSha256,
    string TargetEnvironment,
    VersionCompatibilityEnvelope Envelope,
    string PromotedBy,
    ReleaseQualificationEvidence Qualification);

/// <summary>Immutable release promotion or drift-rejection row stored in <c>kernel.release_promotions</c>.</summary>
/// <param name="PromotionId">Unique promotion record identifier.</param>
/// <param name="TenantId">Owning tenant identifier (forced PostgreSQL RLS).</param>
/// <param name="ReleaseTag">Release version tag.</param>
/// <param name="ImageDigestSha256">Digest-pinned container image digest.</param>
/// <param name="ConfigRevisionId">Bound target configuration revision identifier.</param>
/// <param name="ConfigRevisionSha256">SHA-256 digest of the bound configuration revision.</param>
/// <param name="TargetEnvironment">Target deployment environment.</param>
/// <param name="MinCompatibleReaderVersion">Minimum compatible reader version from the envelope.</param>
/// <param name="MaxWriterVersion">Maximum writer version from the envelope.</param>
/// <param name="AcceptedStateFormat">Accepted state format identifier.</param>
/// <param name="QualificationId">Linked qualification decision identifier.</param>
/// <param name="Status">Promotion status (<c>Promoted</c> or <c>RejectedDrift</c>).</param>
/// <param name="ActorId">Authenticated actor who executed the promotion attempt.</param>
/// <param name="Reason">Auditable promotion or rejection explanation.</param>
/// <param name="RecordedAtUtc">UTC timestamp recorded via injected <c>IClock</c>.</param>
public sealed record ReleasePromotionRecord(
    Guid PromotionId,
    TenantId TenantId,
    string ReleaseTag,
    string ImageDigestSha256,
    string ConfigRevisionId,
    string ConfigRevisionSha256,
    string TargetEnvironment,
    string MinCompatibleReaderVersion,
    string MaxWriterVersion,
    string AcceptedStateFormat,
    string QualificationId,
    string Status,
    string ActorId,
    string Reason,
    DateTimeOffset RecordedAtUtc);

/// <summary>Outcome of <see cref="IReleasePromotionLedger.PromoteAsync"/>.</summary>
/// <param name="Succeeded">True when the pinned release matched qualification and was recorded as effective.</param>
/// <param name="Code">Stable machine-readable outcome code.</param>
/// <param name="Reason">Auditable explanation of the promotion decision.</param>
/// <param name="Record">Immutable record persisted in <c>kernel.release_promotions</c>.</param>
public sealed record ReleasePromotionResult(
    bool Succeeded,
    string Code,
    string Reason,
    ReleasePromotionRecord? Record = null);

/// <summary>Input for verifying concurrent predecessor/candidate overlap eligibility (<c>CORE-FEAT-757</c>).</summary>
/// <param name="PredecessorVersion">Semantic version of the currently running predecessor release.</param>
/// <param name="CandidateVersion">Semantic version of the candidate release entering overlap.</param>
/// <param name="Envelope">Declared compatibility envelope governing the overlap window.</param>
/// <param name="ActiveStateFormat">Currently active persisted state format identifier.</param>
public sealed record OverlapValidationRequest(
    string PredecessorVersion,
    string CandidateVersion,
    VersionCompatibilityEnvelope Envelope,
    string ActiveStateFormat);

/// <summary>Input for verifying whether a rollback target can safely read state accepted during overlap (<c>CORE-FEAT-757</c>).</summary>
/// <param name="TargetRollbackVersion">Semantic version of the predecessor release targeted for rollback.</param>
/// <param name="CurrentAcceptedStateFormat">Persisted state format accepted during overlap.</param>
/// <param name="ActiveEnvelope">Compatibility envelope of the currently active release.</param>
public sealed record RollbackReadabilityRequest(
    string TargetRollbackVersion,
    string CurrentAcceptedStateFormat,
    VersionCompatibilityEnvelope ActiveEnvelope);

/// <summary>Deterministic compatibility validation outcome.</summary>
/// <param name="IsCompatible">True when overlap or rollback is safely permitted within the declared envelope.</param>
/// <param name="Code">Stable machine-readable validation code.</param>
/// <param name="Reason">Actionable explanation of the decision.</param>
public sealed record CompatibilityValidationResult(
    bool IsCompatible,
    string Code,
    string Reason);

/// <summary>
/// Records digest-pinned release promotions bound to qualified configuration revisions and compatibility envelopes,
/// blocking promotion whenever release material drifts after qualification (<c>CORE-FEAT-756</c>).
/// </summary>
public interface IReleasePromotionLedger
{
    /// <summary>Validates qualification pin alignment and records the promotion or fail-closed drift rejection.</summary>
    Task<ReleasePromotionResult> PromoteAsync(
        TenantId tenantId,
        ReleasePromotionRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Returns the latest effective promoted release for <paramref name="targetEnvironment"/>.</summary>
    Task<ReleasePromotionRecord?> GetActiveReleaseAsync(
        TenantId tenantId,
        string targetEnvironment,
        CancellationToken cancellationToken = default);

    /// <summary>Lists immutable promotion history for <paramref name="targetEnvironment"/>.</summary>
    Task<IReadOnlyList<ReleasePromotionRecord>> ListHistoryAsync(
        TenantId tenantId,
        string targetEnvironment,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Validates version-overlap compatibility envelopes and blocks rollbacks when the predecessor cannot read state
/// accepted during overlap (<c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>).
/// </summary>
public interface IVersionOverlapEnvelopeValidator
{
    /// <summary>Validates whether predecessor and candidate versions may operate concurrently within the envelope.</summary>
    CompatibilityValidationResult ValidateOverlap(OverlapValidationRequest request);

    /// <summary>Validates whether rolling back to <c>TargetRollbackVersion</c> can read accepted overlap state.</summary>
    CompatibilityValidationResult ValidateRollbackReadability(RollbackReadabilityRequest request);
}
