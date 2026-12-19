using System;
using System.Collections.Generic;

using Cadence.Kernel.Authorization;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Trust;

namespace Cadence.Kernel.Commands;

/// <summary>
/// Applies a <see cref="LockKind.Locked"/> or <see cref="LockKind.Frozen"/> lock at a scope of a study (spec §10.5,
/// ADR-2621): the study itself (database lock), a study site, a participant enrollment, a form instance or one
/// observation. While it holds, no observation in the scope is recorded or corrected. Records an
/// <c>Approved</c> or <c>Responsibility</c> attestation over <see cref="LockStatement.Apply"/> atomically when inline
/// step-up credentials are supplied, or verifies a pre-recorded <c>AttestationId</c>.
/// </summary>
/// <remarks>
/// <para><c>AssertionId</c>: The id of the lock, chosen before signing, since the attestation names it.</para>
/// <para><c>StudyId</c>: The study the scope belongs to; the command is authorized against it.</para>
/// <para><c>Scope</c>: The study, study site, enrollment, form instance or observation to lock, without a version.</para>
/// <para><c>Meaning</c>, <c>AuthenticatedAt</c> and <c>Method</c>: Optional step-up signature inputs recorded atomically inside the lock transaction.</para>
/// </remarks>
[KernelCapability("lock.apply", VerbClass.Approve, Resource = nameof(ApplyLock.StudyId))]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists))]
[RaisesKernelErrors(
    typeof(AssertionErrors),
    nameof(AssertionErrors.ScopeInvalid),
    nameof(AssertionErrors.ScopeUnknown),
    nameof(AssertionErrors.AlreadyLocked),
    nameof(AssertionErrors.ScopeNotReady),
    nameof(AssertionErrors.AttestationRejected))]
[RaisesKernelErrors(
    typeof(TrustErrors),
    nameof(TrustErrors.PersonRequired),
    nameof(TrustErrors.MethodRequired),
    nameof(TrustErrors.AuthenticationStale))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
[BaselineKernelCommand]
public sealed record ApplyLock(
    TenantId TenantId,
    AssertionId AssertionId,
    StudyId StudyId,
    NodeRef Scope,
    LockKind Kind,
    AttestationId AttestationId,
    string IdempotencyKey,
    string ReasonForChange,
    AttestationMeaning? Meaning = null,
    DateTimeOffset? AuthenticatedAt = null,
    string? Method = null,
    LockMilestone Milestone = LockMilestone.InterimCut) : ICommand<LockState>;

/// <summary>
/// Releases a lock (spec §10.5): a retracting Assertion with its own reason and attestation, recording an
/// <c>Approved</c> or <c>Responsibility</c> attestation over <see cref="LockStatement.Release"/> atomically when inline
/// step-up credentials are supplied, or verifying a pre-recorded <c>AttestationId</c>.
/// </summary>
/// <remarks>
/// <para><c>AssertionId</c>: The id of the release, chosen before signing.</para>
/// <para><c>LockId</c>: The lock to release.</para>
/// <para><c>Meaning</c>, <c>AuthenticatedAt</c> and <c>Method</c>: Optional step-up signature inputs recorded atomically inside the release transaction.</para>
/// </remarks>
[KernelCapability("lock.release", VerbClass.Approve, Resource = nameof(ReleaseLock.StudyId))]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists), nameof(KernelErrors.NotFound))]
[RaisesKernelErrors(
    typeof(AssertionErrors),
    nameof(AssertionErrors.AlreadyRetracted),
    nameof(AssertionErrors.AttestationRejected),
    nameof(AssertionErrors.SelfReleaseDenied),
    nameof(AssertionErrors.Locked))]
