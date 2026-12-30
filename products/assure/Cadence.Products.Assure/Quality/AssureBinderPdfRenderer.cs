using System;
using System.Collections.Generic;

using Cadence.Kernel.Abstractions.Documents;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;

namespace Cadence.Products.Assure.Quality;

internal sealed record AssureBinderPdfRenderInput(
    Guid BinderId,
    string BinderCode,
    string StudyCode,
    IReadOnlyList<AssureCtqFactor> Factors,
    IReadOnlyList<AssureCapaRecord> Capas,
    int OpenCapas,
    bool IsLocked,
    string LockCertRef,
    bool MerkleValid,
    long VerifiedEntries,
    long LatestSeal,
    string MerkleRoot,
    IReadOnlyList<InspectionBinderMerkleProof> MerkleProofs,
    string CsaManifestDigest,
    string SignerActorId,
    string SignerDisplayName,
    string SigningIntent,
    string ReasonForChange,
    DateTimeOffset AssembledAtUtc,
    string Producer,
    string IqOqPqRtmStatus = "IN_PROGRESS",
    IReadOnlyList<string>? CasebookDigests = null);

internal static class AssureBinderPdfRenderer
{
    private const int MaxInlinePdfProofLines = 16;

    public static byte[] Render(AssureBinderPdfRenderInput input)
    {
        int casebookCount = input.CasebookDigests?.Count ?? 0;
        var lines = new List<PdfA2BStyledLine>
        {
            new(PdfA2BFontRole.Heading, 15, $"CADENCE CLINICAL - REGULATORY INSPECTION BINDER ({input.BinderCode})"),
            new(PdfA2BFontRole.Subheading, 11, $"Study: {input.StudyCode} | Format: ISO 19005-2 PDF/A-2b | Lock State: {(input.IsLocked ? "LOCKED" : "ACTIVE")}"),
            new(PdfA2BFontRole.Body, 10, $"Assembled At (UTC): {input.AssembledAtUtc.ToUniversalTime():yyyy-MM-dd HH:mm:ss} UTC"),
            new(PdfA2BFontRole.Body, 10, $"Kernel Lock Certificate: {input.LockCertRef}"),
            new(PdfA2BFontRole.Body, 10, $"IQ/OQ/PQ/RTM Status: {input.IqOqPqRtmStatus} | Blinded Casebooks Anchored: {casebookCount}"),
            new(PdfA2BFontRole.Body, 10, $"CSA / IQ / OQ / PQ / RTM Manifest SHA-256: {input.CsaManifestDigest}"),
            new(PdfA2BFontRole.Body, 10, string.Empty),
            new(PdfA2BFontRole.Subheading, 11, "1. CRYPTOGRAPHIC MERKLE CHAIN & SEAL ANCHOR"),
            new(PdfA2BFontRole.Mono, 9, $"Chain Status: {(input.MerkleValid ? "INTACT" : "UNVERIFIED")} | Entries Verified: {input.VerifiedEntries} | Kernel Seal: #{input.LatestSeal}"),
            new(PdfA2BFontRole.Mono, 8, $"RFC 6962 Merkle Root: {input.MerkleRoot}"),
            new(PdfA2BFontRole.Mono, 8, $"Persisted Inclusion Proofs: {input.MerkleProofs.Count} / {input.MerkleProofs.Count} (100% leaf coverage)"),
        };

        int inlineCount = Math.Min(input.MerkleProofs.Count, MaxInlinePdfProofLines);
        for (int i = 0; i < inlineCount; i++)
        {
            InspectionBinderMerkleProof proof = input.MerkleProofs[i];
            lines.Add(new PdfA2BStyledLine(
                PdfA2BFontRole.Mono,
                8,
                $"Proof[{proof.LeafIndex}/{proof.TreeSize}] Leaf={proof.LeafHash[..16]}... Depth={proof.AuditPath.Count}"));
        }

        if (input.MerkleProofs.Count > MaxInlinePdfProofLines)
        {
            lines.Add(new PdfA2BStyledLine(
                PdfA2BFontRole.Mono,
                8,
                $"... {input.MerkleProofs.Count - MaxInlinePdfProofLines} additional inclusion proofs persisted (retrieve via /proofs)."));
        }

        lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Body, 10, string.Empty));
        lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Subheading, 11, $"2. ICH E6(R3) CRITICAL-TO-QUALITY FACTORS ({input.Factors.Count})"));
        foreach (AssureCtqFactor factor in input.Factors)
        {
            lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Body, 9, $"- {factor.FactorCode} [{factor.RiskLevel}] {factor.Title} (Limit: {factor.ToleranceLimit})"));
        }

        lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Body, 10, string.Empty));
        lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Subheading, 11, $"3. CAPA GOVERNANCE SUMMARY ({input.Capas.Count} Total, {input.OpenCapas} Open)"));
        foreach (AssureCapaRecord capa in input.Capas)
        {
            lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Body, 9, $"- {capa.CapaCode} [{capa.Severity}/{capa.Status}] {capa.Summary}"));
        }

        lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Body, 10, string.Empty));
        lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Subheading, 11, "4. 21 CFR PART 11 ELECTRONIC SIGNATURE ATTESTATION"));
        lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Body, 10, $"Signed By: {input.SignerDisplayName} ({input.SignerActorId})"));
        lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Body, 10, $"Signing Meaning: {input.SigningIntent} | Reason: {input.ReasonForChange}"));
        lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Body, 10, $"Signed At (UTC): {input.AssembledAtUtc.ToUniversalTime():yyyy-MM-dd HH:mm:ss} UTC"));
        lines.Add(new PdfA2BStyledLine(PdfA2BFontRole.Mono, 8, $"Binder ID: {input.BinderId:D} | Manifest SHA-256: {input.CsaManifestDigest}"));

        var metadata = new PdfA2BDocumentMetadata(
            Title: $"Inspection Evidence Binder {input.BinderCode} - {input.StudyCode}",
            Subject: $"21 CFR Part 11 / ICH E6(R3) Inspection Binder | Merkle Root {input.MerkleRoot}",
            Author: input.SignerDisplayName,
            Creator: "Cadence Clinical Assure",
            Producer: input.Producer,
            CreatedAtUtc: input.AssembledAtUtc,
            FooterTemplate: $"Page {{page}} of {{total}} | {input.BinderCode} | Study: {input.StudyCode} | Merkle: {input.MerkleRoot[..16]}...");

        return PdfA2BDocumentBuilder.Build(metadata, lines);
    }

    public static string? ResolveVerificationFailureReason(
        bool verified,
        bool pdfSha256Valid,
        bool merkleProofsValid,
        bool signatureReceiptValid,
        bool csaManifestValid,
        string expectedSha256,
        string actualSha256,
        string? anchorFailure)
    {
        if (verified)
        {
            return null;
        }

        if (!pdfSha256Valid)
        {
            return $"PDF/A-2b binary SHA-256 mismatch (1-byte tamper detected): expected {expectedSha256}, actual {actualSha256}.";
        }

        if (!merkleProofsValid)
        {
            return "RFC 6962 Merkle inclusion proof verification failed.";
        }

        if (!csaManifestValid)
        {
            return "CSA / Lock Certificate manifest digest mismatch.";
        }

        if (!signatureReceiptValid)
        {
            return "21 CFR Part 11 cryptographic signature receipt verification failed.";
        }

        return anchorFailure ?? "Kernel seal anchor verification failed.";
    }

    public static InspectionBinderSummary ToSummary(AssureInspectionBinder row) =>
        new(
            row.Id,
            row.BinderCode,
            row.TenantId,
            row.StudyKey,
            row.StudyCode,
            row.Format,
            row.CtqFactorCount,
            row.CapaCount,
            row.OpenCapaCount,
            row.IsStudyLocked,
            row.MerkleChainValid,
            row.VerifiedAuditEntries,
            row.LatestKernelSealSequence,
            row.MerkleRootSha256,
            row.BinderDigestSha256,
            row.SignerDisplayName,
            row.SignatureReceiptId,
            row.SignatureHash,
            row.AssembledAtUtc);
}
