using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

using Cadence.Kernel.Authorization;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;

namespace Cadence.Kernel.Commands;

/// <summary>
/// Creates the first protocol version of a study as a draft, numbered 1 (spec §6.2). Later versions are forked from an
/// approved one with <see cref="ForkProtocolVersion"/>.
/// </summary>
/// <remarks>
/// <para><c>Content</c>: The protocol document as JSON (CDISC USDM is the interchange format).</para>
/// </remarks>
[KernelCapability("protocol.draft", VerbClass.Propose, Resource = nameof(CreateProtocolDraft.StudyId))]
[KernelProductFamily(ProductFamily.Blueprint)]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record CreateProtocolDraft(
    TenantId TenantId,
    StudyId StudyId,
    ProtocolVersionId ProtocolVersionId,
    string Content,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<ProtocolVersionState>;

/// <summary>Replaces a draft's content, and for a forked draft optionally its amendment.</summary>
/// <remarks>
/// <para><c>Amendment</c>: The replacement amendment of a forked draft; null keeps the current one.</para>
/// <para><c>ExpectedRevision</c>: The version's revision the new content was edited from; a draft that has moved since is
/// refused with <see cref="KernelErrors.ConcurrencyConflict"/>. Null skips the check.</para>
/// </remarks>
[KernelCapability("protocol.revise_draft", VerbClass.Propose, Resource = nameof(ReviseProtocolDraft.ProtocolVersionId))]
[KernelProductFamily(ProductFamily.Blueprint)]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record ReviseProtocolDraft(
    TenantId TenantId,
    ProtocolVersionId ProtocolVersionId,
    string Content,
    ProtocolAmendment? Amendment,
    string IdempotencyKey,
    string ReasonForChange,
    ProtocolVersionId? ExpectedCurrentVersionId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ExpectedRevision = null) : ICommand<ProtocolVersionState>;

/// <summary>Freezes a draft for review and computes its content hash, which approval attestations bind to.</summary>
/// <remarks>
/// <para><c>ExpectedRevision</c>: The version's revision the caller read; a version that has moved since is refused with
/// <see cref="KernelErrors.ConcurrencyConflict"/>. Null skips the check.</para>
/// </remarks>
[KernelCapability("protocol.submit_for_review", VerbClass.Propose, Resource = nameof(SubmitProtocolVersionForReview.ProtocolVersionId))]
[KernelProductFamily(ProductFamily.Blueprint)]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record SubmitProtocolVersionForReview(
    TenantId TenantId,
    ProtocolVersionId ProtocolVersionId,
    string IdempotencyKey,
    string ReasonForChange,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ExpectedRevision = null) : ICommand<ProtocolVersionState>;

/// <summary>Returns a version in review to draft so it can be revised; its content hash is cleared.</summary>
/// <remarks>
/// <para><c>ExpectedRevision</c>: The version's revision the caller read; a version that has moved since is refused with
/// <see cref="KernelErrors.ConcurrencyConflict"/>. Null skips the check.</para>
/// </remarks>
[KernelCapability("protocol.return_to_draft", VerbClass.Approve, Resource = nameof(ReturnProtocolVersionToDraft.ProtocolVersionId))]
[KernelProductFamily(ProductFamily.Blueprint)]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record ReturnProtocolVersionToDraft(
    TenantId TenantId,
    ProtocolVersionId ProtocolVersionId,
    string IdempotencyKey,
    string ReasonForChange,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ExpectedRevision = null) : ICommand<ProtocolVersionState>;

/// <summary>
/// Approves a version in review. <c>AttestationId</c> must name an attestation with meaning
/// <c>Approved</c> bound to this version's content hash. For a forked amendment (K-PROT-2), approval also requires a
/// verified <c>Reviewed</c> attestation over a saved <c>SimulationReport</c> artifact matching both parent and amended
/// protocol versions (either named by <c>ReviewAttestationId</c> or recorded in the tenant).
/// </summary>
/// <remarks>
/// <para><c>Signature</c>: How the signer re-authenticated. When set, the command records the <c>Approved</c> attestation under
/// <c>AttestationId</c> in its own transaction, so the decision and its signature commit together or not at all; the signer
/// also needs <c>attestation.sign</c>. Null means the attestation was recorded before. It takes no part in idempotency: a
/// retry signs in again.</para>
/// <para><c>ExpectedRevision</c>: The version's revision the signer read; a version that has moved since is refused with
/// <see cref="KernelErrors.ConcurrencyConflict"/>. Null skips the check.</para>
/// <para><c>ExpectedContentHash</c>: The frozen content hash the signer read (21 CFR 11.70). Null skips the check.</para>
/// <para><c>CaptureRequirements</c>: The qualifications people need before they capture data under the version, defined in
/// the same transaction when the approver holds <c>qualification_requirement.define</c>. One that already exists is
/// kept.</para>
/// </remarks>
[KernelCapability("protocol.approve", VerbClass.Approve, Resource = nameof(ApproveProtocolVersion.ProtocolVersionId))]
[KernelProductFamily(ProductFamily.Blueprint)]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record ApproveProtocolVersion(
    TenantId TenantId,
    ProtocolVersionId ProtocolVersionId,
    AttestationId AttestationId,
    string IdempotencyKey,
    string ReasonForChange,
    AttestationId? ReviewAttestationId = null,
    [property: JsonIgnore] ProtocolDecisionSignature? Signature = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ExpectedRevision = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExpectedContentHash = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ProtocolCaptureRequirement>? CaptureRequirements = null)
    : ICommand<ProtocolVersionState>;

/// <summary>How the person signing a protocol decision re-authenticated (21 CFR 11.200).</summary>
/// <param name="AuthenticatedAt">When the signer last authenticated.</param>
/// <param name="Method">How the signer authenticated, for example <c>pwd+otp</c>.</param>
public sealed record ProtocolDecisionSignature(DateTimeOffset AuthenticatedAt, string Method);

/// <summary>A qualification a person needs before they use <paramref name="Capability"/> under the approved version (K-AUTH-5).</summary>
/// <param name="RequirementId">The requirement to define.</param>
/// <param name="Capability">The gated capability token.</param>
/// <param name="QualificationCode">The qualification it needs.</param>
public sealed record ProtocolCaptureRequirement(QualificationRequirementId RequirementId, string Capability, string QualificationCode);

/// <summary>
/// Withdraws a version in review or approved; terminal. The reason for change is the withdrawal reason, and
/// <c>AttestationId</c> must name an attestation with meaning <c>Withdrawn</c> bound to the version's
/// content hash. Every effectivity of the version that is not withdrawn yet ends with it, at the same instant, so the
/// version is selected for no new form, site or participant from then on (spec §7.1).
/// </summary>
/// <remarks>
/// <para><c>Signature</c>: How the signer re-authenticated. When set, the command records the <c>Withdrawn</c> attestation under
/// <c>AttestationId</c> in its own transaction, so the decision and its signature commit together or not at all; the signer
/// also needs <c>attestation.sign</c>. Null means the attestation was recorded before. It takes no part in idempotency: a
/// retry signs in again.</para>
/// <para><c>ExpectedRevision</c>: The version's revision the signer read; a version that has moved since is refused with
/// <see cref="KernelErrors.ConcurrencyConflict"/>. Null skips the check.</para>
/// <para><c>ExpectedContentHash</c>: The frozen content hash the signer read (21 CFR 11.70). Null skips the check.</para>
/// </remarks>
[KernelCapability("protocol.withdraw", VerbClass.Approve, Resource = nameof(WithdrawProtocolVersion.ProtocolVersionId))]
[KernelProductFamily(ProductFamily.Blueprint)]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record WithdrawProtocolVersion(
    TenantId TenantId,
    ProtocolVersionId ProtocolVersionId,
    AttestationId AttestationId,
    string IdempotencyKey,
    string ReasonForChange,
    [property: JsonIgnore] ProtocolDecisionSignature? Signature = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ExpectedRevision = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExpectedContentHash = null) : ICommand<ProtocolVersionState>;

/// <summary>
/// Starts an amended draft from an approved version. The draft copies the parent's content, takes the study's next
/// number and carries <c>Amendment</c>. The parent stays approved (spec §6.2).
/// </summary>
[KernelCapability("protocol.amend", VerbClass.Propose, Resource = nameof(ForkProtocolVersion.ParentVersionId))]
[KernelProductFamily(ProductFamily.Blueprint)]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record ForkProtocolVersion(
    TenantId TenantId,
    ProtocolVersionId ParentVersionId,
    ProtocolVersionId ProtocolVersionId,
    ProtocolAmendment Amendment,
    string IdempotencyKey,
    string ReasonForChange,
    ProtocolVersionId? ExpectedCurrentVersionId = null,
    string? Content = null,
    string? ReasonDetail = null,
    bool HasReasonDetail = false) : ICommand<ProtocolVersionState>;

/// <summary>Mutation mode executed by <see cref="ImportProtocolDraft"/>.</summary>
public enum ProtocolDraftImportMode
{
    /// <summary>Creates version 1 for an empty study, or a recovery draft numbered after terminal versions.</summary>
    CreateDraft,

    /// <summary>Revises an existing draft (or reopens an in-review version to draft and revises it).</summary>
    UpdateExisting,

    /// <summary>Explicitly reopens an in-review version to draft and revises its content.</summary>
    ReopenInReview,

    /// <summary>Forks an approved parent version and writes the imported draft content and amendment.</summary>
    ForkApproved,
}

/// <summary>A new tenant concept staged in memory during protocol design import for atomic persistence.</summary>
public sealed record StagedProtocolConcept(
    ConceptId ConceptId,
    ConceptOrigin Origin,
    string? ExternalCode,
    ConceptKind Kind,
    string PreferredLabel,
    string Definition);

/// <summary>
/// Atomically commits newly staged <see cref="StagedProtocolConcept"/> records and creates, forks, or revises a
/// study's draft <c>ProtocolVersion</c> under the study's scope lock after structural import validation completes.
/// </summary>
/// <remarks>
/// <para><c>ExpectedVersion</c>: The protocol version, pinned to the revision read, that the content was merged onto: the
/// draft or in-review version it revises, or the approved version it forks. When the study's current version is another one
/// or has moved since, the import is refused with <see cref="KernelErrors.ConcurrencyConflict"/>, so neither edit is lost.
/// Null skips the check.</para>
/// </remarks>
[KernelCapability("protocol.import_draft", VerbClass.Propose, Resource = nameof(ImportProtocolDraft.StudyId), InCatalogue = false)]
[KernelProductFamily(ProductFamily.Blueprint)]
[RaisesKernelErrors(
    typeof(KernelErrors),
    nameof(KernelErrors.AlreadyExists),
    nameof(KernelErrors.NotFound))]
[RaisesKernelErrors(
    typeof(ProtocolErrors),
    nameof(ProtocolErrors.StudyUnknown),
    nameof(ProtocolErrors.FirstVersionExists),
    nameof(ProtocolErrors.InvalidTransition),
    nameof(ProtocolErrors.ContentRequired),
    nameof(ProtocolErrors.ContentInvalid),
    nameof(ProtocolErrors.AmendmentInvalid),
    nameof(ProtocolErrors.AmendmentNotAllowed))]
[RaisesKernelErrors(
    typeof(KnowledgeErrors),
    nameof(KnowledgeErrors.ConceptLabelRequired),
    nameof(KnowledgeErrors.ExternalCodeMismatch))]
public sealed record ImportProtocolDraft(
    TenantId TenantId,
    StudyId StudyId,
    ProtocolDraftImportMode Mode,
    ProtocolVersionId TargetVersionId,
    ProtocolVersionId? ParentVersionId,
    string Content,
    ProtocolAmendment? Amendment,
    IReadOnlyList<StagedProtocolConcept> StagedConcepts,
    string IdempotencyKey,
    string ReasonForChange,
    string? RequestFingerprint = null,
    ProtocolVersionId? ExpectedCurrentVersionId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NodeRef? ExpectedVersion = null) : ICommand<ProtocolVersionState>;

/// <summary>A protocol version's identity and lifecycle position after a command.</summary>
/// <remarks>
/// <para><c>ContentHash</c>: Set while the version is in review and afterwards; null for a draft.</para>
/// </remarks>
public sealed record ProtocolVersionState(
    ProtocolVersionId ProtocolVersionId,
    StudyId StudyId,
    int Number,
    ProtocolVersionStatus Status,
    string? ContentHash);

/// <summary>Errors raised by the protocol commands (spec §6.2).</summary>
public static class ProtocolErrors
{
    public static readonly KernelError ContentRequired =
        new("K.Protocol.ContentRequired", 422, "The protocol content is required.");

    public static readonly KernelError ContentInvalid =
        new("K.Protocol.ContentInvalid", 422, "The protocol content must be a protocol design document (ADR-2472).");

    public static readonly KernelError ReferenceUnknown =
        new("K.Protocol.ReferenceUnknown", 422, "The protocol design refers to a concept version, code-system version or artifact the tenant does not have.");

    public static readonly KernelError StudyUnknown =
        new("K.Protocol.StudyUnknown", 404, "The study does not exist.");

    public static readonly KernelError FirstVersionExists =
        new("K.Protocol.FirstVersionExists", 409, "The study already has a protocol version; fork an approved version instead.");

    public static readonly KernelError InvalidTransition =
        new("K.Protocol.InvalidTransition", 409, "The protocol version's status does not allow this change.");

    public static readonly KernelError AmendmentInvalid =
        new("K.Protocol.AmendmentInvalid", 422, "The amendment needs an intent, a rationale, a summary of changes and at least one impacted element.");

    public static readonly KernelError AmendmentNotAllowed =
        new("K.Protocol.AmendmentNotAllowed", 422, "Only a forked protocol version carries an amendment.");

    public static readonly KernelError AttestationRejected =
        new("K.Protocol.AttestationRejected", 422, "The attestation does not approve or withdraw this exact content.");

    public static readonly KernelError UndeclaredImpactedElements =
        new("K.Protocol.UndeclaredImpactedElements", 422, "The amendment changes schedule or eligibility elements that are not listed in ImpactedElements (ADR-2475).");

    public static readonly KernelError SimulationReviewRequired =
        new("K.Protocol.SimulationReviewRequired", 409, "Approving a forked protocol amendment requires a verified Reviewed attestation over a saved SimulationReport artifact matching both the parent and amended protocol versions (K-PROT-2).");

    public static readonly KernelError ConformanceRejected =
        new("K.Protocol.ConformanceRejected", 422, "The protocol candidate failed mandatory conformance validation for the active context (CORE-FEAT-713).");

    public static readonly KernelError ConformanceContextMismatch =
        new("K.Protocol.ConformanceContextMismatch", 409, "The supplied conformance verdict does not match the exact candidate content or effective model, rule, vocabulary, and profile context (CORE-FEAT-713).");

    public static readonly KernelError ConformanceIndeterminate =
        new("K.Protocol.ConformanceIndeterminate", 503, "Mandatory conformance validation timed out, was unavailable, or produced an unusable report; no protocol revision was committed (CORE-FEAT-713).");
}
