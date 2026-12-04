using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;

namespace Cadence.Products.Assure.Quality;

/// <summary>
/// ICH E6(R3) Critical-to-Quality governance, CAPA linkage, live DB lock-readiness scoring,
/// study lock enforcement, and Merkle-verified inspection evidence binder service for Cadence Assure.
/// </summary>
public sealed class AssureQualityService(
    IGxPClock clock,
    IGxPMerkleAuditService auditService,
    IGxPESignatureService signatureService,
    IGxPEnrollmentService? enrollmentService = null) : IAssureQualityService
{
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPEnrollmentService? _enrollmentService = enrollmentService;
    private readonly AssureQualityStore _store = new();

    /// <inheritdoc />
    public Task<CtqFactorSummary> RegisterCtqFactorAsync(
        GxPCallerContext caller,
        CtqFactorRegistration request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateCallerAndScope(caller, request?.TenantKey ?? default, request?.StudyKey ?? default);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FactorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RiskLevel);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ToleranceLimit);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        string key = AssureQualityStore.StudyKey(request.TenantKey, request.StudyKey);
        lock (_store.GetGate(key))
        {
            _store.ThrowIfLocked(key, request.StudyKey);

            Guid factorId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;
            string code = request.FactorCode.Trim();
            string title = request.Title.Trim();
            string risk = request.RiskLevel.Trim();
            string tolerance = request.ToleranceLimit.Trim();

            string payloadJson = JsonSerializer.Serialize(new
            {
                factor_id = factorId,
                study_key = request.StudyKey.Value,
                factor_code = code,
                title,
                risk_level = risk,
                tolerance_limit = tolerance,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                "CREATE",
                "AssureCtqFactor",
                factorId.ToString("D"),
                request.ReasonForChange.Trim(),
                payloadJson,
                nowUtc));

            var summary = new CtqFactorSummary(
                factorId, request.TenantKey, request.StudyKey, code, title, risk, tolerance, auditEntry.BlockHash, nowUtc);
            _store.AddCtqFactor(key, summary);
            return Task.FromResult(summary);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CtqFactorSummary>> ListCtqFactorsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<CtqFactorSummary>>([]);
        }

        string key = AssureQualityStore.StudyKey(tenantKey, studyKey);
        lock (_store.GetGate(key))
        {
            return Task.FromResult(_store.GetCtqFactors(key));
        }
    }

    /// <inheritdoc />
    public Task<AssureCapaSummary> OpenCapaAsync(
        GxPCallerContext caller,
        AssureCapaRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateCallerAndScope(caller, request?.TenantKey ?? default, request?.StudyKey ?? default);
        ArgumentNullException.ThrowIfNull(request);
        if (request.CtqFactorId == Guid.Empty)
        {
            throw new ArgumentException("CtqFactorId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.CapaCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Severity);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Summary);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        string key = AssureQualityStore.StudyKey(request.TenantKey, request.StudyKey);
        lock (_store.GetGate(key))
        {
            _store.ThrowIfLocked(key, request.StudyKey);

            if (!_store.HasCtqFactor(key, request.CtqFactorId))
            {
                throw new InvalidOperationException(
                    $"CtQ factor '{request.CtqFactorId:D}' was not found for study '{request.StudyKey}'.");
            }

            Guid capaId = Guid.CreateVersion7();
            DateTimeOffset nowUtc = _clock.UtcNow;
            string capaCode = request.CapaCode.Trim();
            string severity = request.Severity.Trim();
            string description = request.Summary.Trim();

            string payloadJson = JsonSerializer.Serialize(new
            {
                capa_id = capaId,
                study_key = request.StudyKey.Value,
                ctq_factor_id = request.CtqFactorId,
                capa_code = capaCode,
                severity,
                status = "Open",
                summary = description,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                "OPEN_CAPA",
                "AssureCapaRecord",
                capaId.ToString("D"),
                request.ReasonForChange.Trim(),
                payloadJson,
                nowUtc));

            var summary = new AssureCapaSummary(
                capaId, request.TenantKey, request.StudyKey, request.CtqFactorId, capaCode, severity, "Open",
                description, auditEntry.BlockHash, nowUtc, null);
            _store.AddCapa(key, summary);
            return Task.FromResult(summary);
        }
    }

    /// <inheritdoc />
    public Task<AssureCapaSummary> CloseCapaAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid capaId,
        string resolutionReason,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateCallerAndScope(caller, tenantKey, studyKey);
        if (capaId == Guid.Empty)
        {
            throw new ArgumentException("CapaId must be non-empty.", nameof(capaId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(resolutionReason);

        string key = AssureQualityStore.StudyKey(tenantKey, studyKey);
        lock (_store.GetGate(key))
        {
            _store.ThrowIfLocked(key, studyKey);

            DateTimeOffset nowUtc = _clock.UtcNow;
            AssureCapaSummary closed = _store.UpdateCapa(key, capaId, existing =>
            {
                string payloadJson = JsonSerializer.Serialize(new
                {
                    capa_id = existing.CapaId,
                    study_key = studyKey.Value,
                    ctq_factor_id = existing.CtqFactorId,
                    capa_code = existing.CapaCode,
                    status = "Closed",
                    closed_at_utc = nowUtc,
                });

                GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                    tenantKey,
                    caller.ActorId,
                    "CLOSE_CAPA",
                    "AssureCapaRecord",
                    existing.CapaId.ToString("D"),
                    resolutionReason.Trim(),
                    payloadJson,
                    nowUtc));

                return existing with
                {
                    Status = "Closed",
                    AuditBlockHash = auditEntry.BlockHash,
                    ClosedAtUtc = nowUtc,
                };
            });

            return Task.FromResult(closed);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AssureCapaSummary>> ListCapasAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<AssureCapaSummary>>([]);
        }

        string key = AssureQualityStore.StudyKey(tenantKey, studyKey);
        lock (_store.GetGate(key))
        {
            return Task.FromResult(_store.GetCapas(key));
        }
    }

    /// <inheritdoc />
    public async Task<LockReadinessSnapshot> EvaluateLockReadinessAsync(
        GxPCallerContext caller,
        LockReadinessRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateCallerAndScope(caller, request?.TenantKey ?? default, request?.StudyKey ?? default);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfNegative(request.OpenQueriesCount);
        ArgumentOutOfRangeException.ThrowIfNegative(request.UnsignedCrfsCount);
        ArgumentOutOfRangeException.ThrowIfNegative(request.PendingSdvItemsCount);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        int screeningCount = _enrollmentService is null
            ? 0
            : await _enrollmentService
                .CountScreeningEnrollmentsAsync(request.TenantKey, request.StudyKey, cancellationToken)
                .ConfigureAwait(false);

        string key = AssureQualityStore.StudyKey(request.TenantKey, request.StudyKey);
        lock (_store.GetGate(key))
        {
            List<LockBlockerItem> blockers = BuildBlockers(request, _store.CountOpenCapas(key), screeningCount);
            int readinessScore = Math.Max(0, 100 - (blockers.Count * 25));
            bool isLockReady = blockers.Count == 0;
            DateTimeOffset nowUtc = _clock.UtcNow;
            Guid snapshotId = Guid.CreateVersion7();

            string payloadJson = JsonSerializer.Serialize(new
            {
                snapshot_id = snapshotId,
                study_key = request.StudyKey.Value,
                readiness_score_percent = readinessScore,
                is_lock_ready = isLockReady,
                blocker_count = blockers.Count,
                screening_enrollments_count = screeningCount,
            });

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                "EVALUATE_LOCK_READINESS",
                "AssureLockReadinessSnapshot",
                snapshotId.ToString("D"),
                request.ReasonForChange.Trim(),
                payloadJson,
                nowUtc));

            var snapshot = new LockReadinessSnapshot(
                snapshotId, request.TenantKey, request.StudyKey, readinessScore, isLockReady, blockers, auditEntry.BlockHash, nowUtc);
            _store.SetLatestReadiness(key, snapshot);
            return snapshot;
        }
    }

    /// <inheritdoc />
    public Task<StudyLockEnforcementResult> LockStudyAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateCallerAndScope(caller, tenantKey, studyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(signerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);

        string key = AssureQualityStore.StudyKey(tenantKey, studyKey);
        lock (_store.GetGate(key))
        {
            if (_store.TryGetLock(key, out AssureQualityStore.StudyLockRecord? existingLock) && existingLock is not null)
            {
                return Task.FromResult(new StudyLockEnforcementResult(
                    studyKey, true, false, StudyLockActiveException.LockActiveCode,
                    "Study database lock is already active.", existingLock.SignatureReceiptId, existingLock.LockedAtUtc));
            }

            bool readinessClear = _store.TryGetLatestReadiness(key, out LockReadinessSnapshot? readiness)
                && readiness is not null
                && readiness.IsLockReady
                && _store.CountOpenCapas(key) == 0;

            if (!readinessClear)
            {
                return Task.FromResult(new StudyLockEnforcementResult(
                    studyKey, false, true, "LOCK_BLOCKERS_PRESENT",
                    "Study cannot be locked while database lock readiness blockers or open CAPAs remain.", null, null));
            }

            string lockDigest = ComputeSha256($"{tenantKey.Value:D}|{studyKey.Value:D}|LOCK|{readiness!.SnapshotId:D}");
            GxPSignatureReceipt receipt = _signatureService.Sign(new GxPSignatureRequest(
                tenantKey, caller.ActorId, signerDisplayName.Trim(), "LOCK_STUDY_DATABASE",
                "AssureStudyLock", studyKey.Value.ToString("D"), 1, lockDigest, reasonForChange.Trim()));

            var lockRecord = new AssureQualityStore.StudyLockRecord(receipt.SignatureId.ToString("D"), receipt.SignedAtUtc);
            _store.SetLock(key, lockRecord);

            return Task.FromResult(new StudyLockEnforcementResult(
                studyKey, true, false, null,
                "Study database lock enforced and bound to 21 CFR Part 11 e-signature.",
                lockRecord.SignatureReceiptId, lockRecord.LockedAtUtc));
        }
    }

    /// <inheritdoc />
    public Task<StudyLockEnforcementResult> CheckStudyWriteAllowedAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string key = AssureQualityStore.StudyKey(tenantKey, studyKey);
        if (_store.TryGetLock(key, out AssureQualityStore.StudyLockRecord? lockRecord) && lockRecord is not null)
        {
            return Task.FromResult(new StudyLockEnforcementResult(
                studyKey, true, false, StudyLockActiveException.LockActiveCode,
                "Write refused because database lock is active for this study.",
                lockRecord.SignatureReceiptId, lockRecord.LockedAtUtc));
        }

        return Task.FromResult(new StudyLockEnforcementResult(
            studyKey, false, true, null, "Study is open for clinical writes.", null, null));
    }

    /// <inheritdoc />
    public Task<InspectionEvidenceBinder> AssembleInspectionBinderAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateCallerAndScope(caller, tenantKey, studyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(signerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);

        string key = AssureQualityStore.StudyKey(tenantKey, studyKey);
        lock (_store.GetGate(key))
        {
            IReadOnlyList<CtqFactorSummary> factors = _store.GetCtqFactors(key);
            IReadOnlyList<AssureCapaSummary> capas = _store.GetCapas(key);
            int openCapas = _store.CountOpenCapas(key);
            bool isLocked = _store.IsLocked(key);

            GxPAuditVerificationResult chainVerification = _auditService.VerifyChain(tenantKey);
            string binderDigest = ComputeSha256(JsonSerializer.Serialize(new
            {
                tenant_key = tenantKey.Value,
                study_key = studyKey.Value,
                ctq_codes = factors.Select(static f => f.FactorCode).OrderBy(static x => x, StringComparer.Ordinal).ToArray(),
                capa_codes = capas.Select(static c => $"{c.CapaCode}:{c.Status}").OrderBy(static x => x, StringComparer.Ordinal).ToArray(),
                is_study_locked = isLocked,
                merkle_valid = chainVerification.IsValid,
                verified_audit_entries = chainVerification.VerifiedCount,
            }));

            Guid binderId = Guid.CreateVersion7();
            GxPSignatureReceipt receipt = _signatureService.Sign(new GxPSignatureRequest(
                tenantKey, caller.ActorId, signerDisplayName.Trim(), "ATTEST_INSPECTION_BINDER",
                "AssureInspectionBinder", binderId.ToString("D"), 1, binderDigest, reasonForChange.Trim()));

            GxPAuditVerificationResult postSign = _auditService.VerifyChain(tenantKey);
            return Task.FromResult(new InspectionEvidenceBinder(
                binderId, tenantKey, studyKey, factors.Count, capas.Count, openCapas, isLocked,
                postSign.IsValid, postSign.VerifiedCount, binderDigest,
                receipt.SignatureId.ToString("D"), receipt.SignatureHash, receipt.SignedAtUtc));
        }
    }

    private static List<LockBlockerItem> BuildBlockers(LockReadinessRequest request, int openCapaCount, int screeningCount)
    {
        var blockers = new List<LockBlockerItem>();
        if (request.OpenQueriesCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.OPEN_QUERIES", "Queries", request.OpenQueriesCount,
                $"{request.OpenQueriesCount} open data queries must be resolved before database lock."));
        }

        if (request.UnsignedCrfsCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.UNSIGNED_CRFS", "Signatures", request.UnsignedCrfsCount,
                $"{request.UnsignedCrfsCount} eCRFs require investigator e-signature before database lock."));
        }

        if (request.PendingSdvItemsCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.PENDING_SDV", "SDV", request.PendingSdvItemsCount,
                $"{request.PendingSdvItemsCount} source data verification items remain pending."));
        }

        if (openCapaCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.OPEN_CAPAS", "CAPA", openCapaCount,
                $"{openCapaCount} open CtQ-linked CAPA records block database lock."));
        }

        if (screeningCount > 0)
        {
            blockers.Add(new LockBlockerItem(
                "ASSURE.SCREENING_ENROLLMENTS", "Enrollments", screeningCount,
                $"{screeningCount} participant enrollment(s) remain in Screening disposition in Core and must be resolved before final database lock."));
        }

        return blockers;
    }

    private static void ValidateCallerAndScope(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Caller must carry a non-empty authenticated ActorId and never 'system'.", nameof(caller));
        }

        if (tenantKey.IsEmpty)
        {
            throw new ArgumentException("TenantKey must be non-empty.", nameof(tenantKey));
        }

        if (studyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(studyKey));
        }

        if (caller.TenantId != tenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the requested Assure tenant.");
        }
    }

    private static string ComputeSha256(string input)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash);
    }
}
