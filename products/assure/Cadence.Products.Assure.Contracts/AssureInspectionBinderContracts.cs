using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Assure.Contracts;

/// <summary>Serialized RFC 6962 binary Merkle inclusion proof embedded in an inspection binder.</summary>
/// <param name="LeafIndex">Zero-based index of the audit entry leaf.</param>
/// <param name="TreeSize">Total leaves in the Merkle tree at assembly time.</param>
/// <param name="LeafHash">Hex-encoded SHA-256 RFC 6962 leaf hash.</param>
/// <param name="RootHash">Hex-encoded SHA-256 Merkle root hash.</param>
/// <param name="AuditPath">Ordered sibling hashes from leaf to root.</param>
public sealed record InspectionBinderMerkleProof(
    int LeafIndex,
    int TreeSize,
    string LeafHash,
    string RootHash,
    IReadOnlyList<string> AuditPath);

/// <summary>Paginated RFC 6962 Merkle inclusion proof listing for a persisted inspection binder.</summary>
/// <param name="BinderId">Unique identifier of the binder.</param>
/// <param name="MerkleRootSha256">RFC 6962 SHA-256 Merkle root hash.</param>
/// <param name="TotalCount">Total number of persisted inclusion proofs (100% of binder leaves).</param>
/// <param name="Page">1-based page number.</param>
/// <param name="PageSize">Page size.</param>
/// <param name="Items">Inclusion proofs for the requested page.</param>
public sealed record InspectionBinderMerkleProofPage(
    Guid BinderId,
    string MerkleRootSha256,
    int TotalCount,
    int Page,
    int PageSize,
    IReadOnlyList<InspectionBinderMerkleProof> Items);

/// <summary>Summary metadata for a persisted archival PDF/A-2b regulatory inspection binder.</summary>
/// <param name="BinderId">Unique UUIDv7 identifier of the binder.</param>
/// <param name="BinderCode">Human-readable binder code (e.g. <c>ASSU-BND-0001</c>).</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="StudyCode">Human-readable study code.</param>
/// <param name="Format">Archival document format (<c>PDF/A-2b</c>).</param>
/// <param name="CtqFactorCount">Count of CtQ factors included.</param>
/// <param name="CapaCount">Count of CAPA records included.</param>
/// <param name="OpenCapaCount">Count of open CAPA records at assembly time.</param>
/// <param name="IsStudyLocked">True when the study database was locked at assembly time.</param>
/// <param name="MerkleChainValid">True when the durable Merkle audit chain verified intact at assembly time.</param>
/// <param name="VerifiedAuditEntries">Number of verified durable audit entries.</param>
/// <param name="LatestKernelSealSequence">Highest verified Kernel seal sequence anchored at assembly time.</param>
/// <param name="MerkleRootSha256">RFC 6962 SHA-256 Merkle root hash.</param>
/// <param name="BinderDigestSha256">SHA-256 hex digest of the persisted PDF/A-2b binary.</param>
/// <param name="SignerDisplayName">Verified 21 CFR Part 11 signer display name.</param>
/// <param name="SignatureReceiptId">21 CFR Part 11 signature receipt identifier.</param>
/// <param name="SignatureHash">21 CFR Part 11 signature binding hash.</param>
/// <param name="AssembledAtUtc">UTC timestamp when assembled and sealed.</param>
public sealed record InspectionBinderSummary(
    Guid BinderId,
    string BinderCode,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string StudyCode,
    string Format,
    int CtqFactorCount,
    int CapaCount,
    int OpenCapaCount,
    bool IsStudyLocked,
    bool MerkleChainValid,
    long VerifiedAuditEntries,
    long LatestKernelSealSequence,
    string MerkleRootSha256,
    string BinderDigestSha256,
    string SignerDisplayName,
    string SignatureReceiptId,
    string SignatureHash,
    DateTimeOffset AssembledAtUtc);

