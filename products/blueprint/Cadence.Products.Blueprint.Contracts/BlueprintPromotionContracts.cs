using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Blueprint.Contracts;

/// <summary>Cryptographic lowercase hex SHA-256 checksums for persisted Blueprint compilation artifacts.</summary>
/// <param name="CanonicalUsdmSha256">SHA-256 digest of the persisted canonical USDM JSON document.</param>
/// <param name="OpenRosaSha256">SHA-256 digest of the persisted OpenRosa XForms XML snapshot, when compiled.</param>
/// <param name="DdfIrSha256">SHA-256 digest of the persisted DDF intermediate representation JSON, when compiled.</param>
/// <param name="OdmXmlSha256">SHA-256 digest of the persisted CDISC ODM v1.3.2 XML metadata snapshot, when compiled.</param>
public sealed record BlueprintArtifactChecksums(
    string? CanonicalUsdmSha256,
    string? OpenRosaSha256,
    string? DdfIrSha256,
    string? OdmXmlSha256);

/// <summary>Full version-bound Blueprint compilation detail including immutable compiled payloads, checksums, and promotion provenance.</summary>
/// <param name="BuildId">Unique identifier of the compilation build record.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="ProtocolVersion">Pinned protocol version label.</param>
/// <param name="BuildFingerprint">Deterministic lowercase SHA-256 fingerprint of the canonical build inputs.</param>
/// <param name="ScheduleOfActivitiesCount">Count of compiled Schedule of Activities entries.</param>
/// <param name="EditCheckCount">Count of compiled edit-check rules.</param>
/// <param name="AuditBlockHash">Merkle-chained audit block hash recording this compilation.</param>
/// <param name="CompiledAtUtc">Injected UTC timestamp when the build completed.</param>
/// <param name="CompiledFormId">Deterministic compiled form identifier when collection specs were compiled.</param>
/// <param name="CompiledFormHash">SHA-256 content hash of the compiled OpenRosa XForms XML snapshot.</param>
/// <param name="KernelProtocolVersionId">Core Kernel <c>ProtocolVersion</c> identifier once promoted.</param>
/// <param name="KernelProtocolVersionNumber">Core Kernel sequential protocol version number once promoted.</param>
/// <param name="PromotedAtUtc">UTC timestamp when the build was promoted to Core Kernel.</param>
/// <param name="PromotedBy">Verified signer display name who promoted the build.</param>
/// <param name="PromotionSignatureTokenId">Single-use 21 CFR Part 11 signature token identifier (<c>jti</c>) bound to promotion.</param>
/// <param name="PromotionAuditBlockHash">Merkle-chained audit block hash recording the promotion.</param>
/// <param name="CanonicalUsdmJson">Persisted canonical USDM JSON payload.</param>
/// <param name="OpenRosaXml">Persisted OpenRosa XForms XML snapshot, when compiled.</param>
/// <param name="DdfIrJson">Persisted DDF intermediate representation JSON snapshot, when compiled.</param>
/// <param name="OdmXml">Persisted CDISC ODM v1.3.2 XML snapshot, when compiled.</param>
/// <param name="ImportNotes">Semantic-loss and unmapped-concept notes emitted during USDM/ODM import.</param>
/// <param name="ArtifactChecksums">SHA-256 digests of the persisted compiled artifacts.</param>
public sealed record BlueprintCompilationDetail(
    Guid BuildId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string ProtocolVersion,
    string BuildFingerprint,
    int ScheduleOfActivitiesCount,
    int EditCheckCount,
    string AuditBlockHash,
    DateTimeOffset CompiledAtUtc,
    string? CompiledFormId,
    string? CompiledFormHash,
    Guid? KernelProtocolVersionId,
    int? KernelProtocolVersionNumber,
    DateTimeOffset? PromotedAtUtc,
    string? PromotedBy,
    string? PromotionSignatureTokenId,
    string? PromotionAuditBlockHash,
    string CanonicalUsdmJson,
    string? OpenRosaXml,
    string? DdfIrJson,
    string? OdmXml,
    IReadOnlyList<string> ImportNotes,
    BlueprintArtifactChecksums ArtifactChecksums);

/// <summary>Raw compiled Blueprint artifact stream metadata and UTF-8 content for download.</summary>
/// <param name="ArtifactType">Normalized artifact type (<c>usdm</c>, <c>openrosa</c>, <c>ddf-ir</c>, or <c>odm</c>).</param>
/// <param name="ContentType">Deterministic MIME content type with UTF-8 charset.</param>
/// <param name="FileName">Deterministic download file name.</param>
/// <param name="Sha256">Lowercase hex SHA-256 digest of <paramref name="Content"/>.</param>
/// <param name="Content">Raw UTF-8 artifact payload.</param>
public sealed record BlueprintArtifactDownload(
    string ArtifactType,
    string ContentType,
    string FileName,
    string Sha256,
    string Content);

/// <summary>Target Core Kernel lifecycle mutation mode when promoting a compiled Blueprint build.</summary>
public enum BlueprintPromotionMode
{
    /// <summary>Creates version 1 for an empty study, or a recovery draft after terminal versions.</summary>
    CreateDraft,

    /// <summary>Revises an existing Kernel draft (or reopens an in-review version to draft and revises it).</summary>
    UpdateExisting,

