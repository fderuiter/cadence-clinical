using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Assure.Quality;

/// <summary>
/// Scoped service delegating authoritative database lock-readiness evaluation and hard study lock
/// enforcement to Cadence Core while merging persisted Assure open CAPA blockers.
/// </summary>
public interface IAssureLockGovernanceService
{
    Task<LockReadinessSnapshot> EvaluateLockReadinessAsync(
        GxPCallerContext caller,
        LockReadinessRequest request,
        CancellationToken cancellationToken = default);

    Task<StudyLockEnforcementResult> LockStudyAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        string? sigToken = null,
        string? idempotencyKey = null,
        string? signatureTokenId = null,
        CancellationToken cancellationToken = default);

    Task<StudyLockEnforcementResult> CheckStudyWriteAllowedAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);
}

internal sealed class AssureLockGovernanceService(
    AssureDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<AssureDbContext> auditService,
    IGxPESignatureService signatureService,
    IGxPKernelLockClient kernelLockClient,
    IGxPClinicalWriteLock writeLock,
    IGxPEnrollmentService? enrollmentService = null) : IAssureLockGovernanceService
{
    private static readonly JsonSerializerOptions SnapshotJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly AssureDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AssureDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPKernelLockClient _kernelLockClient = kernelLockClient ?? throw new ArgumentNullException(nameof(kernelLockClient));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));
    private readonly IGxPEnrollmentService? _enrollmentService = enrollmentService;

    public async Task<LockReadinessSnapshot> EvaluateLockReadinessAsync(
        GxPCallerContext caller,
        LockReadinessRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        AssureValidation.ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        GxPKernelLockReadiness coreReadiness = await _kernelLockClient
            .GetLockReadinessAsync(request.TenantKey, request.StudyKey, cancellationToken)
            .ConfigureAwait(false);

        int openCapaCount = await _db.CapaRecords.AsNoTracking()
            .CountAsync(
                row => row.TenantId == request.TenantKey
                    && row.StudyKey == request.StudyKey
                    && row.Status != "Closed",
                cancellationToken)
            .ConfigureAwait(false);

        int enrollmentScreeningCount = _enrollmentService is null
            ? 0
            : await _enrollmentService
                .CountScreeningEnrollmentsAsync(request.TenantKey, request.StudyKey, cancellationToken)
                .ConfigureAwait(false);

        int effectiveScreeningCount = Math.Max(coreReadiness.ScreeningEnrollmentCount, enrollmentScreeningCount);
        List<LockBlockerItem> blockers = BuildAuthoritativeBlockers(coreReadiness, openCapaCount, effectiveScreeningCount);

        int readinessScore = Math.Max(0, 100 - (blockers.Count * 20));
        bool isLockReady = coreReadiness.IsAvailable && coreReadiness.ReadyForLock && blockers.Count == 0;
        DateTimeOffset nowUtc = _clock.UtcNow;
        Guid snapshotId = Guid.CreateVersion7();
        string reason = request.ReasonForChange.Trim();

        string payloadJson = JsonSerializer.Serialize(new
        {
            snapshot_id = snapshotId,
            study_key = request.StudyKey.Value,
            readiness_score_percent = readinessScore,
            is_lock_ready = isLockReady,
            blocker_count = blockers.Count,
            open_capa_count = openCapaCount,
            core_available = coreReadiness.IsAvailable,
            core_ready_for_lock = coreReadiness.ReadyForLock,
            screening_enrollments_count = effectiveScreeningCount,
        });

        AssureLockReadinessSnapshot stored = await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "EVALUATE_LOCK_READINESS",
                    nameof(AssureLockReadinessSnapshot),
                    snapshotId.ToString("D"),
                    reason,
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

            var entity = new AssureLockReadinessSnapshot
            {
                Id = snapshotId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                ReadinessScorePercent = readinessScore,
                IsLockReady = isLockReady,
                BlockersJson = JsonSerializer.Serialize(blockers, SnapshotJson),
                AuditBlockHash = auditEntry.BlockHash,
                EvaluatedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId.Trim(),
                ReasonForChange = reason,
                VersionIndex = 1,
            };

            _db.LockReadinessSnapshots.Add(entity);
            return entity;
        }, cancellationToken).ConfigureAwait(false);

        return new LockReadinessSnapshot(
            snapshotId,
            request.TenantKey,
            request.StudyKey,
            readinessScore,
            isLockReady,
            blockers,
            stored.AuditBlockHash,
            nowUtc);
    }

    public async Task<StudyLockEnforcementResult> LockStudyAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        string? sigToken = null,
        string? idempotencyKey = null,
        string? signatureTokenId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AssureValidation.ValidateCallerAndScope(caller, tenantKey, studyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(signerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);

        bool writable = await _writeLock
            .IsWritableAsync(studyKey.Value.ToString("D"), siteCode: null, subjectCode: null, cancellationToken)
            .ConfigureAwait(false);
        if (!writable)
        {
            return new StudyLockEnforcementResult(
                studyKey,
                IsLocked: true,
                WriteAllowed: false,
                ErrorCode: StudyLockActiveException.LockActiveCode,
                Message: "Study database lock is already active in Cadence Core.",
                SignatureReceiptId: null,
                LockedAtUtc: null);
        }

        int openCapaCount = await _db.CapaRecords.AsNoTracking()
            .CountAsync(
                row => row.TenantId == tenantKey
                    && row.StudyKey == studyKey
                    && row.Status != "Closed",
                cancellationToken)
            .ConfigureAwait(false);

        if (openCapaCount > 0)
        {
            return new StudyLockEnforcementResult(
                studyKey,
                IsLocked: false,
                WriteAllowed: true,
                ErrorCode: "LOCK_BLOCKERS_PRESENT",
                Message: $"Study cannot be locked while {openCapaCount} open CtQ-linked CAPA record(s) remain.",
                SignatureReceiptId: null,
                LockedAtUtc: null);
        }

        GxPKernelLockReadiness coreReadiness = await _kernelLockClient
            .GetLockReadinessAsync(tenantKey, studyKey, cancellationToken)
            .ConfigureAwait(false);
        int screeningCount = _enrollmentService is null
            ? 0
            : await _enrollmentService
                .CountScreeningEnrollmentsAsync(tenantKey, studyKey, cancellationToken)
                .ConfigureAwait(false);

        if (!coreReadiness.IsAvailable || !coreReadiness.ReadyForLock || screeningCount > 0)
        {
            return new StudyLockEnforcementResult(
                studyKey,
                IsLocked: false,
                WriteAllowed: true,
                ErrorCode: "LOCK_BLOCKERS_PRESENT",
                Message: coreReadiness.FailureReason
                    ?? "Study cannot be locked while Core database lock-readiness blockers remain.",
                SignatureReceiptId: null,
                LockedAtUtc: null);
        }

        string effectiveIdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey)
            ? $"assure-lock:{tenantKey.Value:D}:{studyKey.Value:D}:{_clock.UtcNow.ToUnixTimeMilliseconds()}"
            : idempotencyKey.Trim();
        string trimmedReason = reasonForChange.Trim();

        GxPKernelApplyLockResult coreLock = await _kernelLockClient
            .ApplyStudyLockAsync(tenantKey, studyKey, trimmedReason, effectiveIdempotencyKey, sigToken, cancellationToken)
            .ConfigureAwait(false);

        if (coreLock.AlreadyLocked)
        {
            return new StudyLockEnforcementResult(
                studyKey,
                IsLocked: true,
                WriteAllowed: false,
                ErrorCode: StudyLockActiveException.LockActiveCode,
                Message: coreLock.Message ?? "Study database lock is already active in Cadence Core.",
                SignatureReceiptId: coreLock.AttestationRef,
                LockedAtUtc: coreLock.LockedAtUtc);
        }

        if (!coreLock.Succeeded)
        {
            return new StudyLockEnforcementResult(
                studyKey,
                IsLocked: false,
                WriteAllowed: true,
                ErrorCode: coreLock.ErrorCode ?? "LOCK_BLOCKERS_PRESENT",
                Message: coreLock.Message ?? "Cadence Core refused the study database lock.",
                SignatureReceiptId: null,
                LockedAtUtc: null);
        }

        string lockDigest = AssureValidation.ComputeSha256(
            $"{tenantKey.Value:D}|{studyKey.Value:D}|LOCK|{coreLock.LockRef ?? string.Empty}|{coreLock.CertificateId ?? string.Empty}");
        string trimmedSignerDisplayName = signerDisplayName.Trim();

        GxPSignatureReceipt receipt = await _db.ExecuteGxPProductWriteAsync(_ =>
        {
            GxPSignatureReceipt signed = _signatureService.Sign(new GxPSignatureRequest(
                tenantKey,
                caller.ActorId,
                trimmedSignerDisplayName,
                "LOCK_STUDY_DATABASE",
                "AssureStudyLock",
                studyKey.Value.ToString("D"),
                1,
                lockDigest,
                trimmedReason,
                signatureTokenId));
            return Task.FromResult(signed);
        }, cancellationToken).ConfigureAwait(false);

        return new StudyLockEnforcementResult(
            studyKey,
            IsLocked: true,
            WriteAllowed: false,
            ErrorCode: null,
            Message: "Study database lock enforced in Cadence Core and bound to 21 CFR Part 11 e-signature.",
            SignatureReceiptId: coreLock.AttestationRef ?? receipt.SignatureId.ToString("D"),
            LockedAtUtc: coreLock.LockedAtUtc ?? receipt.SignedAtUtc);
    }

    public async Task<StudyLockEnforcementResult> CheckStudyWriteAllowedAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool writable = await _writeLock
            .IsWritableAsync(studyKey.Value.ToString("D"), siteCode: null, subjectCode: null, cancellationToken)
            .ConfigureAwait(false);

        if (!writable)
        {
            return new StudyLockEnforcementResult(
                studyKey,
                IsLocked: true,
                WriteAllowed: false,
                ErrorCode: StudyLockActiveException.LockActiveCode,
                Message: "Write refused because database lock is active for this study.",
                SignatureReceiptId: null,
                LockedAtUtc: null);
        }

        return new StudyLockEnforcementResult(
            studyKey,
            IsLocked: false,
            WriteAllowed: true,
            ErrorCode: null,
            Message: "Study is open for clinical writes.",
            SignatureReceiptId: null,
            LockedAtUtc: null);
    }

    private static List<LockBlockerItem> BuildAuthoritativeBlockers(
        GxPKernelLockReadiness core,
        int openCapaCount,
        int screeningCount)
    {
        var blockers = new List<LockBlockerItem>();
        if (!core.IsAvailable)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.CORE_READINESS_UNAVAILABLE",
                "CoreReadiness",
                1,
                core.FailureReason ?? "Core authoritative lock-readiness service could not be reached."));
            return blockers;
        }

        if (core.OpenQueryCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.OPEN_QUERIES",
                "Queries",
                core.OpenQueryCount,
                $"{core.OpenQueryCount} open data queries in Core must be resolved before database lock."));
        }

        if (core.UnsignedFormCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.UNSIGNED_CRFS",
                "Signatures",
                core.UnsignedFormCount,
                $"{core.UnsignedFormCount} eCRFs in Core require investigator e-signature before database lock."));
        }

        if (core.UnverifiedValueCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.PENDING_SDV",
                "SDV",
                core.UnverifiedValueCount,
                $"{core.UnverifiedValueCount} source data verification items in Core remain unverified."));
        }

        if (core.UnopenedVisitCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.UNOPENED_VISITS",
                "Visits",
                core.UnopenedVisitCount,
                $"{core.UnopenedVisitCount} scheduled visits in Core remain unopened."));
        }

        if (core.MissingRequiredItemCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.MISSING_REQUIRED_ITEMS",
                "Completeness",
                core.MissingRequiredItemCount,
                $"{core.MissingRequiredItemCount} required eCRF items in Core are missing."));
        }

        if (core.OpenErrorFindingCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.OPEN_ERROR_FINDINGS",
                "Validation",
                core.OpenErrorFindingCount,
                $"{core.OpenErrorFindingCount} Error-severity validation findings in Core remain open."));
        }

        if (screeningCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.SCREENING_ENROLLMENTS",
                "Enrollments",
                screeningCount,
                $"{screeningCount} participant enrollment(s) remain in Screening disposition in Core and must be resolved before final database lock."));
        }

        if (openCapaCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.OPEN_CAPAS",
                "CAPA",
                openCapaCount,
                $"{openCapaCount} open CtQ-linked CAPA records block database lock."));
        }

        if (!core.ReadyForLock && blockers.Count == 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.CORE_NOT_READY",
                "CoreReadiness",
                1,
                "Cadence Core reported that the study is not ready for database lock."));
        }

        return blockers;
    }
}
