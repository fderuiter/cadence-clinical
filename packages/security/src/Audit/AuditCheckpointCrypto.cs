using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Trust;

using Microsoft.Extensions.Hosting;

namespace Cadence.Security.Audit;

/// <summary>
/// Canonicalizes, signs (issuer private PEM), and offline-verifies (verifier public PEM)
/// <see cref="AuditCheckpointEnvelope"/> payloads using <see cref="AsymmetricSigner"/> (<c>ECDSA-P256-SHA256</c>).
/// </summary>
public static class AuditCheckpointCrypto
{
    /// <summary>Default asymmetric signature algorithm for audit checkpoints.</summary>
    public const string DefaultAlgorithm = DatabaseLockCertificateCrypto.DefaultAlgorithm;

    /// <summary>Pinned canonical envelope version identifier.</summary>
    public const string EnvelopeVersionV1 = "cadence.kernel.audit-checkpoint/v1";

    /// <summary>Builds deterministic UTF-8 canonical JSON payload bytes for checkpoint signing and verification.</summary>
    public static byte[] BuildCanonicalPayloadBytes(
        Guid checkpointId,
        TenantId tenantId,
        string chainId,
        long entryCount,
        string finalDigest,
        DateTimeOffset cutoffAtUtc,
        DateTimeOffset sealedAtUtc,
        string sealedBy,
        string keyId,
        string algorithm,
        string envelopeVersion)
    {
        var json = new JsonObject
        {
            ["algorithm"] = algorithm,
            ["chain_id"] = chainId,
            ["checkpoint_id"] = checkpointId.ToString("D"),
            ["cutoff_at_utc"] = KernelAuditCanonicalHash.FormatTime(cutoffAtUtc),
            ["entry_count"] = entryCount,
            ["envelope_version"] = envelopeVersion,
            ["final_digest"] = finalDigest,
            ["key_id"] = keyId,
            ["sealed_at_utc"] = KernelAuditCanonicalHash.FormatTime(sealedAtUtc),
            ["sealed_by"] = sealedBy,
            ["tenant_id"] = tenantId.Value.ToString("D"),
        }.ToJsonString();

        string canonical = ContentHash.Canonicalize(json);
        return Encoding.UTF8.GetBytes(canonical);
    }

