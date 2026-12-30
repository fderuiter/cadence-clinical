using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;

namespace Cadence.Core.GxP.Security;

/// <summary>
/// Authoritative study database lock-readiness snapshot returned by Cadence Core's
/// <c>GET /api/v1/kernel/studies/{studyRef}/locks/readiness</c> evaluator.
/// </summary>
/// <param name="IsAvailable">True when Core responded authoritatively; false when Core was unreachable or refused the check (fail-closed).</param>
/// <param name="ReadyForLock">True only when Core reports zero blocking clinical items for database lock.</param>
/// <param name="OpenQueryCount">Unresolved data queries in Core.</param>
/// <param name="UnsignedFormCount">Unsigned eCRFs in Core.</param>
/// <param name="UnverifiedValueCount">Unverified source data verification (SDV) observations in Core.</param>
/// <param name="UnopenedVisitCount">Unopened scheduled visits in Core.</param>
/// <param name="MissingRequiredItemCount">Missing required eCRF items in Core.</param>
/// <param name="OpenErrorFindingCount">Open Error-severity validation findings in Core.</param>
/// <param name="ScreeningEnrollmentCount">Participant enrollments remaining in Screening disposition in Core.</param>
/// <param name="PendingScheduledVisitCount">Pending scheduled visits in Core.</param>
/// <param name="UnreviewedValueCount">Unreviewed observations awaiting SDR or medical review in Core.</param>
/// <param name="FailureReason">Optional diagnostic detail when <paramref name="IsAvailable"/> is false.</param>
public sealed record GxPKernelLockReadiness(
    bool IsAvailable,
    bool ReadyForLock,
    int OpenQueryCount,
    int UnsignedFormCount,
    int UnverifiedValueCount,
    int UnopenedVisitCount,
    int MissingRequiredItemCount,
    int OpenErrorFindingCount,
    int ScreeningEnrollmentCount,
    int PendingScheduledVisitCount = 0,
    int UnreviewedValueCount = 0,
    string? FailureReason = null);

/// <summary>
/// Result of delegating study hard-lock enforcement to Cadence Core's <c>POST /api/v1/kernel/locks</c> (<c>ApplyLock</c>).
/// </summary>
/// <param name="Succeeded">True when Core persisted the <c>Locked</c> assertion and minted the lock certificate.</param>
/// <param name="AlreadyLocked">True when the study is already locked in Core (<c>LOCK_ACTIVE</c>).</param>
/// <param name="LockRef">Core lock assertion NodeRef (<c>assertion:&lt;uuid&gt;</c>).</param>
/// <param name="AttestationRef">Core e-signature attestation NodeRef (<c>attestation:&lt;uuid&gt;</c>).</param>
/// <param name="CertificateId">Asymmetric <c>DatabaseLockCertificateRecord</c> identifier when emitted by Core.</param>
/// <param name="LockedAtUtc">UTC timestamp recorded by Core when the lock was applied.</param>
/// <param name="ErrorCode">Optional machine-readable error code when the lock was refused.</param>
/// <param name="Message">Human-readable outcome or refusal detail.</param>
public sealed record GxPKernelApplyLockResult(
    bool Succeeded,
    bool AlreadyLocked,
    string? LockRef,
    string? AttestationRef,
    string? CertificateId,
    DateTimeOffset? LockedAtUtc,
    string? ErrorCode,
    string? Message);

