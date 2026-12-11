using System;
using System.Security.Cryptography;

using Cadence.Kernel.Recovery;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>Configuration options for HMAC-SHA256 signing of backup manifests and reconciliation certificates.</summary>
public sealed class RecoverySigningOptions
{
    /// <summary>Minimum signing secret length in bytes.</summary>
    public const int MinimumSecretBytes = RecoveryCanonicalSigner.MinimumSecretBytes;

    /// <summary>HMAC-SHA256 key bytes used to seal manifests and reconciliation certificates.</summary>
    public byte[] SigningKey { get; init; } = RandomNumberGenerator.GetBytes(MinimumSecretBytes);
}

/// <summary>
/// Canonical HMAC-SHA256 sealer and verifier for <see cref="BackupManifest"/> and
/// <see cref="ReconciliationCertificate"/> (<c>CORE-FEAT-753</c>, <c>CORE-FEAT-754</c>, <c>CORE-FEAT-755</c>).
/// </summary>
public sealed class RecoveryManifestSigner
{
    private readonly byte[] _key;

    public RecoveryManifestSigner(RecoverySigningOptions? options = null)
    {
        var candidate = options?.SigningKey;
        if (candidate is null || candidate.Length < RecoverySigningOptions.MinimumSecretBytes)
        {
            throw new ArgumentException(
                $"Recovery signing key must be at least {RecoverySigningOptions.MinimumSecretBytes} bytes.",
                nameof(options));
        }

        _key = [.. candidate];
    }

    public string ComputeManifestSeal(BackupManifest manifest) =>
        RecoveryCanonicalSigner.ComputeManifestSeal(_key, manifest);

    public bool VerifyManifestSeal(BackupManifest manifest) =>
        RecoveryCanonicalSigner.VerifyManifestSeal(_key, manifest);

    public string ComputeCertificateSignature(ReconciliationCertificate certificate) =>
        RecoveryCanonicalSigner.ComputeCertificateSignature(_key, certificate);

    public bool VerifyCertificateSignature(ReconciliationCertificate certificate) =>
        RecoveryCanonicalSigner.VerifyCertificateSignature(_key, certificate);
}