[RaisesKernelErrors(
    typeof(TrustErrors),
    nameof(TrustErrors.PersonRequired),
    nameof(TrustErrors.MethodRequired),
    nameof(TrustErrors.AuthenticationStale))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
[BaselineKernelCommand]
public sealed record ReleaseLock(
    TenantId TenantId,
    AssertionId AssertionId,
    StudyId StudyId,
    AssertionId LockId,
    AttestationId AttestationId,
    string IdempotencyKey,
    string ReasonForChange,
    AttestationMeaning? Meaning = null,
    DateTimeOffset? AuthenticatedAt = null,
    string? Method = null) : ICommand<LockState>;

/// <summary>
/// Verifies one revision of an observation's value against source (SDV, spec §8.2). It targets
/// <c>(ObservationId, Revision)</c>, so a later correction is not verified (ADR-2621). Refused when the revision is
/// not the current one, when an open query holds on the observation, when the revision is already verified, or when a
/// <see cref="LockKind.Locked"/> lock covers the observation.
/// </summary>
[KernelCapability("observation.verify", VerbClass.Execute, Resource = nameof(VerifyObservation.EnrollmentId))]
[KernelProductFamily(ProductFamily.Capture)]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists), nameof(KernelErrors.NotFound))]
[RaisesKernelErrors(
    typeof(AssertionErrors),
    nameof(AssertionErrors.RevisionStale),
    nameof(AssertionErrors.QueryOpen),
    nameof(AssertionErrors.AlreadyVerified),
    nameof(AssertionErrors.Locked))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record VerifyObservation(
    TenantId TenantId,
    AssertionId AssertionId,
    EnrollmentId EnrollmentId,
    ObservationId ObservationId,
    int Revision,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<AssertionState>;

/// <summary>
/// Records medical or source data review (<see cref="AssertionKind.Reviewed"/>, SDR, spec §8.2) for one revision of an
/// observation's value. Targets <c>(ObservationId, Revision)</c>, so a later correction supersedes the review (ADR-2621).
/// Refused when the revision is not the current one, when an open query holds on the observation, when the revision is
/// already reviewed, or when a <see cref="LockKind.Locked"/> lock covers the observation.
/// </summary>
[KernelCapability("observation.review", VerbClass.Execute, Resource = nameof(ReviewObservation.EnrollmentId))]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists), nameof(KernelErrors.NotFound))]
[RaisesKernelErrors(
    typeof(AssertionErrors),
    nameof(AssertionErrors.RevisionStale),
    nameof(AssertionErrors.QueryOpen),
    nameof(AssertionErrors.AlreadyReviewed),
    nameof(AssertionErrors.Locked))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record ReviewObservation(
    TenantId TenantId,
    AssertionId AssertionId,
    EnrollmentId EnrollmentId,
    ObservationId ObservationId,
    int Revision,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<AssertionState>;

/// <summary>
/// Raises a query about an observation (spec §8.2). It names the <c>ObservationId</c> and records the revision judged
/// (<c>TargetRevision</c>, defaulting to the observation's current revision), staying open across corrections until it
/// is retracted. Service-account forwarders may supply <c>AssertedBy</c> to preserve the originating actor.
/// Refused when a <see cref="LockKind.Locked"/> lock covers the observation.
/// </summary>
[KernelCapability("observation.query", VerbClass.Execute, Resource = nameof(RaiseQuery.EnrollmentId))]
[KernelProductFamily(ProductFamily.Capture)]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists), nameof(KernelErrors.NotFound))]
[RaisesKernelErrors(
    typeof(AssertionErrors),
    nameof(AssertionErrors.RevisionStale),
    nameof(AssertionErrors.TextInvalid),
    nameof(AssertionErrors.Locked))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record RaiseQuery(
    TenantId TenantId,
    AssertionId AssertionId,
    EnrollmentId EnrollmentId,
    ObservationId ObservationId,
    string Text,
    string IdempotencyKey,
    string ReasonForChange,
    int? Revision = null,
    string? AssertedBy = null) : ICommand<AssertionState>;

/// <summary>
/// Answers an open query (spec §8.2). Service-account forwarders may supply <c>AssertedBy</c> and <c>Revision</c> to
/// preserve the originating actor and value revision. Refused when the query is closed or a lock covers its observation.
/// </summary>
[KernelCapability("observation.query.answer", VerbClass.Execute, Resource = nameof(AnswerQuery.EnrollmentId))]
[KernelProductFamily(ProductFamily.Capture)]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists), nameof(KernelErrors.NotFound))]
[RaisesKernelErrors(
    typeof(AssertionErrors),
    nameof(AssertionErrors.RevisionStale),
    nameof(AssertionErrors.TextInvalid),
    nameof(AssertionErrors.NotAQuery),
    nameof(AssertionErrors.AlreadyRetracted),
    nameof(AssertionErrors.Locked))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record AnswerQuery(
    TenantId TenantId,
    AssertionId AssertionId,
    EnrollmentId EnrollmentId,
    AssertionId QueryId,
    string Text,
    string IdempotencyKey,
    string ReasonForChange,
    int? Revision = null,
    string? AssertedBy = null) : ICommand<AssertionState>;

/// <summary>
/// Retracts an assertion about an observation (spec §8.2): withdraws a verification, review or answer, or closes a query.
/// Service-account forwarders may supply <c>AssertedBy</c> to preserve the originating actor.
/// The retracted assertion stays readable. Locks are released with <see cref="ReleaseLock"/> instead.
/// </summary>
[KernelCapability("assertion.retract", VerbClass.Execute, Resource = nameof(RetractAssertion.EnrollmentId))]
[KernelProductFamily(ProductFamily.Capture)]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists), nameof(KernelErrors.NotFound))]
[RaisesKernelErrors(
    typeof(AssertionErrors),
    nameof(AssertionErrors.AlreadyRetracted),
    nameof(AssertionErrors.NotRetractable),
    nameof(AssertionErrors.Locked))]
