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

internal sealed class AssureInspectionBinderService(
    AssureDbContext db,
    IGxPMerkleAuditService<AssureDbContext> auditService,
    IGxPESignatureService signatureService,
    IGxPClinicalWriteLock writeLock,
    IGxPClock? clock = null,
    IGxPDurableAuditVerifier? durableAuditVerifier = null,
    IGxPKernelLockClient? kernelLockClient = null,
    IGxPKernelExportManifestPort? exportManifestPort = null) : IAssureInspectionBinderService
{
    private const string ArchivalFormat = "PDF/A-2b";
    private const string BinderProducer = "Cadence Clinical Assure Inspection Binder Service (ISO 19005-2 PDF/A-2b)";

    private readonly AssureDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPMerkleAuditService<AssureDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));
    private readonly IGxPClock? _clock = clock;
    private readonly IGxPDurableAuditVerifier? _durableAuditVerifier = durableAuditVerifier;
    private readonly IGxPKernelLockClient? _kernelLockClient = kernelLockClient;
    private readonly IGxPKernelExportManifestPort? _exportManifestPort = exportManifestPort;
    private readonly AssureInspectionBinderVerifier _verifier = new(signatureService, clock, durableAuditVerifier);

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
        CancellationToken cancellationToken = default,
        DateTimeOffset? pinnedCutAtUtc = null)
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

        List<AssureReleaseDisposition> dispositions = await _db.ReleaseDispositions.AsNoTracking()
            .Where(row => row.TenantId == tenantKey && row.StudyKey == studyKey)
            .OrderBy(row => row.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int existingCount = await _db.InspectionBinders.AsNoTracking()
            .CountAsync(row => row.TenantId == tenantKey && row.StudyKey == studyKey, cancellationToken)
            .ConfigureAwait(false);

        int openCapas = capas.Count(static c => !string.Equals(c.Status, "Closed", StringComparison.OrdinalIgnoreCase));
        bool writable = await _writeLock
            .IsWritableAsync(studyKey.Value.ToString("D"), siteCode: null, subjectCode: null, cancellationToken)
            .ConfigureAwait(false);

        GxPKernelActiveStudyLock? activeLock = _kernelLockClient is null
            ? null
            : await _kernelLockClient.GetActiveStudyLockAsync(tenantKey, studyKey, cancellationToken).ConfigureAwait(false);
        bool isLocked = !writable || activeLock is { IsAvailable: true, IsLocked: true };

        string resolvedStudyCode = string.IsNullOrWhiteSpace(studyCode)
            ? $"STUDY-{studyKey.Value.ToString("N")[..8].ToUpperInvariant()}"
            : studyCode.Trim();

        DateTimeOffset nowUtc = AssureInspectionBinderVerifier.NormalizeToMicroseconds(_clock?.UtcNow ?? DateTimeOffset.UnixEpoch);
        DateTimeOffset effectiveCutUtc;
        if (pinnedCutAtUtc is { } pinned)
        {
            effectiveCutUtc = AssureInspectionBinderVerifier.NormalizeToMicroseconds(pinned);
        }
        else if (activeLock is { IsAvailable: true, IsLocked: true, LockedAtUtc: { } lockedAt })
        {
            effectiveCutUtc = AssureInspectionBinderVerifier.NormalizeToMicroseconds(lockedAt);
        }
        else
        {
            effectiveCutUtc = nowUtc;
        }

        (bool chainValid, long verifiedCount, long latestSeal, string merkleRoot, IReadOnlyList<InspectionBinderMerkleProof> merkleProofs) =
            await CaptureMerkleEvidenceAsync(tenantKey, factors, capas, pinnedCutAtUtc is null ? null : effectiveCutUtc, cancellationToken).ConfigureAwait(false);

        string lockCertRef;
        if (!isLocked)
        {
            lockCertRef = "UNLOCKED-INTERIM";
        }
        else if (activeLock is { IsAvailable: true, IsLocked: true })
        {
            lockCertRef = activeLock.CertificateId ?? activeLock.LockRef ?? $"kernel:lock-cert:{resolvedStudyCode}";
        }
        else
        {
            lockCertRef = $"kernel:lock-cert:{resolvedStudyCode}";
        }

        string? lockCertSha256 = activeLock is { IsAvailable: true, IsLocked: true } ? activeLock.CertificateSha256 : null; // deid-ignore
        string? lockRef = activeLock is { IsAvailable: true, IsLocked: true } ? activeLock.LockRef : null;

        string[] casebookDigests = await CaptureCasebookDigestsAsync(tenantKey, studyKey, effectiveCutUtc, cancellationToken).ConfigureAwait(false);
        string iqOqPqRtmStatus = AssureBinderGrounding.ComputeIqOqPqRtmStatus(chainValid, isLocked, openCapas, dispositions);

        Guid binderId;
        string binderCode;
        DateTimeOffset renderTimestamp;
        if (pinnedCutAtUtc is not null)
        {
            (binderId, binderCode) = AssureBinderGrounding.DeriveDeterministicIdentity(
                tenantKey, studyKey, resolvedStudyCode, effectiveCutUtc, merkleRoot, lockCertRef, casebookDigests);
            renderTimestamp = effectiveCutUtc;
        }
        else
        {
            binderId = Guid.CreateVersion7();
            binderCode = $"ASSU-BND-{(existingCount + 1).ToString("D4", CultureInfo.InvariantCulture)}";
            renderTimestamp = nowUtc;
        }

        string csaManifestJson = AssureBinderGrounding.BuildCsaManifestJson(
            binderCode,
            resolvedStudyCode,
            iqOqPqRtmStatus,
            factors.Count,
            capas.Count,
            openCapas,
            dispositions,
            lockCertRef,
            lockCertSha256,
            lockRef,
            casebookDigests,
            merkleRoot,
            merkleProofs.Count,
            latestSeal,
            pinnedCutAtUtc is not null ? effectiveCutUtc : null);

        string manifestDigest = AssureValidation.ComputeSha256(csaManifestJson);
        string trimmedSignerDisplayName = signerDisplayName.Trim();
        string trimmedReason = reasonForChange.Trim();

        byte[] pdfBytes = AssureBinderPdfRenderer.Render(new AssureBinderPdfRenderInput(
            binderId,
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
            caller.ActorId.Trim(),
            trimmedSignerDisplayName,
            AssureInspectionBinderVerifier.AttestInspectionBinderIntent,
            trimmedReason,
            renderTimestamp,
            BinderProducer,
            iqOqPqRtmStatus,
            casebookDigests));

        string pdfSha256 = Convert.ToHexStringLower(SHA256.HashData(pdfBytes));
        if (pinnedCutAtUtc is not null)
        {
            AssureInspectionBinder? existingPinned = await _db.InspectionBinders.AsNoTracking()
                .SingleOrDefaultAsync(b => b.TenantId == tenantKey && b.Id == binderId, cancellationToken)
                .ConfigureAwait(false);
            if (existingPinned is not null
                && string.Equals(existingPinned.BinderDigestSha256, pdfSha256, StringComparison.Ordinal)
                && string.Equals(existingPinned.ManifestDigestSha256, manifestDigest, StringComparison.Ordinal))
            {
                return AssureBinderPdfRenderer.ToSummary(existingPinned);
            }
        }
        string compositeRecordDigest = AssureInspectionBinderVerifier.ComputeCompositeRecordDigest(manifestDigest, pdfSha256);
        string proofsJson = JsonSerializer.Serialize(merkleProofs);
        string casebooksJson = JsonSerializer.Serialize(casebookDigests);

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            GxPSignatureReceipt receipt = _signatureService.Sign(new GxPSignatureRequest(
                tenantKey,
                caller.ActorId,
                trimmedSignerDisplayName,
                AssureInspectionBinderVerifier.AttestInspectionBinderIntent,
                AssureInspectionBinderVerifier.TargetEntityName,
                binderId.ToString("D"),
                1,
                compositeRecordDigest,
                trimmedReason,
                signatureTokenId));

            DateTimeOffset signedAtUtc = AssureInspectionBinderVerifier.NormalizeToMicroseconds(receipt.SignedAtUtc);

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    tenantKey,
                    caller.ActorId,
                    "ASSEMBLE_INSPECTION_BINDER",
                    AssureInspectionBinderVerifier.AuditStreamEntityName,
                    binderCode,
                    trimmedReason,
                    JsonSerializer.Serialize(new
                    {
                        binder_id = binderId,
                        binder_code = binderCode,
                        study_code = resolvedStudyCode,
                        manifest_digest_sha256 = manifestDigest,
                        pdf_sha256 = pdfSha256,
                        composite_digest_sha256 = compositeRecordDigest,
                        merkle_root_sha256 = merkleRoot,
                        signature_receipt_id = receipt.SignatureId,
                        signature_token_id = receipt.SignatureTokenId,
                    }),
                    signedAtUtc),
                ct).ConfigureAwait(false);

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
                ManifestDigestSha256 = manifestDigest,
                SignerActorId = caller.ActorId.Trim(),
                SignerDisplayName = trimmedSignerDisplayName,
                SignatureReceiptId = receipt.SignatureId.ToString("D"),
                SignatureHash = receipt.SignatureHash,
                SignatureKeyId = receipt.KeyId,
                SignatureTokenId = receipt.SignatureTokenId,
                AuditBlockHash = auditEntry.BlockHash,
                AssembledAtUtc = signedAtUtc,
                CreatedAt = signedAtUtc.UtcDateTime,
                CreatedBy = caller.ActorId.Trim(),
                ReasonForChange = trimmedReason,
                VersionIndex = 1,
            };

            await _db.InspectionBinders.AddAsync(entity, ct).ConfigureAwait(false);
            return AssureBinderPdfRenderer.ToSummary(entity);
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

        IReadOnlyList<InspectionBinderMerkleProof> proofs = AssureInspectionBinderVerifier.DeserializeProofs(row.MerkleProofsJson);
        string[] casebooks = JsonSerializer.Deserialize<string[]>(row.CasebookDigestsJson) ?? [];
        return new InspectionBinderDetail(
            AssureBinderPdfRenderer.ToSummary(row),
            row.LockCertificateRef,
            casebooks,
            row.CsaManifestJson,
            proofs,
            row.ReasonForChange);
    }

    public async Task<InspectionBinderMerkleProofPage?> GetInspectionBinderProofsAsync(
        ClinicalTenantId tenantKey,
        Guid binderId,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        AssureInspectionBinder? row = await _db.InspectionBinders.AsNoTracking()
            .SingleOrDefaultAsync(b => b.TenantId == tenantKey && b.Id == binderId, cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        int safePage = Math.Max(1, page);
        int safePageSize = Math.Clamp(pageSize, 1, 200);
        IReadOnlyList<InspectionBinderMerkleProof> allProofs = AssureInspectionBinderVerifier.DeserializeProofs(row.MerkleProofsJson);
        InspectionBinderMerkleProof[] items = allProofs
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToArray();

        return new InspectionBinderMerkleProofPage(
            row.Id,
            row.MerkleRootSha256,
            allProofs.Count,
            safePage,
            safePageSize,
            items);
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

        return row is null
            ? null
            : await _verifier.VerifyAsync(row, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(bool ChainValid, long VerifiedCount, long LatestSeal, string MerkleRoot, IReadOnlyList<InspectionBinderMerkleProof> Proofs)>
        CaptureMerkleEvidenceAsync(
            ClinicalTenantId tenantKey,
            List<AssureCtqFactor> factors,
            List<AssureCapaRecord> capas,
            DateTimeOffset? cutAtUtc,
            CancellationToken cancellationToken)
    {
        bool chainValid;
        long verifiedCount;
        long latestSeal = 0;

        if (_durableAuditVerifier is not null)
        {
            GxPDurableAuditVerificationResult durable = await _durableAuditVerifier
                .VerifyAsync(tenantKey, entityName: AssureInspectionBinderVerifier.AuditStreamEntityName, cancellationToken)
                .ConfigureAwait(false);
            chainValid = durable.Verified || string.Equals(durable.Status, GxPAuditVerificationStatus.UninitializedEmpty, StringComparison.Ordinal);
            verifiedCount = durable.VerifiedCount;
            latestSeal = durable.LatestSealSequence;
        }
        else
        {
            GxPAuditVerificationResult local = await _auditService
                .VerifyChainAsync(tenantKey, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            chainValid = local.IsValid;
            verifiedCount = local.VerifiedCount;
        }

        var leaves = new List<string>();
        long cutAuditCount = 0;
        foreach (GxPAuditChainEntry entry in await _auditService
                     .GetChainAsync(tenantKey, cancellationToken: cancellationToken)
                     .ConfigureAwait(false))
        {
            if (cutAtUtc is { } cut && entry.OccurredAtUtc > cut)
            {
                continue;
            }

            cutAuditCount++;
            leaves.Add(entry.BlockHash);
        }

        if (cutAtUtc is not null)
        {
            verifiedCount = cutAuditCount;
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
        var proofs = new List<InspectionBinderMerkleProof>(leaves.Count);
        for (int i = 0; i < leaves.Count; i++)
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

    private async Task<string[]> CaptureCasebookDigestsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken)
    {
        if (_exportManifestPort is null)
        {
            return [];
        }

        IReadOnlyList<string> digests = await _exportManifestPort
            .GetStudyCasebookDigestsAsync(tenantKey, studyKey, asOfUtc, cancellationToken)
            .ConfigureAwait(false);
        return digests.Count == 0
            ? []
            : digests.OrderBy(static d => d, StringComparer.Ordinal).ToArray();
    }
}