    /// <summary>Explicitly reopens a Kernel in-review version to draft and revises its content.</summary>
    ReopenInReview,

    /// <summary>Forks an approved Kernel parent version into a new amended draft.</summary>
    ForkApproved,
}

/// <summary>Regulatory classification of a protocol amendment promoted into Core Kernel.</summary>
public enum BlueprintAmendmentClassification
{
    /// <summary>Substantial protocol amendment requiring full regulatory/IRB review.</summary>
    Substantial,

    /// <summary>Non-substantial administrative or clarifying amendment.</summary>
    NonSubstantial,

    /// <summary>Urgent safety measure amendment.</summary>
    UrgentSafetyMeasure,
}

/// <summary>Participant transition policy for an amended protocol version promoted into Core Kernel.</summary>
public enum BlueprintTransitionPolicy
{
    /// <summary>Only participants enrolled after the amendment is effective follow it.</summary>
    NewParticipantsOnly,

    /// <summary>Current participants transition once they re-consent.</summary>
    RequiresReconsent,

    /// <summary>Current participants transition automatically once effective at their site.</summary>
    Automatic,

    /// <summary>Transition policy is configured per cohort.</summary>
    ByCohort,
}

/// <summary>Amendment metadata required when promoting a Blueprint build in <see cref="BlueprintPromotionMode.ForkApproved"/> mode.</summary>
/// <param name="Intent">What the amendment sets out to change.</param>
/// <param name="Rationale">Clinical or operational rationale for the amendment.</param>
/// <param name="Classification">Regulatory classification of the amendment.</param>
/// <param name="SummaryOfChanges">Summary of changes for regulators and sites.</param>
/// <param name="ImpactedElements">Stable identifiers of the protocol elements changed by the amendment.</param>
/// <param name="TransitionPolicy">How currently enrolled participants transition to the amended version.</param>
public sealed record BlueprintPromotionAmendment(
    string Intent,
    string Rationale,
    BlueprintAmendmentClassification Classification,
    string SummaryOfChanges,
    IReadOnlyList<string> ImpactedElements,
    BlueprintTransitionPolicy TransitionPolicy);

/// <summary>Request to promote a compiled Blueprint build into a governed Core Kernel <c>ProtocolVersion</c>.</summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="Mode">Core Kernel draft lifecycle promotion mode.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for promoting this build.</param>
/// <param name="TargetKernelProtocolVersionId">Target Kernel <c>ProtocolVersionId</c> for <see cref="BlueprintPromotionMode.UpdateExisting"/> or <see cref="BlueprintPromotionMode.ReopenInReview"/>, or optional explicit ID for new versions.</param>
/// <param name="ParentKernelProtocolVersionId">Approved parent Kernel <c>ProtocolVersionId</c> required when <paramref name="Mode"/> is <see cref="BlueprintPromotionMode.ForkApproved"/>.</param>
/// <param name="Amendment">Amendment metadata required when <paramref name="Mode"/> is <see cref="BlueprintPromotionMode.ForkApproved"/>.</param>
/// <param name="IdempotencyKey">Optional caller-supplied idempotency key for Core Kernel command dispatch.</param>
public sealed record BlueprintPromotionRequest(
    ClinicalTenantId TenantKey,
    BlueprintPromotionMode Mode,
    string ReasonForChange,
    Guid? TargetKernelProtocolVersionId = null,
    Guid? ParentKernelProtocolVersionId = null,
    BlueprintPromotionAmendment? Amendment = null,
    string? IdempotencyKey = null);

/// <summary>Receipt returned after promoting a compiled Blueprint build into Core Kernel.</summary>
/// <param name="BuildId">Unique identifier of the promoted Blueprint compilation build.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="ProtocolVersion">Pinned Blueprint protocol version label.</param>
/// <param name="KernelProtocolVersionId">Core Kernel <c>ProtocolVersion</c> identifier created or updated.</param>
/// <param name="KernelProtocolVersionNumber">Sequential Core Kernel protocol version number.</param>
/// <param name="KernelStatus">Core Kernel protocol version lifecycle status: after promotion, or on a replayed receipt the version's current status read from Kernel (<c>Unknown</c> when this host cannot read it).</param>
/// <param name="CanonicalUsdmSha256">Verified lowercase hex SHA-256 digest of the promoted canonical USDM JSON.</param>
/// <param name="PromotedBy">Server-verified signer display name from the 21 CFR Part 11 signature token.</param>
/// <param name="PromotionSignatureTokenId">Server-verified single-use signature token identifier (<c>jti</c>).</param>
/// <param name="PromotionAuditBlockHash">Merkle-chained audit block hash recording <c>PROMOTE_TO_KERNEL</c>.</param>
/// <param name="PromotedAtUtc">Injected UTC timestamp when promotion completed.</param>
/// <param name="AlreadyPromoted">True when an idempotent retry returned an existing promotion without re-dispatching to Kernel.</param>
public sealed record BlueprintPromotionResult(
    Guid BuildId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string ProtocolVersion,
    Guid KernelProtocolVersionId,
    int KernelProtocolVersionNumber,
    string KernelStatus,
    string CanonicalUsdmSha256,
    string PromotedBy,
    string? PromotionSignatureTokenId,
    string PromotionAuditBlockHash,
    DateTimeOffset PromotedAtUtc,
    bool AlreadyPromoted);