[NoValidator(NoValidatorAttribute.HandlerChecksInputs)]
public sealed record RetractAssertion(
    TenantId TenantId,
    AssertionId AssertionId,
    EnrollmentId EnrollmentId,
    AssertionId RetractedId,
    string IdempotencyKey,
    string ReasonForChange,
    string? AssertedBy = null) : ICommand<AssertionState>;

/// <summary>An assertion after a command.</summary>
/// <remarks>
/// <para><c>Target</c>: What it is about: an observation, another assertion, or a lock scope.</para>
/// <para><c>Revision</c>: For a judgement of a value, the revision judged.</para>
/// <para><c>Retracts</c>: The assertion it retracts, if it is a retraction.</para>
/// </remarks>
public sealed record AssertionState(
    AssertionId AssertionId,
    AssertionKind Kind,
    NodeRef Target,
    int? Revision,
    AssertionId? Retracts,
    DateTimeOffset AssertedAt,
    string AssertedBy);

/// <summary>A lock after <see cref="ApplyLock"/>, or its release after <see cref="ReleaseLock"/>.</summary>
/// <remarks>
/// <para><c>LockId</c>: The lock.</para>
/// <para><c>Released</c>: True after <see cref="ReleaseLock"/>.</para>
/// </remarks>
public sealed record LockState(
    AssertionId LockId,
    LockKind Kind,
    NodeRef Scope,
    AttestationId AttestationId,
    bool Released,
    DateTimeOffset At,
    string By,
    LockMilestone Milestone = LockMilestone.InterimCut,
    DatabaseLockCertificateRecord? Certificate = null);

/// <summary>Errors raised by the assertion and lock commands (spec §8.2, §10.5, ADR-2621).</summary>
public static class AssertionErrors
{
    public static readonly KernelError ScopeInvalid =
        new("K.Assertion.ScopeInvalid", 422, "A lock scope is a study, study site, enrollment or observation, named without a version.");

    public static readonly KernelError ScopeUnknown =
        new("K.Assertion.ScopeUnknown", 404, "The lock scope does not exist in this study.");

    public static readonly KernelError AlreadyLocked =
        new("K.Assertion.AlreadyLocked", 409, "A lock of this kind already holds at this scope.");

    public static readonly KernelError ScopeNotReady =
        new("K.Assertion.ScopeNotReady", 409, "The lock scope has open queries, missing required items, or unresolved Error validation findings that must be resolved before locking.");

    public static readonly KernelError AlreadyRetracted =
        new("K.Assertion.AlreadyRetracted", 409, "The assertion is already retracted.");

    public static readonly KernelError NotRetractable =
        new("K.Assertion.NotRetractable", 422, "Only a verification, review, query or answer about an observation is retracted this way; release a lock instead.");

    public static readonly KernelError NotAQuery =
        new("K.Assertion.NotAQuery", 422, "The assertion answered is not a query.");

    public static readonly KernelError RevisionStale =
        new("K.Assertion.RevisionStale", 409, "The revision is not the observation's current one; reload it and judge the current value.");

    public static readonly KernelError QueryOpen =
        new("K.Assertion.QueryOpen", 409, "An open query holds on this observation; resolve and close the query before source data verification or review.");

    public static readonly KernelError AlreadyVerified =
        new("K.Assertion.AlreadyVerified", 409, "This observation revision is already verified against source.");

    public static readonly KernelError AlreadyReviewed =
        new("K.Assertion.AlreadyReviewed", 409, "This observation revision has already completed medical or source data review.");

    public static readonly KernelError SelfReleaseDenied =
        new("K.Assertion.SelfReleaseDenied", 409, "A lock cannot be released by the same actor who applied it; an independent authorized signer must release the lock.");

    public static readonly KernelError TextInvalid =
        new("K.Assertion.TextInvalid", 422, $"The text is required and at most {AssertionText.MaxLength} characters.");

    public static readonly KernelError Locked =
        new("K.Assertion.Locked", 423, "A lock covers the observation; nothing more is asserted about it.");

    public static readonly KernelError AttestationRejected =
        new("K.Assertion.AttestationRejected", 422, "The attestation does not sign this lock statement.");

    /// <summary>Every assertion error, for the API's documented problem set.</summary>
    public static IReadOnlyList<KernelError> All { get; } =
    [
        ScopeInvalid,
        ScopeUnknown,
        AlreadyLocked,
        ScopeNotReady,
        AlreadyRetracted,
        NotRetractable,
        NotAQuery,
        RevisionStale,
        QueryOpen,
        AlreadyVerified,
        AlreadyReviewed,
        SelfReleaseDenied,
        TextInvalid,
        Locked,
        AttestationRejected,
    ];
}