/// <summary>
/// Active study-level hard lock metadata returned by Cadence Core's lock records.
/// </summary>
/// <param name="IsAvailable">True when Core responded authoritatively; false when unavailable (fail-closed).</param>
/// <param name="IsLocked">True when an active study-wide <c>Locked</c> assertion is in force.</param>
/// <param name="LockRef">Core lock assertion NodeRef (<c>assertion:&lt;uuid&gt;</c>).</param>
/// <param name="CertificateId">Asymmetric <c>DatabaseLockCertificateRecord</c> identifier when minted by Core.</param>
/// <param name="CertificateSha256">Canonical SHA-256 fingerprint or payload digest of the lock certificate.</param> // deid-ignore
/// <param name="LockedAtUtc">Canonical UTC timestamp recorded by Core when the study lock was applied.</param>
/// <param name="FailureReason">Optional diagnostic detail when <paramref name="IsAvailable"/> is false.</param>
public sealed record GxPKernelActiveStudyLock(
    bool IsAvailable,
    bool IsLocked,
    string? LockRef,
    string? CertificateId,
    string? CertificateSha256, // deid-ignore
    DateTimeOffset? LockedAtUtc,
    string? FailureReason = null);

/// <summary>
/// Typed cross-module port through which product modules (such as Cadence Assure) query Core's authoritative
/// <c>LockReadinessEvaluator</c> and delegate study database lock enforcement to Core's <c>ApplyLock</c>.
/// </summary>
public interface IGxPKernelLockClient
{
    /// <summary>Queries Core's authoritative server-side database lock-readiness evaluator for a study.</summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study scope identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPKernelLockReadiness> GetLockReadinessAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);

    /// <summary>Delegates hard study lock enforcement (<c>LockKind.Locked</c>) to Core's <c>ApplyLock</c> endpoint.</summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study scope identifier.</param>
    /// <param name="reasonForChange">Mandatory 21 CFR Part 11 reason for applying the lock.</param>
    /// <param name="idempotencyKey">Command idempotency key forwarded to Core.</param>
    /// <param name="sigToken">Caller's single-use 60-second <c>X-Sig-Token</c> forwarded to Core.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPKernelApplyLockResult> ApplyStudyLockAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string reasonForChange,
        string idempotencyKey,
        string? sigToken,
        CancellationToken cancellationToken = default);

    /// <summary>Reads the active study-wide <c>Locked</c> assertion and lock certificate metadata from Core.</summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study scope identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPKernelActiveStudyLock> GetActiveStudyLockAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new GxPKernelActiveStudyLock(
            IsAvailable: false,
            IsLocked: false,
            LockRef: null,
            CertificateId: null,
            CertificateSha256: null, // deid-ignore
            LockedAtUtc: null,
            FailureReason: "Active study lock lookup is not implemented by this lock client."));
}

internal sealed class UnavailableKernelLockClient : IGxPKernelLockClient
{
    public Task<GxPKernelLockReadiness> GetLockReadinessAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new GxPKernelLockReadiness(
            IsAvailable: false,
            ReadyForLock: false,
            OpenQueryCount: 0,
            UnsignedFormCount: 0,
            UnverifiedValueCount: 0,
            UnopenedVisitCount: 0,
            MissingRequiredItemCount: 0,
            OpenErrorFindingCount: 0,
            ScreeningEnrollmentCount: 0,
            FailureReason: "Core lock-readiness service is unavailable (KERNEL_SERVICE_URL not configured)."));

    public Task<GxPKernelApplyLockResult> ApplyStudyLockAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string reasonForChange,
        string idempotencyKey,
        string? sigToken,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new GxPKernelApplyLockResult(
            Succeeded: false,
            AlreadyLocked: false,
            LockRef: null,
            AttestationRef: null,
            CertificateId: null,
            LockedAtUtc: null,
            ErrorCode: "KERNEL_LOCK_UNAVAILABLE",
            Message: "Core lock enforcement service is unavailable (KERNEL_SERVICE_URL not configured)."));

    public Task<GxPKernelActiveStudyLock> GetActiveStudyLockAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new GxPKernelActiveStudyLock(
            IsAvailable: false,
            IsLocked: false,
            LockRef: null,
            CertificateId: null,
            CertificateSha256: null, // deid-ignore
            LockedAtUtc: null,
            FailureReason: "Core lock certificate lookup is unavailable (KERNEL_SERVICE_URL not configured)."));
}
