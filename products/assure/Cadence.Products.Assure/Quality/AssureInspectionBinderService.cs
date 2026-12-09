using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Assure.Quality;

/// <summary>
/// Scoped service assembling Merkle-verified and 21 CFR Part 11 e-signed regulatory inspection
/// evidence binders from persisted Assure records and Core lock status.
/// </summary>
public interface IAssureInspectionBinderService
{
    Task<InspectionEvidenceBinder> AssembleInspectionBinderAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        CancellationToken cancellationToken = default);
}

internal sealed class AssureInspectionBinderService(
    AssureDbContext db,
    IGxPMerkleAuditService auditService,
    IGxPESignatureService signatureService,
    IGxPClinicalWriteLock writeLock) : IAssureInspectionBinderService
{
    private readonly AssureDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));

    public async Task<InspectionEvidenceBinder> AssembleInspectionBinderAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AssureValidation.ValidateCallerAndScope(caller, tenantKey, studyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(signerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);

        List<AssureCtqFactor> factors = await _db.CtqFactors.AsNoTracking()
            .Where(row => row.TenantId == tenantKey && row.StudyKey == studyKey)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<AssureCapaRecord> capas = await _db.CapaRecords.AsNoTracking()
            .Where(row => row.TenantId == tenantKey && row.StudyKey == studyKey)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int openCapas = capas.Count(static c => !string.Equals(c.Status, "Closed", StringComparison.OrdinalIgnoreCase));
        bool writable = await _writeLock
            .IsWritableAsync(studyKey.Value.ToString("D"), siteCode: null, subjectCode: null, cancellationToken)
            .ConfigureAwait(false);
        bool isLocked = !writable;

        GxPAuditVerificationResult chainVerification = _auditService.VerifyChain(tenantKey);
        string binderDigest = AssureValidation.ComputeSha256(JsonSerializer.Serialize(new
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
            tenantKey,
            caller.ActorId,
            signerDisplayName.Trim(),
            "ATTEST_INSPECTION_BINDER",
            "AssureInspectionBinder",
            binderId.ToString("D"),
            1,
            binderDigest,
            reasonForChange.Trim()));

        GxPAuditVerificationResult postSign = _auditService.VerifyChain(tenantKey);
        return new InspectionEvidenceBinder(
            binderId,
            tenantKey,
            studyKey,
            factors.Count,
            capas.Count,
            openCapas,
            isLocked,
            postSign.IsValid,
            postSign.VerifiedCount,
            binderDigest,
            receipt.SignatureId.ToString("D"),
            receipt.SignatureHash,
            receipt.SignedAtUtc);
    }
}
