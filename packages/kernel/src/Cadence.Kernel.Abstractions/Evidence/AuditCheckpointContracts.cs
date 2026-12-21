using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Evidence;

/// <summary>Registered kernel errors raised by audit-checkpoint verification endpoints (<c>PLAT-FEAT-703</c> Req 5).</summary>
public static class AuditCheckpointErrors
{
    /// <summary>The verification request is missing a checkpoint envelope or exported audit entries.</summary>
    public static readonly KernelError VerificationRequestInvalid = new(
        "K.AuditCheckpoint.VerificationRequestInvalid",
        400,
        "Both checkpoint and entries must be supplied.");

    /// <summary>Audit checkpoint verification requires a named signed-in caller.</summary>
    public static readonly KernelError VerifierAccountabilityRequired = new(
        "K.AuditCheckpoint.VerifierAccountabilityRequired",
        403,
        "Audit checkpoint verification requires a named signed-in caller.");

    /// <summary>The verification request exceeds the maximum synchronous entry count bound.</summary>
    public static readonly KernelError VerificationPayloadTooLarge = new(
        "K.AuditCheckpoint.VerificationPayloadTooLarge",
        413,
        "Audit checkpoint verification payload exceeds the maximum allowed entry count.");
}

/// <summary>
/// Asymmetrically signed, externalizable checkpoint over a tenant's Kernel audit chain (<c>PLAT-FEAT-703</c> Req 5).
/// Binds chain identity, entry count, terminal digest, cutoff instant, key identifier, algorithm, and signature so an
/// independently authorized verifier can verify exported audit streams offline with only a public PEM key.
/// </summary>
public sealed record AuditCheckpointEnvelope(
    Guid CheckpointId,
    TenantId TenantId,
    string ChainId,
    long EntryCount,
    string FinalDigest,
    DateTimeOffset CutoffAtUtc,
    DateTimeOffset SealedAtUtc,
    string SealedBy,
    string KeyId,
    string Algorithm,
    string EnvelopeVersion,
    string SignatureBase64);

/// <summary>Result of DB-free offline verification of an exported audit stream against a signed checkpoint.</summary>
public sealed record AuditCheckpointVerificationResult(
    bool IsValid,
    long VerifiedEntryCount,
    long? FailedAtSequence,
    string? FailureCode,
    string? FailureReason)
{
    /// <summary>Creates a successful verification result.</summary>
    public static AuditCheckpointVerificationResult Valid(long verifiedEntryCount) =>
        new(true, verifiedEntryCount, null, null, null);

    /// <summary>Creates a failed verification result with a deterministic machine-readable code.</summary>
    public static AuditCheckpointVerificationResult Invalid(
        string failureCode,
        string failureReason,
        long? failedAtSequence = null,
        long verifiedEntryCount = 0) =>
        new(false, verifiedEntryCount, failedAtSequence, failureCode, failureReason);
}

/// <summary>
/// Kernel-side asymmetric signer for <see cref="AuditCheckpointEnvelope"/> payloads (<c>ECDSA-P256-SHA256</c>).
/// Private signing keys remain isolated in the issuer host; verifiers hold only the public PEM key.
/// </summary>
public interface IAuditCheckpointSigner
{
    /// <summary>Active key identifier (<c>kid</c>) embedded into signed checkpoints.</summary>
    string KeyId { get; }

    /// <summary>SubjectPublicKeyInfo PEM corresponding to the active signing key.</summary>
    string PublicKeyPem { get; }

    /// <summary>Cryptographic signature algorithm identifier (e.g. <c>ECDSA-P256-SHA256</c>).</summary>
    string Algorithm { get; }

    /// <summary>True when backed by an explicitly configured PEM private key (required outside Development).</summary>
    bool IsExplicitlyConfigured { get; }

    /// <summary>Signs a canonical checkpoint envelope binding chain identity, count, digest, and cutoff.</summary>
    AuditCheckpointEnvelope Sign(
        Guid checkpointId,
        TenantId tenantId,
        string chainId,
        long entryCount,
        string finalDigest,
        DateTimeOffset cutoffAtUtc,
        DateTimeOffset sealedAtUtc,
        string sealedBy);
}

/// <summary>
/// Metadata describing whether an <see cref="IAuditCheckpointCustodySink"/> provides independent durable WORM custody
/// (<c>PLAT-FEAT-703</c> Req 5).
/// </summary>
public interface IAuditCheckpointCustodyStatus
{
    /// <summary>True when checkpoints are written to an independent durable external custody store (e.g., S3 Object Lock).</summary>
    bool IsIndependentDurableCustody => false;

