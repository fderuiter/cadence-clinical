using System;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Http;

namespace Cadence.Platform.Host;

/// <summary>
/// In-process <see cref="IGxPKernelLockClient"/> backed by co-located Clinical Kernel <see cref="ILockRecords"/>
/// and <see cref="IKernelCommandSender"/> so <c>Cadence.Platform.Host</c> executes lock readiness, signed hard
/// locks, and lock certificate lookups without requiring a separate <c>KERNEL_SERVICE_URL</c> hop.
/// Fails closed on any missing or mismatched tenant scope, unknown study, missing step-up token, or unhandled error.
/// </summary>
internal sealed class LocalKernelLockClient(
    ILockRecords locks,
    IKernelCommandSender sender,
    ICurrentTenantAccessor tenantAccessor,
    IClock clock,
    IHttpContextAccessor? httpContextAccessor = null) : IGxPKernelLockClient
{
    private const string StepUpMethod = "gateway-step-up:v3";

    public async Task<GxPKernelLockReadiness> GetLockReadinessAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Unavailable("TenantKey and StudyKey must be non-empty.");
        }

        TenantId? resolvedTenant = await ResolveVerifiedTenantAsync(tenantKey, cancellationToken).ConfigureAwait(false);
        if (resolvedTenant is not { } tenant)
        {
            return Unavailable("Authenticated tenant scope could not be verified for Core lock readiness.");
        }

        try
        {
            StudyId studyId = StudyId.FromGuid(studyKey.Value);
            LockReadinessSnapshot? snapshot = await locks
                .ReadReadinessAsync(tenant, studyId, NodeRef.For(studyId), LockMilestone.FinalDatabaseLock, cancellationToken)
                .ConfigureAwait(false);
            if (snapshot is null)
            {
                return Unavailable($"Study '{studyKey}' was not found in Cadence Core.");
            }

            return new GxPKernelLockReadiness(
                IsAvailable: true,
                ReadyForLock: snapshot.ReadyForLock,
                OpenQueryCount: snapshot.OpenQueryCount,
                UnsignedFormCount: snapshot.UnsignedFormCount,
                UnverifiedValueCount: snapshot.UnverifiedValueCount,
                UnopenedVisitCount: snapshot.UnopenedVisitCount,
                MissingRequiredItemCount: snapshot.MissingRequiredItemCount,
                OpenErrorFindingCount: snapshot.OpenErrorFindingCount,
                ScreeningEnrollmentCount: snapshot.ScreeningEnrollmentCount,
                PendingScheduledVisitCount: snapshot.PendingScheduledVisitCount,
                UnreviewedValueCount: snapshot.UnreviewedValueCount);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Unavailable($"Core lock-readiness evaluation failed: {ex.Message}");
        }
    }

    public async Task<GxPKernelApplyLockResult> ApplyStudyLockAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string reasonForChange,
        string idempotencyKey,
        string? sigToken,
        CancellationToken cancellationToken = default)
    {
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Refused("INVALID_SCOPE", "TenantKey and StudyKey must be non-empty.");
        }

        if (string.IsNullOrWhiteSpace(reasonForChange))
        {
            return Refused("CHANGE_REASON_REQUIRED", "Supply a mandatory 21 CFR Part 11 reason for applying the study lock.");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Refused("IDEMPOTENCY_KEY_REQUIRED", "Supply a durable Idempotency-Key for study lock enforcement.");
        }

        TenantId? resolvedTenant = await ResolveVerifiedTenantAsync(tenantKey, cancellationToken).ConfigureAwait(false);
        if (resolvedTenant is not { } tenant)
        {
            return Refused("TENANT_SCOPE_UNAVAILABLE", "Authenticated tenant scope could not be verified for Core lock enforcement.");
        }

        JwtSecurityToken? verifiedToken = httpContextAccessor?.HttpContext?.VerifiedSigToken();
        if (verifiedToken is null && string.IsNullOrWhiteSpace(sigToken))
        {
            return Refused("ELECTRONIC_SIGNATURE_REQUIRED", "A verified single-use X-Sig-Token is required to apply a study database lock.");
        }

        DateTimeOffset authenticatedAt = verifiedToken is not null
            ? new DateTimeOffset(DateTime.SpecifyKind(verifiedToken.IssuedAt, DateTimeKind.Utc))
            : clock.UtcNow;

        StudyId studyId = StudyId.FromGuid(studyKey.Value);
        NodeRef studyNode = NodeRef.For(studyId);
        string trimmedReason = reasonForChange.Trim();
        string trimmedIdempotencyKey = idempotencyKey.Trim();

        try
        {
            LockApplyPrecheck precheck = await locks
                .PrecheckApplyAsync(tenant, studyId, studyNode, LockKind.Locked, LockMilestone.FinalDatabaseLock, cancellationToken)
                .ConfigureAwait(false);
            if (!precheck.ScopeExistsInStudy)
            {
                return Refused("STUDY_NOT_FOUND", $"Study '{studyKey}' was not found in Cadence Core.");
            }

            if (precheck.AlreadyLocked)
            {
                return new GxPKernelApplyLockResult(
                    Succeeded: false,
                    AlreadyLocked: true,
                    LockRef: null,
                    AttestationRef: null,
                    CertificateId: null,
                    LockedAtUtc: null,
                    ErrorCode: "LOCK_ACTIVE",
                    Message: "Study database lock is already active in Cadence Core.");
            }

            if (precheck.Readiness is { ReadyForLock: false })
            {
                return Refused("LOCK_BLOCKERS_PRESENT", "Core lock readiness reported unresolved clinical blockers.");
            }

            AssertionId lockId = AssertionId.FromGuid(DeriveDeterministicGuid(tenant, trimmedIdempotencyKey, "lock"));
            AttestationId attestationId = AttestationId.FromGuid(DeriveDeterministicGuid(tenant, trimmedIdempotencyKey, "attest"));

            CommandResult<LockState> applyResult = await sender.SendAsync(
                new ApplyLock(
                    tenant,
                    lockId,
                    studyId,
                    studyNode,
                    LockKind.Locked,
                    attestationId,
                    trimmedIdempotencyKey,
                    trimmedReason,
                    AttestationMeaning.Approved,
                    authenticatedAt,
                    StepUpMethod,
                    LockMilestone.FinalDatabaseLock),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (applyResult.Error is { } applyError)
            {
                bool alreadyLocked = string.Equals(applyError.Code, AssertionErrors.AlreadyLocked.Code, StringComparison.Ordinal);
                return new GxPKernelApplyLockResult(
                    Succeeded: false,
                    AlreadyLocked: alreadyLocked,
                    LockRef: null,
                    AttestationRef: null,
                    CertificateId: null,
                    LockedAtUtc: null,
                    ErrorCode: alreadyLocked ? "LOCK_ACTIVE" : applyError.Code,
                    Message: applyError.Message);
            }

            LockState state = applyResult.Value!;
            StudyLockEntry? recorded = await locks.FindAsync(tenant, state.LockId, cancellationToken).ConfigureAwait(false);
            string lockRef = NodeRef.For(recorded?.LockId ?? state.LockId).ToString();
            string attestationRef = NodeRef.For(recorded?.AttestationId ?? state.AttestationId).ToString();
            string? certificateId = recorded?.Certificate?.CertificateId ?? state.Certificate?.CertificateId;
            DateTimeOffset lockedAtUtc = recorded?.LockedAt ?? state.At;

            return new GxPKernelApplyLockResult(
                Succeeded: true,
                AlreadyLocked: false,
                LockRef: lockRef,
                AttestationRef: attestationRef,
                CertificateId: certificateId,
                LockedAtUtc: lockedAtUtc,
                ErrorCode: null,
                Message: "Study database lock enforced in Cadence Core.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Refused("KERNEL_LOCK_UNAVAILABLE", $"Core lock enforcement failed: {ex.Message}");
        }
    }

    public async Task<GxPKernelActiveStudyLock> GetActiveStudyLockAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return UnavailableActiveLock("TenantKey and StudyKey must be non-empty.");
        }

        TenantId? resolvedTenant = await ResolveVerifiedTenantAsync(tenantKey, cancellationToken).ConfigureAwait(false);
        if (resolvedTenant is not { } tenant)
        {
            return UnavailableActiveLock("Authenticated tenant scope could not be verified for Core lock lookup.");
        }

        try
        {
            StudyId studyId = StudyId.FromGuid(studyKey.Value);
            NodeRef studyNode = NodeRef.For(studyId);
            DateTimeOffset now = clock.UtcNow;
            StudyLockList? list = await locks
                .ListByStudyAsync(tenant, studyId, now, now, activeOnly: true, cancellationToken)
                .ConfigureAwait(false);
            if (list is null)
            {
                return UnavailableActiveLock($"Study '{studyKey}' was not found in Cadence Core.");
            }

            StudyLockEntry? activeStudyLock = list.Locks
                .Where(l => !l.Released && l.Kind == LockKind.Locked && l.Scope.Unversioned() == studyNode)
                .OrderByDescending(l => l.LockedAt)
                .FirstOrDefault();

            if (activeStudyLock is null)
            {
                return new GxPKernelActiveStudyLock(
                    IsAvailable: true,
                    IsLocked: false,
                    LockRef: null,
                    CertificateId: null,
                    CertificateSha256: null, // deid-ignore
                    LockedAtUtc: null);
            }

            string? certSha = !string.IsNullOrWhiteSpace(activeStudyLock.Certificate?.FingerprintSha256)
                ? activeStudyLock.Certificate.FingerprintSha256
                : activeStudyLock.Certificate?.PayloadSha256;

            return new GxPKernelActiveStudyLock(
                IsAvailable: true,
                IsLocked: true,
                LockRef: NodeRef.For(activeStudyLock.LockId).ToString(),
                CertificateId: activeStudyLock.Certificate?.CertificateId,
                CertificateSha256: certSha, // deid-ignore
                LockedAtUtc: activeStudyLock.LockedAt);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return UnavailableActiveLock($"Core active study lock lookup failed: {ex.Message}");
        }
    }

    private async Task<TenantId?> ResolveVerifiedTenantAsync(ClinicalTenantId requestedTenant, CancellationToken cancellationToken)
    {
        Guid? currentTenant = await tenantAccessor.GetCurrentTenantIdAsync(cancellationToken).ConfigureAwait(false);
        if (currentTenant is not { } tenantGuid || tenantGuid == Guid.Empty || tenantGuid != requestedTenant.Value)
        {
            return null;
        }

        return new TenantId(tenantGuid);
    }

    private static Guid DeriveDeterministicGuid(TenantId tenant, string idempotencyKey, string slot)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"cadence:lock:{tenant}:{slot}:{idempotencyKey}"));
        Span<byte> guidBytes = stackalloc byte[16];
        bytes.AsSpan(0, 16).CopyTo(guidBytes);
        return new Guid(guidBytes);
    }

    private static GxPKernelLockReadiness Unavailable(string reason) =>
        new(
            IsAvailable: false,
            ReadyForLock: false,
            OpenQueryCount: 0,
            UnsignedFormCount: 0,
            UnverifiedValueCount: 0,
            UnopenedVisitCount: 0,
            MissingRequiredItemCount: 0,
            OpenErrorFindingCount: 0,
            ScreeningEnrollmentCount: 0,
            FailureReason: reason);

    private static GxPKernelApplyLockResult Refused(string errorCode, string message) =>
        new(
            Succeeded: false,
            AlreadyLocked: false,
            LockRef: null,
            AttestationRef: null,
            CertificateId: null,
            LockedAtUtc: null,
            ErrorCode: errorCode,
            Message: message);

    private static GxPKernelActiveStudyLock UnavailableActiveLock(string reason) =>
        new(
            IsAvailable: false,
            IsLocked: false,
            LockRef: null,
            CertificateId: null,
            CertificateSha256: null, // deid-ignore
            LockedAtUtc: null,
            FailureReason: reason);
}
