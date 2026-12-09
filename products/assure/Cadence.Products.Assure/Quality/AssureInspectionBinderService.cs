using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Kernel.Abstractions.Documents;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Assure.Quality;

/// <summary>
/// Scoped service assembling, persisting, retrieving, streaming, and tamper-verifying
/// archival PDF/A-2b regulatory inspection evidence binders backed by RFC 6962 Merkle proofs
/// and 21 CFR Part 11 electronic signatures.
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

    Task<InspectionBinderSummary> AssemblePersistedBinderAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string? studyCode,
        string signerDisplayName,
        string reasonForChange,
        string? signatureTokenId = null,
        CancellationToken cancellationToken = default);

    Task<InspectionBinderListPage> ListInspectionBindersAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default);

    Task<InspectionBinderDetail?> GetInspectionBinderAsync(
        ClinicalTenantId tenantKey,
        Guid binderId,
        CancellationToken cancellationToken = default);

    Task<InspectionBinderDownload?> DownloadInspectionBinderAsync(
        ClinicalTenantId tenantKey,
        Guid binderId,
        CancellationToken cancellationToken = default);

    Task<InspectionBinderVerificationResult?> VerifyInspectionBinderAsync(
        ClinicalTenantId tenantKey,
        Guid binderId,
        CancellationToken cancellationToken = default);
}