    /// <summary>Short diagnostic provider name (e.g., <c>s3-worm</c> or <c>logging</c>).</summary>
    string ProviderName => GetType().Name;
}

/// <summary>
/// Pluggable external custody export port for signed <see cref="AuditCheckpointEnvelope"/> payloads
/// (<c>PLAT-FEAT-703</c> Req 5), decoupling checkpoint integrity custody from the primary database.
/// </summary>
public interface IAuditCheckpointCustodySink : IAuditCheckpointCustodyStatus
{
    /// <summary>
    /// Publishes a newly sealed and signed checkpoint envelope to independent integrity custody and returns the
    /// authoritative envelope persisted in custody (which may be the previously stored envelope on an idempotent
    /// retry so the caller records matching timestamp, key id, and signature).
    /// </summary>
    Task<AuditCheckpointEnvelope> PublishAsync(AuditCheckpointEnvelope checkpoint, CancellationToken cancellationToken = default);
}

/// <summary>
/// Resolves trusted ECDSA P-256 SubjectPublicKeyInfo PEM keys by <c>kid</c> across the active signing key and any
/// retired verification keys (<c>PLAT-FEAT-703</c> Req 5 key rotation).
/// </summary>
public interface IAuditCheckpointTrustStore
{
    /// <summary>All trusted key identifiers currently recognized by this store.</summary>
    IReadOnlyCollection<string> TrustedKeyIds { get; }

    /// <summary>Attempts to resolve the trusted SubjectPublicKeyInfo PEM for <paramref name="keyId"/>.</summary>
    bool TryGetPublicKeyPem(string keyId, out string? publicKeyPem);
}

/// <summary>
/// Pure, DB-free verifier for exported <see cref="AuditEvidenceEntry"/> streams against a signed
/// <see cref="AuditCheckpointEnvelope"/> using only an independently supplied public PEM key and expected cutoff.
/// </summary>
public interface IAuditCheckpointVerifier
{
    /// <summary>
    /// Verifies the asymmetric signature, algorithm, and envelope version on <paramref name="checkpoint"/>
    /// against <paramref name="publicKeyPem"/> without requiring the full audit entry stream.
    /// </summary>
    bool VerifySignature(
        AuditCheckpointEnvelope checkpoint,
        string publicKeyPem,
        out string? failureReason);

    /// <summary>
    /// Verifies the checkpoint signature, expected cutoff, contiguous <c>1..N</c> sequence order, genesis and
    /// predecessor links, canonical <c>KernelAuditHash</c> recomputation, and exact terminal count and digest match.
    /// </summary>
    AuditCheckpointVerificationResult Verify(
        AuditCheckpointEnvelope checkpoint,
        IReadOnlyList<AuditEvidenceEntry> entries,
        string publicKeyPem,
        DateTimeOffset? expectedCutoffAtUtc = null);
}

/// <summary>Reads persisted signed audit checkpoints for a tenant.</summary>
public interface IAuditCheckpointReader
{
    /// <summary>Returns the latest signed checkpoint for <paramref name="tenant"/>, or null if none exists.</summary>
    Task<AuditCheckpointEnvelope?> GetLatestAsync(TenantId tenant, CancellationToken cancellationToken = default);
}

/// <summary>
/// Point-in-time integrity snapshot of a single non-kernel audit chain (e.g., <c>core</c> or a product schema)
/// produced for decoupled checkpoint sealing without cross-schema SQL joins (<c>PLAT-FEAT-703</c> Req 5).
/// </summary>
public sealed record AuditCheckpointChainSnapshot(
    string ChainId,
    string SchemaName,
    long EntryCount,
    string FinalDigest,
    DateTimeOffset CutoffAtUtc,
    bool IsIntact,
    string? Problem = null);

/// <summary>
/// Host-wired source of non-kernel audit chain snapshots inspected independently per schema during periodic sealing
/// (<c>PLAT-FEAT-703</c> Req 5, <c>K-XS-2</c>).
/// </summary>
public interface IAuditCheckpointChainSource
{
    /// <summary>Inspects all registered non-kernel audit chains for <paramref name="tenant"/> in deterministic order.</summary>
    Task<IReadOnlyList<AuditCheckpointChainSnapshot>> InspectTenantChainsAsync(
        TenantId tenant,
        CancellationToken cancellationToken = default);
}