    /// <summary>Verifies an <see cref="AuditCheckpointEnvelope"/> signature against an independently supplied public PEM key.</summary>
    public static bool VerifyEnvelopeSignature(
        AuditCheckpointEnvelope checkpoint,
        string publicKeyPem,
        out string? failureReason)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);

        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            failureReason = "Audit checkpoint verification public key PEM is required.";
            return false;
        }

        if (checkpoint.CheckpointId == Guid.Empty
            || checkpoint.TenantId.IsEmpty
            || string.IsNullOrWhiteSpace(checkpoint.ChainId)
            || checkpoint.EntryCount < 0
            || string.IsNullOrWhiteSpace(checkpoint.FinalDigest)
            || string.IsNullOrWhiteSpace(checkpoint.SealedBy)
            || string.IsNullOrWhiteSpace(checkpoint.KeyId)
            || string.IsNullOrWhiteSpace(checkpoint.Algorithm)
            || string.IsNullOrWhiteSpace(checkpoint.EnvelopeVersion)
            || string.IsNullOrWhiteSpace(checkpoint.SignatureBase64))
        {
            failureReason = "Audit checkpoint envelope is missing required fields.";
            return false;
        }

        if (!string.Equals(checkpoint.Algorithm, DefaultAlgorithm, StringComparison.Ordinal))
        {
            failureReason = $"Unsupported audit checkpoint algorithm '{checkpoint.Algorithm}'.";
            return false;
        }

        if (!string.Equals(checkpoint.EnvelopeVersion, EnvelopeVersionV1, StringComparison.Ordinal))
        {
            failureReason = $"Unsupported audit checkpoint envelope version '{checkpoint.EnvelopeVersion}'.";
            return false;
        }

        byte[] payloadBytes = BuildCanonicalPayloadBytes(
            checkpoint.CheckpointId,
            checkpoint.TenantId,
            checkpoint.ChainId,
            checkpoint.EntryCount,
            checkpoint.FinalDigest,
            checkpoint.CutoffAtUtc,
            checkpoint.SealedAtUtc,
            checkpoint.SealedBy,
            checkpoint.KeyId,
            checkpoint.Algorithm,
            checkpoint.EnvelopeVersion);

        if (!TryImportNistP256PublicKey(publicKeyPem, out ECDsa? ecdsa, out string? keyFailure))
        {
            failureReason = keyFailure;
            return false;
        }

        using (ecdsa)
        {
            byte[] signatureBytes;
            try
            {
                signatureBytes = Convert.FromBase64String(checkpoint.SignatureBase64);
            }
            catch (FormatException)
            {
                failureReason = "Audit checkpoint signature is not valid Base64.";
                return false;
            }

            if (!ecdsa!.VerifyData(payloadBytes, signatureBytes, HashAlgorithmName.SHA256))
            {
                failureReason = "Audit checkpoint asymmetric signature verification failed.";
                return false;
            }
        }

        failureReason = null;
        return true;
    }

    internal static bool IsNistP256(ECDsa ecdsa)
    {
        if (ecdsa.KeySize != 256)
        {
            return false;
        }

        ECParameters parameters = ecdsa.ExportParameters(includePrivateParameters: false);
        string? actualOid = parameters.Curve.Oid?.Value;
        string? expectedOid = ECCurve.NamedCurves.nistP256.Oid?.Value;
        return !string.IsNullOrWhiteSpace(actualOid)
            && string.Equals(actualOid, expectedOid, StringComparison.Ordinal);
    }

    internal static bool TryImportNistP256PublicKey(string publicKeyPem, out ECDsa? ecdsa, out string? failureReason)
    {
        ecdsa = null;
        ReadOnlySpan<char> span = publicKeyPem.AsSpan().Trim();
        if (!PemEncoding.TryFind(span, out PemFields fields))
        {
            failureReason = "Audit checkpoint verification key must be a valid SubjectPublicKeyInfo PUBLIC KEY PEM.";
            return false;
        }

        ReadOnlySpan<char> label = span[fields.Label];
        if (!label.Equals("PUBLIC KEY", StringComparison.Ordinal))
        {
            failureReason = $"Audit checkpoint verification requires a SubjectPublicKeyInfo 'PUBLIC KEY' PEM (rejected '{label.ToString()}').";
            return false;
        }

        if (PemEncoding.TryFind(span[fields.Location.End..], out _))
        {
            failureReason = "Audit checkpoint verification key must contain a single SubjectPublicKeyInfo PUBLIC KEY PEM block.";
            return false;
        }

        byte[] spkiBytes;
        try
        {
            spkiBytes = Convert.FromBase64String(span[fields.Base64Data].ToString());
        }
        catch (FormatException)
        {
            failureReason = "Audit checkpoint verification public key PEM contains invalid Base64.";
            return false;
        }

        ECDsa candidate = ECDsa.Create();
        try
        {
            candidate.ImportSubjectPublicKeyInfo(spkiBytes, out int bytesRead);
            if (bytesRead != spkiBytes.Length)
            {
                candidate.Dispose();
                failureReason = "Audit checkpoint verification public key PEM contains trailing data.";
                return false;
            }

            if (!IsNistP256(candidate))
            {
                candidate.Dispose();
                failureReason = "Audit checkpoint verification public key must use NIST P-256 (secp256r1).";
                return false;
            }

            ecdsa = candidate;
            failureReason = null;
            return true;
        }
        catch (CryptographicException)
        {
            candidate.Dispose();
            failureReason = "Audit checkpoint verification public key is not a valid ECDSA NIST P-256 SubjectPublicKeyInfo key.";
            return false;
        }
    }

    internal static ECDsa ImportValidatedNistP256PrivateKey(string privateKeyPem, string paramName)
    {
        ReadOnlySpan<char> span = privateKeyPem.AsSpan().Trim();
        if (!PemEncoding.TryFind(span, out PemFields fields))
        {
            throw new ArgumentException("Audit checkpoint private key must be a valid PKCS#8 or EC private key PEM.", paramName);
        }

        ReadOnlySpan<char> label = span[fields.Label];
        bool isPkcs8 = label.Equals("PRIVATE KEY", StringComparison.Ordinal);
        bool isSec1 = label.Equals("EC PRIVATE KEY", StringComparison.Ordinal);
        if (!isPkcs8 && !isSec1)
        {
            throw new ArgumentException(
                $"Audit checkpoint signing requires a 'PRIVATE KEY' or 'EC PRIVATE KEY' PEM (rejected '{label.ToString()}').",
                paramName);
        }

        if (PemEncoding.TryFind(span[fields.Location.End..], out _))
        {
            throw new ArgumentException("Audit checkpoint private key PEM must contain a single PEM block.", paramName);
        }

        byte[] keyBytes;
        try
        {
            keyBytes = Convert.FromBase64String(span[fields.Base64Data].ToString());
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("Audit checkpoint private key PEM contains invalid Base64.", paramName, ex);
        }

        ECDsa ecdsa = ECDsa.Create();
        try
        {
            int bytesRead;
            if (isPkcs8)
            {
                ecdsa.ImportPkcs8PrivateKey(keyBytes, out bytesRead);
            }
            else
            {
                ecdsa.ImportECPrivateKey(keyBytes, out bytesRead);
            }

            if (bytesRead != keyBytes.Length)
            {
                throw new ArgumentException("Audit checkpoint private key PEM contains trailing data.", paramName);
            }

            ECParameters privateParams = ecdsa.ExportParameters(includePrivateParameters: true);
            if (privateParams.D is not { Length: > 0 } || !IsNistP256(ecdsa))
            {
                throw new ArgumentException("Audit checkpoint private key must be an ECDSA NIST P-256 (secp256r1) private key.", paramName);
            }

            return ecdsa;
        }
        catch (CryptographicException ex)
        {
            ecdsa.Dispose();
            throw new ArgumentException("Audit checkpoint private key is not a valid ECDSA NIST P-256 private key.", paramName, ex);
        }
        catch
        {
            ecdsa.Dispose();
            throw;
        }
    }
}

