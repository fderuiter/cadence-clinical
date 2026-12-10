using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;

namespace Cadence.Products.Assure.Quality;

/// <summary>
/// Performs dual cryptographic verification of persisted PDF/A-2b inspection binders:
/// binary SHA-256 integrity, structured CSA manifest integrity, RFC 6962 Merkle proofs,
/// durable Core Part 11 signature receipt verification, row-level HMAC binding, and
/// live PostgreSQL audit-chain seal anchoring.
/// </summary>
internal sealed class AssureInspectionBinderVerifier(
    IGxPESignatureService signatureService,
    IGxPClock? clock = null,
    IGxPDurableAuditVerifier? durableAuditVerifier = null)
{
    internal const string AttestInspectionBinderIntent = "ATTEST_INSPECTION_BINDER";
    internal const string TargetEntityName = "AssureInspectionBinder";
    internal const string AuditStreamEntityName = "AssureInspectionBinderAttestation";
    private const string CompositeDigestPrefix = "assure-binder-v2";

    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));
    private readonly IGxPClock? _clock = clock;
    private readonly IGxPDurableAuditVerifier? _durableAuditVerifier = durableAuditVerifier;

    internal static string ComputeCompositeRecordDigest(string manifestDigestSha256, string pdfSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestDigestSha256);
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfSha256);
        return AssureValidation.ComputeSha256($"{CompositeDigestPrefix}|{manifestDigestSha256.Trim()}|{pdfSha256.Trim()}");
    }

    internal static DateTimeOffset NormalizeToMicroseconds(DateTimeOffset value)
    {
        DateTimeOffset utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % 10), TimeSpan.Zero);
    }

    internal static IReadOnlyList<InspectionBinderMerkleProof> DeserializeProofs(string json)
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

    internal async Task<InspectionBinderVerificationResult> VerifyAsync(
        AssureInspectionBinder row,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);

        DateTimeOffset verifiedAt = _clock?.UtcNow ?? row.AssembledAtUtc;
        string actualSha256 = Convert.ToHexStringLower(SHA256.HashData(row.PdfContentBytes));
        bool pdfSha256Valid = FixedTimeEqualsHex(actualSha256, row.BinderDigestSha256);

        bool csaManifestValid = VerifyCsaManifest(row, out string recomputedManifestDigest);
        bool signatureReceiptValid = await VerifySignatureAsync(
            row,
            recomputedManifestDigest,
            actualSha256,
            cancellationToken).ConfigureAwait(false);

        IReadOnlyList<InspectionBinderMerkleProof> proofs = DeserializeProofs(row.MerkleProofsJson);
        bool merkleProofsValid = proofs.Count > 0 && proofs.All(proof =>
            string.Equals(proof.RootHash, row.MerkleRootSha256, StringComparison.OrdinalIgnoreCase)
            && Rfc6962MerkleTree.VerifyInclusionProof(new Rfc6962InclusionProof(
                proof.LeafIndex,
                proof.TreeSize,
                proof.LeafHash,
                proof.RootHash,
                proof.AuditPath)));

        bool kernelSealAnchorValid = true;
        string? anchorFailure = null;
        if (_durableAuditVerifier is not null)
        {
            GxPDurableAuditVerificationResult liveCheck = await _durableAuditVerifier
                .VerifyAsync(row.TenantId, entityName: AuditStreamEntityName, cancellationToken)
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

    private static bool VerifyCsaManifest(AssureInspectionBinder row, out string recomputedManifestDigest)
    {
        if (string.IsNullOrWhiteSpace(row.CsaManifestJson))
        {
            recomputedManifestDigest = string.Empty;
            return false;
        }

        recomputedManifestDigest = AssureValidation.ComputeSha256(row.CsaManifestJson);

        try
        {
            using JsonDocument doc = JsonDocument.Parse(row.CsaManifestJson);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (!TryGetStringProperty(root, "merkle_root_sha256", out string? manifestMerkleRoot)
                || !TryGetStringProperty(root, "binder_code", out string? manifestBinderCode)
                || !TryGetStringProperty(root, "study_code", out string? manifestStudyCode))
            {
                return false;
            }

            bool fieldsMatch = string.Equals(manifestMerkleRoot, row.MerkleRootSha256, StringComparison.OrdinalIgnoreCase)
                && string.Equals(manifestBinderCode, row.BinderCode, StringComparison.Ordinal)
                && string.Equals(manifestStudyCode, row.StudyCode, StringComparison.Ordinal);

            if (!fieldsMatch)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(row.ManifestDigestSha256)
                && !FixedTimeEqualsHex(recomputedManifestDigest, row.ManifestDigestSha256))
            {
                return false;
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<bool> VerifySignatureAsync(
        AssureInspectionBinder row,
        string recomputedManifestDigest,
        string actualPdfSha256,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(recomputedManifestDigest)
            || string.IsNullOrWhiteSpace(row.SignatureReceiptId)
            || !Guid.TryParse(row.SignatureReceiptId, out Guid signatureId)
            || signatureId == Guid.Empty
            || string.IsNullOrWhiteSpace(row.SignatureHash)
            || string.IsNullOrWhiteSpace(row.SignerActorId)
            || string.IsNullOrWhiteSpace(row.SignerDisplayName)
            || string.IsNullOrWhiteSpace(row.ReasonForChange))
        {
            return false;
        }

        bool isLegacyPreMigration = string.IsNullOrWhiteSpace(row.ManifestDigestSha256);
        string expectedRecordDigest = isLegacyPreMigration
            ? recomputedManifestDigest
            : ComputeCompositeRecordDigest(recomputedManifestDigest, actualPdfSha256);

        bool persistedValid = await _signatureService
            .VerifyPersistedAsync(signatureId, expectedRecordDigest, expectedRevision: 1, cancellationToken)
            .ConfigureAwait(false);
        if (!persistedValid)
        {
            return false;
        }

        string? normalizedTokenId = string.IsNullOrWhiteSpace(row.SignatureTokenId)
            ? null
            : row.SignatureTokenId.Trim();
        string keyId = string.IsNullOrWhiteSpace(row.SignatureKeyId)
            ? ConfiguredGxPSignatureKeyProvider.DefaultKeyId
            : row.SignatureKeyId.Trim();

        var rowReceipt = new GxPSignatureReceipt(
            SignatureId: signatureId,
            TenantId: row.TenantId,
            SignerId: row.SignerActorId.Trim(),
            Intent: AttestInspectionBinderIntent,
            TargetEntity: TargetEntityName,
            TargetEntityKey: row.Id.ToString("D"),
            TargetRevision: 1,
            RecordDigest: expectedRecordDigest,
            SignatureHash: row.SignatureHash.Trim(),
            SignedAtUtc: NormalizeToMicroseconds(row.AssembledAtUtc),
            SignerDisplayName: row.SignerDisplayName.Trim(),
            ReasonForChange: row.ReasonForChange.Trim(),
            SignatureTokenId: normalizedTokenId,
            KeyId: keyId);

        if (_signatureService.Verify(rowReceipt, expectedRecordDigest, expectedRevision: 1))
        {
            return true;
        }

        // Legacy pre-migration rows did not bind SignatureTokenId into the HMAC payload even when stored on the row.
        return isLegacyPreMigration
            && normalizedTokenId is not null
            && _signatureService.Verify(rowReceipt with { SignatureTokenId = null }, expectedRecordDigest, expectedRevision: 1);
    }

    private static bool TryGetStringProperty(JsonElement obj, string propertyName, out string? value)
    {
        if (obj.TryGetProperty(propertyName, out JsonElement element) && element.ValueKind == JsonValueKind.String)
        {
            value = element.GetString();
            return !string.IsNullOrWhiteSpace(value);
        }

        value = null;
        return false;
    }

    private static bool FixedTimeEqualsHex(string actualHex, string? expectedHex)
    {
        if (string.IsNullOrWhiteSpace(expectedHex))
        {
            return false;
        }

        byte[] actualBytes = Encoding.UTF8.GetBytes(actualHex.Trim().ToLowerInvariant());
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedHex.Trim().ToLowerInvariant());
        return actualBytes.Length == expectedBytes.Length
            && CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }
}
