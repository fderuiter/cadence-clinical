using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Exports;

/// <summary>Registered kernel errors raised by protected export verification endpoints (<c>CORE-NFR-710</c>).</summary>
public static class ProtectedExportErrors
{
    /// <summary>The verification request is missing required payload or signature fields.</summary>
    public static readonly KernelError VerificationRequestInvalid = new(
        "K.ProtectedExport.VerificationRequestInvalid",
        400,
        "Either zip_archive_base64 or both payload_base64 and envelope must be supplied.");

    /// <summary>Export verification requires a named signed-in caller.</summary>
    public static readonly KernelError VerifierAccountabilityRequired = new(
        "K.ProtectedExport.VerifierAccountabilityRequired",
        403,
        "Protected export verification requires a named signed-in caller.");

    /// <summary>The verification request exceeds the maximum synchronous payload size bound.</summary>
    public static readonly KernelError VerificationPayloadTooLarge = new(
        "K.ProtectedExport.VerificationPayloadTooLarge",
        413,
        "Protected export verification payload exceeds the maximum allowed size.");
}

/// <summary>Canonical metadata bound into a protected clinical export signature envelope (<c>CORE-NFR-710</c>).</summary>
public sealed record ProtectedExportMetadata(
    string PayloadSha256,
    string ContentType,
    string SubjectRef,
    DateTimeOffset GeneratedAtUtc,
    DateTimeOffset ValidAtUtc,
    DateTimeOffset KnownAtUtc,
    string Disclosure,
    bool HiddenMoreExist);

/// <summary>Asymmetrically signed envelope attesting to a protected clinical export payload or bundle manifest (<c>CORE-NFR-710</c>).</summary>
public sealed record ProtectedExportSignatureEnvelope(
    string PayloadSha256,
    string ContentType,
    string SubjectRef,
    DateTimeOffset GeneratedAtUtc,
    DateTimeOffset ValidAtUtc,
    DateTimeOffset KnownAtUtc,
    string Disclosure,
    bool HiddenMoreExist,
    string KeyId,
    string Algorithm,
    string EnvelopeVersion,
    string SignatureBase64);

/// <summary>Result of online or DB-free offline integrity verification of a protected clinical export (<c>CORE-NFR-710</c>).</summary>
public sealed record ExportIntegrityVerificationResult(
    bool IsValid,
    int VerifiedFileCount,
    string? FailedEntryPath,
    string? FailureCode,
    string? FailureReason,
    string? PayloadSha256)
{
    /// <summary>Creates a successful verification result.</summary>
    public static ExportIntegrityVerificationResult Valid(int verifiedFileCount, string payloadSha256) =>
        new(true, verifiedFileCount, null, null, null, payloadSha256);

    /// <summary>Creates a failed verification result with a deterministic machine-readable code.</summary>
    public static ExportIntegrityVerificationResult Invalid(
        string failureCode,
        string failureReason,
        string? failedEntryPath = null,
        int verifiedFileCount = 0,
        string? payloadSha256 = null) =>
        new(false, verifiedFileCount, failedEntryPath, failureCode, failureReason, payloadSha256);
}

/// <summary>
/// Kernel-side asymmetric signer for protected clinical exports (<c>ECDSA-P256-SHA256</c>, <c>CORE-NFR-710</c>).
/// Private signing keys remain isolated in the issuer host; verifiers hold only the public PEM key.
/// </summary>
public interface IProtectedExportSigner
{
    /// <summary>Active key identifier (<c>kid</c>) embedded into signed export envelopes and headers.</summary>
    string KeyId { get; }

    /// <summary>SubjectPublicKeyInfo PEM corresponding to the active signing key.</summary>
    string PublicKeyPem { get; }

    /// <summary>Cryptographic signature algorithm identifier (<c>ECDSA-P256-SHA256</c>).</summary>
    string Algorithm { get; }

    /// <summary>Pinned canonical envelope version identifier.</summary>
    string EnvelopeVersion { get; }

    /// <summary>True when backed by an explicitly configured PEM private key (required outside Development).</summary>
    bool IsExplicitlyConfigured { get; }