/// <summary>Configuration environment variable names for <see cref="AsymmetricAuditCheckpointSigner"/>.</summary>
public sealed class AuditCheckpointSignerOptions
{
    /// <summary>PKCS#8 ECDSA P-256 private key PEM used to sign audit checkpoints (issuer-only).</summary>
    public const string PrivateKeyPemEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_PRIVATE_KEY_PEM"; // pragma: allowlist secret

    /// <summary>Optional SubjectPublicKeyInfo PEM distributed to independent verifiers.</summary>
    public const string PublicKeyPemEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_PUBLIC_KEY_PEM";

    /// <summary>Optional explicit key identifier (<c>kid</c>) embedded into signed checkpoints.</summary>
    public const string KeyIdEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_KEY_ID";

    /// <summary>Optional JSON object mapping retired <c>kid</c> values to SubjectPublicKeyInfo ECDSA P-256 PEM keys for verification after rotation.</summary>
    public const string RetiredPublicKeysJsonEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_RETIRED_PUBLIC_KEYS_JSON";

    public string? PrivateKeyPem { get; set; }

    public string? KeyId { get; set; }

    public string? RetiredPublicKeysJson { get; set; }

    /// <summary>Parses a JSON object mapping retired <c>kid</c> values to SubjectPublicKeyInfo ECDSA P-256 PEM strings.</summary>
    public static IReadOnlyDictionary<string, string>? ParseRetiredPublicKeysJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException(
                $"Invalid JSON in {RetiredPublicKeysJsonEnvironmentVariable}: {ex.Message}",
                nameof(json),
                ex);
        }
    }
}

/// <summary>
/// Asymmetric <c>ECDSA-P256-SHA256</c> signer for <see cref="AuditCheckpointEnvelope"/> payloads.
/// Uses the explicitly configured private PEM key when supplied, or an ephemeral runtime P-256 keypair in
/// Development/tests (<see cref="IsExplicitlyConfigured"/> is false, causing <see cref="AuditCheckpointKeyStartupCheck"/>
/// to fail closed outside Development).
/// </summary>
public sealed class AsymmetricAuditCheckpointSigner : IAuditCheckpointSigner
{
    private readonly string _privateKeyPem;

