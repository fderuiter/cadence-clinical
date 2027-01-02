using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Assure.Disposition;

/// <summary>
/// Scoped service implementing <c>bc-09-release-disposition</c> (<c>ASSU-FEAT-768</c> and <c>ASSU-FEAT-769</c>):
/// records signed residual-risk dispositions and deterministically withholds release approval when
/// control evidence is missing, required activities are unsatisfied, or open CAPA/Severe KRI blockers remain.
/// </summary>
internal sealed class AssureReleaseDispositionService(
    AssureDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<AssureDbContext> auditService,
    IGxPESignatureService signatureService,
    IGxPClinicalWriteLock writeLock) : IAssureReleaseDispositionService
{
    private readonly AssureDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AssureDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));

    public Task<ReleaseDispositionSummary> RecordDispositionAsync(
        GxPCallerContext caller,
        ReleaseDispositionRequest request,
        string signerDisplayName,
        CancellationToken cancellationToken = default) =>
        RecordDispositionAsync(caller, request, signerDisplayName, signatureTokenId: null, cancellationToken);

    public async Task<ReleaseDispositionSummary> RecordDispositionAsync(
        GxPCallerContext caller,
        ReleaseDispositionRequest request,
        string signerDisplayName,
        string? signatureTokenId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        AssureValidation.ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.UseRevision);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RiskLevel);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ResidualRiskRationale);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);
        ArgumentException.ThrowIfNullOrWhiteSpace(signerDisplayName);
        await EnsureStudyWritableAsync(request.StudyKey, cancellationToken).ConfigureAwait(false);

        int openBlockingCapas = await _db.CapaRecords.AsNoTracking()
            .CountAsync(
                r => r.TenantId == request.TenantKey
                    && r.StudyKey == request.StudyKey
                    && r.Status != "Closed",
                cancellationToken)
            .ConfigureAwait(false);

        int unresolvedSevereKris = await CountUnresolvedSevereKrisAsync(
            request.TenantKey,
            request.StudyKey,
            request.LinkedKriEvaluationIds,
            cancellationToken).ConfigureAwait(false);

        (string status, bool approved, string? basis) = DetermineDispositionOutcome(
            request,
            openBlockingCapas,
            unresolvedSevereKris);

        Guid dispositionId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string useRevision = request.UseRevision.Trim();
        string riskLevel = request.RiskLevel.Trim();
        string rationale = request.ResidualRiskRationale.Trim();
        string reason = request.ReasonForChange.Trim();
        string approver = signerDisplayName.Trim();
        string? controlEvidence = string.IsNullOrWhiteSpace(request.ControlEvidenceSummary)
            ? null
            : request.ControlEvidenceSummary.Trim();
        string linkedEvidenceJson = JsonSerializer.Serialize(new
        {
            linked_capa_ids = request.LinkedCapaIds ?? [],
            linked_kri_evaluation_ids = request.LinkedKriEvaluationIds ?? [],
        });
        string digest = AssureValidation.ComputeSha256(
            $"{request.TenantKey.Value:D}|{request.StudyKey.Value:D}|{useRevision}|{status}|{rationale}");

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            string? signatureReceiptId = null;
            string? boundSignatureTokenId = null;
            if (approved)
            {
                GxPSignatureReceipt receipt = _signatureService.Sign(new GxPSignatureRequest(
                    request.TenantKey,
                    caller.ActorId,
                    approver,
                    "ATTEST_RELEASE_DISPOSITION",
                    nameof(AssureReleaseDisposition),
                    dispositionId.ToString("D"),
                    1,
                    digest,
                    reason,
                    signatureTokenId));
                signatureReceiptId = receipt.SignatureId.ToString("D");
                boundSignatureTokenId = receipt.SignatureTokenId;
            }

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "RECORD_RELEASE_DISPOSITION",
                    nameof(AssureReleaseDisposition),
                    dispositionId.ToString("D"),
                    reason,
                    JsonSerializer.Serialize(new
                    {
                        disposition_id = dispositionId,
                        study_key = request.StudyKey.Value,
                        use_revision = useRevision,
                        risk_level = riskLevel,
                        disposition_status = status,
                        release_approved = approved,
                        open_blocking_capas = openBlockingCapas,
                        unresolved_severe_kris = unresolvedSevereKris,
                        signature_receipt_id = signatureReceiptId,
                        signature_token_id = boundSignatureTokenId,
                        basis,
                    }),
                    nowUtc),
                ct).ConfigureAwait(false);

            var entity = new AssureReleaseDisposition
            {
                Id = dispositionId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                UseRevision = useRevision,
                RiskLevel = riskLevel,
                DispositionStatus = status,
                ReleaseApproved = approved,
                OpenBlockingCapaCount = openBlockingCapas,
                UnresolvedSevereKriCount = unresolvedSevereKris,
                ControlEvidenceSummary = controlEvidence,
                ResidualRiskRationale = rationale,
                HoldOrPendingBasis = basis,
                LinkedEvidenceJson = linkedEvidenceJson,
                ApproverDisplayName = approver,
                SignatureReceiptId = signatureReceiptId,
                AuditBlockHash = auditEntry.BlockHash,
                DecidedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId.Trim(),
                ReasonForChange = reason,
                VersionIndex = 1,
            };

            await _db.ReleaseDispositions.AddAsync(entity, ct).ConfigureAwait(false);
            return ToSummary(entity);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ReleaseDispositionSummary>> ListDispositionsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        List<AssureReleaseDisposition> rows = await _db.ReleaseDispositions.AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.Select(ToSummary).ToArray();
    }

    private async Task<int> CountUnresolvedSevereKrisAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        IReadOnlyList<Guid>? linkedEvaluationIds,
        CancellationToken cancellationToken)
    {
        IQueryable<AssureKriSignalEvaluation> evalQuery = _db.KriSignalEvaluations.AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey && r.SevereGroupCount > 0);
        if (linkedEvaluationIds is { Count: > 0 })
        {
            evalQuery = evalQuery.Where(r => linkedEvaluationIds.Contains(r.Id));
        }

        List<AssureKriSignalEvaluation> severeEvals = await evalQuery.ToListAsync(cancellationToken).ConfigureAwait(false);
        if (severeEvals.Count == 0)
        {
            return 0;
        }

        Guid[] evalIds = severeEvals.Select(static e => e.Id).ToArray();
        List<AssureKriSignalReview> reviews = await _db.KriSignalReviews.AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey && evalIds.Contains(r.EvaluationId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var reviewedEvalIds = reviews
            .Where(static r => string.Equals(r.Decision, "Resolved", StringComparison.OrdinalIgnoreCase)
                || string.Equals(r.Decision, "Mitigated", StringComparison.OrdinalIgnoreCase))
            .Select(static r => r.EvaluationId)
            .ToHashSet();

        return severeEvals.Where(e => !reviewedEvalIds.Contains(e.Id)).Sum(static e => e.SevereGroupCount);
    }

    private static (string Status, bool Approved, string? Basis) DetermineDispositionOutcome(
        ReleaseDispositionRequest request,
        int openBlockingCapas,
        int unresolvedSevereKris)
    {
        if (string.IsNullOrWhiteSpace(request.ControlEvidenceSummary))
        {
            return ("PendingEvidence", false, "Control evidence summary is missing; residual-risk acceptance remains pending.");
        }

        var holdReasons = new List<string>();
        if (!request.RequiredActivitiesSatisfied)
        {
            holdReasons.Add("One or more required assurance activities are failed, skipped, missing, or disputed.");
        }

        if (openBlockingCapas > 0)
        {
            holdReasons.Add($"{openBlockingCapas} open blocking CAPA record(s) remain.");
        }

        if (unresolvedSevereKris > 0)
        {
            holdReasons.Add($"{unresolvedSevereKris} unresolved Severe KRI signal(s) remain.");
        }

        if (holdReasons.Count > 0)
        {
            return ("HoldForReassessment", false, string.Join(" ", holdReasons));
        }

        return ("ApprovedForRelease", true, null);
    }

    private async Task EnsureStudyWritableAsync(ClinicalStudyId studyKey, CancellationToken cancellationToken)
    {
        if (!await _writeLock.IsWritableAsync(studyKey.ToString(), siteCode: null, subjectCode: null, enrollmentId: null, cancellationToken).ConfigureAwait(false))
        {
            throw new StudyLockActiveException(
                studyKey,
                $"Write refused ({StudyLockActiveException.LockActiveCode}): study '{studyKey}' is locked.");
        }
    }

    private static ReleaseDispositionSummary ToSummary(AssureReleaseDisposition e) =>
        new(
            e.Id,
            e.TenantId,
            e.StudyKey,
            e.UseRevision,
            e.RiskLevel,
            e.DispositionStatus,
            e.ReleaseApproved,
            e.OpenBlockingCapaCount,
            e.UnresolvedSevereKriCount,
            e.ControlEvidenceSummary,
            e.ResidualRiskRationale,
            e.HoldOrPendingBasis,
            e.ApproverDisplayName,
            e.SignatureReceiptId,
            e.AuditBlockHash,
            e.DecidedAtUtc);
}