/// <summary>Paginated study-scoped list of persisted inspection binders.</summary>
/// <param name="Items">Binder summaries in descending assembly order.</param>
/// <param name="TotalCount">Total matching binders for the study.</param>
/// <param name="Page">1-based page number.</param>
/// <param name="PageSize">Page size.</param>
public sealed record InspectionBinderListPage(
    IReadOnlyList<InspectionBinderSummary> Items,
    int TotalCount,
    int Page,
    int PageSize);

/// <summary>Detailed metadata, Merkle inclusion proofs, and CSA/lock manifest for a persisted binder.</summary>
/// <param name="Summary">Core binder summary metadata.</param>
/// <param name="LockCertificateRef">Optional Kernel lock certificate reference.</param>
/// <param name="CasebookDigests">Referenced casebook PDF SHA-256 digests.</param>
/// <param name="CsaManifestJson">Canonical CSA / IQ / OQ / PQ / RTM artifact manifest JSON.</param>
/// <param name="MerkleProofs">Embedded RFC 6962 binary Merkle inclusion proofs.</param>
/// <param name="ReasonForChange">21 CFR Part 11 signing reason recorded at assembly.</param>
public sealed record InspectionBinderDetail(
    InspectionBinderSummary Summary,
    string? LockCertificateRef,
    IReadOnlyList<string> CasebookDigests,
    string CsaManifestJson,
    IReadOnlyList<InspectionBinderMerkleProof> MerkleProofs,
    string ReasonForChange);

/// <summary>Binary PDF/A-2b download payload for a persisted inspection binder.</summary>
/// <param name="BinderId">Unique identifier of the binder.</param>
/// <param name="BinderCode">Human-readable binder code.</param>
/// <param name="FileName">Suggested download file name.</param>
/// <param name="ContentType">MIME content type (<c>application/pdf</c>).</param>
/// <param name="Sha256Digest">SHA-256 hex digest of <paramref name="PdfBytes"/>.</param>
/// <param name="PdfBytes">Archival PDF/A-2b binary payload.</param>
public sealed record InspectionBinderDownload(
    Guid BinderId,
    string BinderCode,
    string FileName,
    string ContentType,
    string Sha256Digest,
    byte[] PdfBytes);

/// <summary>Result of live 1-byte tamper and cryptographic anchor verification for a persisted inspection binder.</summary>
/// <param name="Verified">True only when all cryptographic checks pass with zero tampering.</param>
/// <param name="BinderId">Unique identifier of the verified binder.</param>
/// <param name="BinderCode">Human-readable binder code.</param>
/// <param name="PdfSha256Valid">True when the recomputed PDF/A-2b SHA-256 matches the sealed digest.</param>
/// <param name="SignatureReceiptValid">True when the 21 CFR Part 11 signature receipt and binding hash are intact.</param>
/// <param name="MerkleProofsValid">True when every embedded RFC 6962 inclusion proof verifies against the Merkle root.</param>
/// <param name="KernelSealAnchorValid">True when the live durable audit chain &amp; Kernel seal anchor is consistent.</param>
/// <param name="CsaManifestValid">True when the CSA / Lock certificate manifest is structurally intact.</param>
/// <param name="ExpectedSha256">Sealed SHA-256 digest recorded at signing.</param>
/// <param name="ActualSha256">Recomputed SHA-256 digest of the stored PDF/A-2b binary.</param>
/// <param name="LatestKernelSealSequence">Kernel seal sequence anchored to this binder.</param>
/// <param name="SignerDisplayName">Verified 21 CFR Part 11 signer display name.</param>
/// <param name="VerifiedAtUtc">UTC timestamp when verification executed.</param>
/// <param name="FailureReason">Diagnostic reason when <paramref name="Verified"/> is false; otherwise null.</param>
public sealed record InspectionBinderVerificationResult(
    bool Verified,
    Guid BinderId,
    string BinderCode,
    bool PdfSha256Valid,
    bool SignatureReceiptValid,
    bool MerkleProofsValid,
    bool KernelSealAnchorValid,
    bool CsaManifestValid,
    string ExpectedSha256,
    string ActualSha256,
    long LatestKernelSealSequence,
    string SignerDisplayName,
    DateTimeOffset VerifiedAtUtc,
    string? FailureReason);