    public AsymmetricAuditCheckpointSigner(string? privateKeyPem = null, string? keyId = null)
    {
        if (string.IsNullOrWhiteSpace(privateKeyPem))
        {
            using var generated = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            _privateKeyPem = generated.ExportPkcs8PrivateKeyPem();
            PublicKeyPem = generated.ExportSubjectPublicKeyInfoPem();
            IsExplicitlyConfigured = false;
        }
        else
        {
            _privateKeyPem = privateKeyPem.Trim();
            using ECDsa ecdsa = AuditCheckpointCrypto.ImportValidatedNistP256PrivateKey(_privateKeyPem, nameof(privateKeyPem));
            PublicKeyPem = ecdsa.ExportSubjectPublicKeyInfoPem();
            IsExplicitlyConfigured = true;
        }

        Algorithm = AuditCheckpointCrypto.DefaultAlgorithm;
        string thumbprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(PublicKeyPem)))[..12];
        KeyId = string.IsNullOrWhiteSpace(keyId) ? $"audit-ckpt-{thumbprint}" : keyId.Trim();
    }

    /// <inheritdoc />
    public string KeyId { get; }

    /// <inheritdoc />
    public string PublicKeyPem { get; }

    /// <inheritdoc />
    public string Algorithm { get; }

    /// <inheritdoc />
    public bool IsExplicitlyConfigured { get; }

    /// <inheritdoc />
    public AuditCheckpointEnvelope Sign(
        Guid checkpointId,
        TenantId tenantId,
        string chainId,
        long entryCount,
        string finalDigest,
        DateTimeOffset cutoffAtUtc,
        DateTimeOffset sealedAtUtc,
        string sealedBy)
    {
        if (checkpointId == Guid.Empty)
        {
            throw new ArgumentException("CheckpointId must not be empty.", nameof(checkpointId));
        }

        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must not be empty.", nameof(tenantId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(chainId);
        ArgumentOutOfRangeException.ThrowIfNegative(entryCount);
        ArgumentException.ThrowIfNullOrWhiteSpace(finalDigest);
        ArgumentException.ThrowIfNullOrWhiteSpace(sealedBy);

        byte[] payloadBytes = AuditCheckpointCrypto.BuildCanonicalPayloadBytes(
            checkpointId,
            tenantId,
            chainId,
            entryCount,
            finalDigest,
            cutoffAtUtc,
            sealedAtUtc,
            sealedBy,
            KeyId,
            Algorithm,
            AuditCheckpointCrypto.EnvelopeVersionV1);

        using ECDsa ecdsa = AuditCheckpointCrypto.ImportValidatedNistP256PrivateKey(_privateKeyPem, nameof(_privateKeyPem));
        string signatureBase64 = Convert.ToBase64String(ecdsa.SignData(payloadBytes, HashAlgorithmName.SHA256));

        return new AuditCheckpointEnvelope(
            checkpointId,
            tenantId,
            chainId,
            entryCount,
            finalDigest,
            cutoffAtUtc,
            sealedAtUtc,
            sealedBy,
            KeyId,
            Algorithm,
            AuditCheckpointCrypto.EnvelopeVersionV1,
            signatureBase64);
    }
}

/// <summary>
/// Fail-closed startup guard refusing to boot outside <c>Development</c> when <see cref="IAuditCheckpointSigner"/>
/// is not backed by an explicitly configured asymmetric private key PEM (mirroring <c>GxPSignatureKeyStartupCheck</c>).
/// </summary>
public sealed class AuditCheckpointKeyStartupCheck(
    IAuditCheckpointSigner signer,
    IHostEnvironment environment) : IHostedLifecycleService
{
    /// <inheritdoc />
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Validate();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StartedAsync(CancellationToken cancellationToken) => StartAsync(cancellationToken);

    /// <inheritdoc />
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void Validate()
    {
        if (environment.IsDevelopment() || signer.IsExplicitlyConfigured)
        {
            return;
        }

        throw new InvalidOperationException(
            $"Audit checkpoint ECDSA private key is not explicitly configured outside Development. " +
            $"Configure {AuditCheckpointSignerOptions.PrivateKeyPemEnvironmentVariable} with a PKCS#8 ECDSA P-256 private key PEM.");
    }
}