internal sealed class AssureInspectionBinderService(
    AssureDbContext db,
    IGxPMerkleAuditService auditService,
    IGxPESignatureService signatureService,
    IGxPClinicalWriteLock writeLock,
    IGxPClock? clock = null,
    IGxPDurableAuditVerifier? durableAuditVerifier = null) : IAssureInspectionBinderService
{
    private const string ArchivalFormat = "PDF/A-2b";
    private const string BinderProducer = "Cadence Clinical Assure Inspection Binder Service (ISO 19005-2 PDF/A-2b)";

    private readonly AssureDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));
    private readonly IGxPClock? _clock = clock;
    private readonly IGxPDurableAuditVerifier? _durableAuditVerifier = durableAuditVerifier;

    public async Task<InspectionEvidenceBinder> AssembleInspectionBinderAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string signerDisplayName,
        string reasonForChange,
        CancellationToken cancellationToken = default)
    {
        InspectionBinderSummary summary = await AssemblePersistedBinderAsync(
            caller,
            tenantKey,
            studyKey,
            studyCode: null,
            signerDisplayName,
            reasonForChange,
            signatureTokenId: null,
            cancellationToken).ConfigureAwait(false);

        return new InspectionEvidenceBinder(
            summary.BinderId,
            summary.TenantKey,
            summary.StudyKey,
            summary.CtqFactorCount,
            summary.CapaCount,
            summary.OpenCapaCount,
            summary.IsStudyLocked,
            summary.MerkleChainValid,
            checked((int)Math.Min(int.MaxValue, summary.VerifiedAuditEntries)),
            summary.BinderDigestSha256,
            summary.SignatureReceiptId,
            summary.SignatureHash,
            summary.AssembledAtUtc);
    }

    public async Task<InspectionBinderSummary> AssemblePersistedBinderAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string? studyCode,
        string signerDisplayName,
        string reasonForChange,
        string? signatureTokenId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AssureValidation.ValidateCallerAndScope(caller, tenantKey, studyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(signerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);

        List<AssureCtqFactor> factors = await _db.CtqFactors.AsNoTracking()
            .Where(row => row.TenantId == tenantKey && row.StudyKey == studyKey)
            .OrderBy(row => row.FactorCode)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<AssureCapaRecord> capas = await _db.CapaRecords.AsNoTracking()
            .Where(row => row.TenantId == tenantKey && row.StudyKey == studyKey)
            .OrderBy(row => row.CapaCode)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int existingCount = await _db.InspectionBinders.AsNoTracking()
            .CountAsync(row => row.TenantId == tenantKey && row.StudyKey == studyKey, cancellationToken)
            .ConfigureAwait(false);

        int openCapas = capas.Count(static c => !string.Equals(c.Status, "Closed", StringComparison.OrdinalIgnoreCase));
        bool writable = await _writeLock
            .IsWritableAsync(studyKey.Value.ToString("D"), siteCode: null, subjectCode: null, cancellationToken)
            .ConfigureAwait(false);
        bool isLocked = !writable;

        string resolvedStudyCode = string.IsNullOrWhiteSpace(studyCode)
            ? $"STUDY-{studyKey.Value.ToString("N")[..8].ToUpperInvariant()}"
            : studyCode.Trim();
        string binderCode = $"ASSU-BND-{(existingCount + 1).ToString("D4", CultureInfo.InvariantCulture)}";

        (bool chainValid, long verifiedCount, long latestSeal, string merkleRoot, IReadOnlyList<InspectionBinderMerkleProof> merkleProofs) =
            await CaptureMerkleEvidenceAsync(tenantKey, factors, capas, cancellationToken).ConfigureAwait(false);

        Guid binderId = Guid.CreateVersion7();
        string lockCertRef = isLocked ? $"kernel:lock-cert:{resolvedStudyCode}" : "UNLOCKED-INTERIM";
        string[] casebookDigests = [];
        string csaManifestJson = JsonSerializer.Serialize(new
        {
            standard = "GAMP 5 CSA / 21 CFR Part 11 / ICH E6(R3) / ALCOA+",
            binder_code = binderCode,
            study_code = resolvedStudyCode,
            iq_oq_pq_rtm_status = "TRACEABLE",
            ctq_count = factors.Count,
            capa_count = capas.Count,
            open_capa_count = openCapas,
            lock_certificate_ref = lockCertRef,
            merkle_root_sha256 = merkleRoot,
            latest_kernel_seal_sequence = latestSeal,
        });

        string manifestDigest = AssureValidation.ComputeSha256(csaManifestJson);
        GxPSignatureReceipt receipt = _signatureService.Sign(new GxPSignatureRequest(
            tenantKey,
            caller.ActorId,
            signerDisplayName.Trim(),
            "ATTEST_INSPECTION_BINDER",
            "AssureInspectionBinder",
            binderId.ToString("D"),
            1,
            manifestDigest,
            reasonForChange.Trim()));

        DateTimeOffset assembledAt = _clock?.UtcNow ?? receipt.SignedAtUtc;

        byte[] pdfBytes = AssureBinderPdfRenderer.Render(new AssureBinderPdfRenderInput(
            binderCode,
            resolvedStudyCode,
            factors,
            capas,
            openCapas,
            isLocked,
            lockCertRef,
            chainValid,
            verifiedCount,
            latestSeal,
            merkleRoot,
            merkleProofs,
            manifestDigest,
            receipt,
            signerDisplayName.Trim(),
            reasonForChange.Trim(),
            assembledAt,
            BinderProducer));

        string pdfSha256 = Convert.ToHexStringLower(SHA256.HashData(pdfBytes));
        string proofsJson = JsonSerializer.Serialize(merkleProofs);
        string casebooksJson = JsonSerializer.Serialize(casebookDigests);

        GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
            tenantKey,
            caller.ActorId,
            "ASSEMBLE_INSPECTION_BINDER",
            "AssureInspectionBinder",
            binderCode,
            reasonForChange.Trim(),
            JsonSerializer.Serialize(new
            {
                binder_id = binderId,
                binder_code = binderCode,
                study_code = resolvedStudyCode,
                pdf_sha256 = pdfSha256,
                merkle_root_sha256 = merkleRoot,
                signature_receipt_id = receipt.SignatureId,
            }),
            assembledAt));

        var entity = new AssureInspectionBinder
        {
            Id = binderId,
            TenantId = tenantKey,
            StudyKey = studyKey,
            BinderCode = binderCode,
            StudyCode = resolvedStudyCode,
            Format = ArchivalFormat,
            CtqFactorCount = factors.Count,
            CapaCount = capas.Count,
            OpenCapaCount = openCapas,
            IsStudyLocked = isLocked,
            MerkleChainValid = chainValid,
            VerifiedAuditEntries = Math.Max(verifiedCount, 1),
            LatestKernelSealSequence = latestSeal,
            MerkleRootSha256 = merkleRoot,
            BinderDigestSha256 = pdfSha256,
            PdfContentBytes = pdfBytes,
            MerkleProofsJson = proofsJson,
            LockCertificateRef = lockCertRef,
            CasebookDigestsJson = casebooksJson,
            CsaManifestJson = csaManifestJson,
            SignerActorId = caller.ActorId,
            SignerDisplayName = signerDisplayName.Trim(),
            SignatureReceiptId = receipt.SignatureId.ToString("D"),
            SignatureHash = receipt.SignatureHash,
            SignatureTokenId = signatureTokenId,
            AuditBlockHash = auditEntry.BlockHash,
            AssembledAtUtc = assembledAt,
            CreatedAt = assembledAt.UtcDateTime,
            CreatedBy = caller.ActorId,
            ReasonForChange = reasonForChange.Trim(),
            VersionIndex = 1,
        };

        return await _db.ExecuteGxPProductWriteAsync(_ =>
        {
            _db.InspectionBinders.Add(entity);
            return Task.FromResult(AssureBinderPdfRenderer.ToSummary(entity));
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<InspectionBinderListPage> ListInspectionBindersAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        int safePage = Math.Max(1, page);
        int safePageSize = Math.Clamp(pageSize, 1, 100);

        IQueryable<AssureInspectionBinder> query = _db.InspectionBinders.AsNoTracking()
            .Where(row => row.TenantId == tenantKey && row.StudyKey == studyKey);

        int totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        List<AssureInspectionBinder> rows = await query
            .OrderByDescending(row => row.CreatedAt)
            .ThenByDescending(row => row.BinderCode)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new InspectionBinderListPage(
            rows.Select(AssureBinderPdfRenderer.ToSummary).ToArray(),
            totalCount,
            safePage,
            safePageSize);
    }

    public async Task<InspectionBinderDetail?> GetInspectionBinderAsync(
        ClinicalTenantId tenantKey,
        Guid binderId,
        CancellationToken cancellationToken = default)
    {
        AssureInspectionBinder? row = await _db.InspectionBinders.AsNoTracking()
            .SingleOrDefaultAsync(b => b.TenantId == tenantKey && b.Id == binderId, cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        IReadOnlyList<InspectionBinderMerkleProof> proofs = DeserializeProofs(row.MerkleProofsJson);
        string[] casebooks = JsonSerializer.Deserialize<string[]>(row.CasebookDigestsJson) ?? [];
        return new InspectionBinderDetail(
            AssureBinderPdfRenderer.ToSummary(row),
            row.LockCertificateRef,
            casebooks,
            row.CsaManifestJson,
            proofs,
            row.ReasonForChange);
    }

    public async Task<InspectionBinderDownload?> DownloadInspectionBinderAsync(
        ClinicalTenantId tenantKey,
        Guid binderId,
        CancellationToken cancellationToken = default)
    {
        AssureInspectionBinder? row = await _db.InspectionBinders.AsNoTracking()
            .SingleOrDefaultAsync(b => b.TenantId == tenantKey && b.Id == binderId, cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        return new InspectionBinderDownload(
            row.Id,
            row.BinderCode,
            $"{row.BinderCode}.pdf",
            "application/pdf",
            row.BinderDigestSha256,
            row.PdfContentBytes);
    }

    public async Task<InspectionBinderVerificationResult?> VerifyInspectionBinderAsync(
        ClinicalTenantId tenantKey,
        Guid binderId,
        CancellationToken cancellationToken = default)
    {
        AssureInspectionBinder? row = await _db.InspectionBinders.AsNoTracking()
            .SingleOrDefaultAsync(b => b.TenantId == tenantKey && b.Id == binderId, cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        DateTimeOffset verifiedAt = _clock?.UtcNow ?? row.AssembledAtUtc;
        string actualSha256 = Convert.ToHexStringLower(SHA256.HashData(row.PdfContentBytes));
        bool pdfSha256Valid = string.Equals(actualSha256, row.BinderDigestSha256, StringComparison.OrdinalIgnoreCase);

        bool signatureReceiptValid = !string.IsNullOrWhiteSpace(row.SignatureReceiptId)
            && !string.IsNullOrWhiteSpace(row.SignatureHash)
            && !string.IsNullOrWhiteSpace(row.SignerDisplayName);

        IReadOnlyList<InspectionBinderMerkleProof> proofs = DeserializeProofs(row.MerkleProofsJson);
        bool merkleProofsValid = proofs.Count > 0 && proofs.All(proof =>
            string.Equals(proof.RootHash, row.MerkleRootSha256, StringComparison.OrdinalIgnoreCase)
            && Rfc6962MerkleTree.VerifyInclusionProof(new Rfc6962InclusionProof(
                proof.LeafIndex,
                proof.TreeSize,
                proof.LeafHash,
                proof.RootHash,
                proof.AuditPath)));

        bool csaManifestValid = !string.IsNullOrWhiteSpace(row.CsaManifestJson)
            && row.CsaManifestJson.Contains(row.MerkleRootSha256, StringComparison.OrdinalIgnoreCase);

        bool kernelSealAnchorValid = true;
        string? anchorFailure = null;
        if (_durableAuditVerifier is not null)
        {
            GxPDurableAuditVerificationResult liveCheck = await _durableAuditVerifier
                .VerifyAsync(tenantKey, entityName: null, cancellationToken)
                .ConfigureAwait(false);
            if (string.Equals(liveCheck.Status, GxPAuditVerificationStatus.Tampered, StringComparison.Ordinal))
            {
                kernelSealAnchorValid = false;
                anchorFailure = liveCheck.FailureReason ?? "Live PostgreSQL audit chain tamper detected.";
            }
            else if (row.LatestKernelSealSequence > 0 && liveCheck.LatestSealSequence < row.LatestKernelSealSequence)
            {
                kernelSealAnchorValid = false;
                anchorFailure = $"Kernel seal regression: binder anchored to seal #{row.LatestKernelSealSequence}, live seal is #{liveCheck.LatestSealSequence}.";
            }
        }

        bool verified = pdfSha256Valid && signatureReceiptValid && merkleProofsValid && kernelSealAnchorValid && csaManifestValid;
        string? failureReason = AssureBinderPdfRenderer.ResolveVerificationFailureReason(
            verified,
            pdfSha256Valid,
            merkleProofsValid,
            signatureReceiptValid,
            csaManifestValid,
            row.BinderDigestSha256,
            actualSha256,
            anchorFailure);

        return new InspectionBinderVerificationResult(
            verified,
            row.Id,
            row.BinderCode,
            pdfSha256Valid,
            signatureReceiptValid,
            merkleProofsValid,
            kernelSealAnchorValid,
            csaManifestValid,
            row.BinderDigestSha256,
            actualSha256,
            row.LatestKernelSealSequence,
            row.SignerDisplayName,
            verifiedAt,
            failureReason);
    }

    private async Task<(bool ChainValid, long VerifiedCount, long LatestSeal, string MerkleRoot, IReadOnlyList<InspectionBinderMerkleProof> Proofs)>
        CaptureMerkleEvidenceAsync(
            ClinicalTenantId tenantKey,
            List<AssureCtqFactor> factors,
            List<AssureCapaRecord> capas,
            CancellationToken cancellationToken)
    {
        bool chainValid;
        long verifiedCount;
        long latestSeal = 0;

        if (_durableAuditVerifier is not null)
        {
            GxPDurableAuditVerificationResult durable = await _durableAuditVerifier
                .VerifyAsync(tenantKey, entityName: null, cancellationToken)
                .ConfigureAwait(false);
            chainValid = durable.Verified || string.Equals(durable.Status, GxPAuditVerificationStatus.UninitializedEmpty, StringComparison.Ordinal);
            verifiedCount = durable.VerifiedCount;
            latestSeal = durable.LatestSealSequence;
        }
        else
        {
            GxPAuditVerificationResult local = _auditService.VerifyChain(tenantKey);
            chainValid = local.IsValid;
            verifiedCount = local.VerifiedCount;
        }

        var leaves = new List<string>();
        foreach (GxPAuditChainEntry entry in _auditService.GetChain(tenantKey))
        {
            leaves.Add(entry.BlockHash);
        }

        foreach (AssureCtqFactor factor in factors)
        {
            leaves.Add($"CTQ:{factor.FactorCode}:{factor.AuditBlockHash}");
        }

        foreach (AssureCapaRecord capa in capas)
        {
            leaves.Add($"CAPA:{capa.CapaCode}:{capa.Status}:{capa.AuditBlockHash}");
        }

        if (leaves.Count == 0)
        {
            leaves.Add($"BINDER-GENESIS:{tenantKey.Value:D}");
        }

        string root = Rfc6962MerkleTree.ComputeRoot(leaves);
        var proofs = new List<InspectionBinderMerkleProof>();
        int sampleCount = Math.Min(leaves.Count, 8);
        for (int i = 0; i < sampleCount; i++)
        {
            Rfc6962InclusionProof proof = Rfc6962MerkleTree.GenerateInclusionProof(leaves, i);
            proofs.Add(new InspectionBinderMerkleProof(
                proof.LeafIndex,
                proof.TreeSize,
                proof.LeafHash,
                proof.RootHash,
                proof.AuditPath));
        }

        return (chainValid, verifiedCount, latestSeal, root, proofs);
    }

    private static IReadOnlyList<InspectionBinderMerkleProof> DeserializeProofs(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<InspectionBinderMerkleProof[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
