using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Assure.Persistence;

/// <summary>
/// Immutable persisted archival PDF/A-2b regulatory inspection evidence binder in schema <c>assure</c>.
/// Protected by forced PostgreSQL tenant RLS and append-only <c>KT001</c> database triggers.
/// </summary>
public sealed class AssureInspectionBinder : IGxPAuditable
{
    public Guid Id { get; init; }

    public ClinicalTenantId TenantId { get; init; }

    public ClinicalStudyId StudyKey { get; init; }

    public string BinderCode { get; init; } = string.Empty;

    public string StudyCode { get; init; } = string.Empty;

    public string Format { get; init; } = "PDF/A-2b";

    public int CtqFactorCount { get; init; }

    public int CapaCount { get; init; }

    public int OpenCapaCount { get; init; }

    public bool IsStudyLocked { get; init; }

    public bool MerkleChainValid { get; init; }

    public long VerifiedAuditEntries { get; init; }

    public long LatestKernelSealSequence { get; init; }

    public string MerkleRootSha256 { get; init; } = string.Empty;

    public string BinderDigestSha256 { get; init; } = string.Empty;

    public byte[] PdfContentBytes { get; init; } = [];

    public string MerkleProofsJson { get; init; } = "[]";

    public string? LockCertificateRef { get; init; }

    public string CasebookDigestsJson { get; init; } = "[]";

    public string CsaManifestJson { get; init; } = "{}";

    public string? ManifestDigestSha256 { get; init; }

    public string SignerActorId { get; init; } = string.Empty;

    public string SignerDisplayName { get; init; } = string.Empty;

    public string SignatureReceiptId { get; init; } = string.Empty;

    public string SignatureHash { get; init; } = string.Empty;

    public string? SignatureKeyId { get; init; }

    public string? SignatureTokenId { get; init; }

    public string AuditBlockHash { get; init; } = string.Empty;

    public DateTimeOffset AssembledAtUtc { get; init; }

    public DateTime CreatedAt { get; init; }

    public string CreatedBy { get; init; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