    /// <summary>
    /// All trusted verification public keys keyed by <c>kid</c>, including the active signing key and any retired
    /// verification-only public keys retained for previously issued exports (<c>CORE-NFR-710</c>).
    /// </summary>
    IReadOnlyDictionary<string, string> VerificationPublicKeys =>
        new Dictionary<string, string>(StringComparer.Ordinal) { [KeyId] = PublicKeyPem };

    /// <summary>Resolves a trusted verification public key PEM by <c>kid</c> (active or retired).</summary>
    bool TryGetVerificationPublicKey(string keyId, out string? publicKeyPem)
    {
        if (string.IsNullOrWhiteSpace(keyId))
        {
            publicKeyPem = null;
            return false;
        }

        return VerificationPublicKeys.TryGetValue(keyId.Trim(), out publicKeyPem);
    }

    /// <summary>Signs canonical export metadata with the host's ECDSA P-256 private key.</summary>
    ProtectedExportSignatureEnvelope Sign(ProtectedExportMetadata metadata);
}

/// <summary>
/// Pure, DB-free verifier for protected clinical exports and ZIP archive bundles (<c>CORE-NFR-710</c>).
/// </summary>
public interface IProtectedExportVerifier
{
    /// <summary>Verifies a raw single-file export payload against its detached <see cref="ProtectedExportSignatureEnvelope"/>.</summary>
    ExportIntegrityVerificationResult VerifyDetached(
        ReadOnlySpan<byte> payloadBytes,
        ProtectedExportSignatureEnvelope envelope,
        string publicKeyPem);

    /// <summary>Verifies a protected ZIP export archive (<c>manifest.json</c>, <c>manifest.signature.json</c>, and every member digest).</summary>
    ExportIntegrityVerificationResult VerifyZipArchive(
        Stream zipStream,
        string publicKeyPem);

    /// <summary>
    /// Verifies a protected ZIP export archive by resolving the public key for the <c>kid</c> declared in
    /// <c>manifest.signature.json</c> from <paramref name="publicKeysByKeyId"/> (supporting key rotation).
    /// </summary>
    ExportIntegrityVerificationResult VerifyZipArchive(
        Stream zipStream,
        IReadOnlyDictionary<string, string> publicKeysByKeyId);

    /// <summary>
    /// Verifies a protected ZIP export archive paired with a detached <see cref="ProtectedExportSignatureEnvelope"/>
    /// (verifying both the outer archive signature/digest and every file listed in <c>manifest.json</c>).
    /// </summary>
    ExportIntegrityVerificationResult VerifyZipArchive(
        Stream zipStream,
        ProtectedExportSignatureEnvelope detachedEnvelope,
        string publicKeyPem);

    /// <summary>
    /// Verifies a protected ZIP export archive paired with a detached <see cref="ProtectedExportSignatureEnvelope"/>
    /// by resolving the public key for <see cref="ProtectedExportSignatureEnvelope.KeyId"/> from
    /// <paramref name="publicKeysByKeyId"/> (supporting key rotation).
    /// </summary>
    ExportIntegrityVerificationResult VerifyZipArchive(
        Stream zipStream,
        ProtectedExportSignatureEnvelope detachedEnvelope,
        IReadOnlyDictionary<string, string> publicKeysByKeyId);
}

/// <summary>
/// Durable persistence port for detached <see cref="ProtectedExportSignatureEnvelope"/> sidecars
/// keyed by <c>(TenantId, StudyId, ArtifactVersionId)</c> (<c>CORE-NFR-710</c>, <c>K-XS-2</c>).
/// </summary>
public interface IExportSignatureSidecarStore
{
    /// <summary>Persists a detached export signature envelope idempotently for the given study export version.</summary>
    Task StoreAsync(
        TenantId tenant,
        StudyId studyId,
        ArtifactVersionId versionId,
        ProtectedExportSignatureEnvelope envelope,
        CancellationToken cancellationToken = default);

    /// <summary>Retrieves a previously persisted detached export signature envelope, or <c>null</c> if not found.</summary>
    Task<ProtectedExportSignatureEnvelope?> TryGetAsync(
        TenantId tenant,
        StudyId studyId,
        ArtifactVersionId versionId,
        CancellationToken cancellationToken = default);
}
