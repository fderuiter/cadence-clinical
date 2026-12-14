using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Exports;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Trust;
using Cadence.Security.Audit;

using Microsoft.Extensions.Hosting;

namespace Cadence.Security.Exports;

/// <summary>
/// Canonicalizes, signs (issuer private PEM), and offline-verifies (verifier public PEM)
/// <see cref="ProtectedExportSignatureEnvelope"/> payloads using <c>ECDSA-P256-SHA256</c> (<c>CORE-NFR-710</c>).
/// </summary>
public static class ProtectedExportCrypto
{
    /// <summary>Default asymmetric signature algorithm for protected exports.</summary>
    public const string DefaultAlgorithm = AuditCheckpointCrypto.DefaultAlgorithm;

    /// <summary>Pinned canonical envelope version identifier.</summary>
    public const string EnvelopeVersionV1 = "cadence.kernel.protected-export/v1";

    /// <summary>Archive member name for the bundle manifest.</summary>
    public const string ManifestEntryName = "manifest.json";

    /// <summary>Archive member name for the signed manifest envelope.</summary>
    public const string ManifestSignatureEntryName = "manifest.signature.json";

    /// <summary>Builds deterministic UTF-8 canonical JSON payload bytes for protected export signing and verification.</summary>
    public static byte[] BuildCanonicalPayloadBytes(
        ProtectedExportMetadata metadata,
        string keyId,
        string algorithm,
        string envelopeVersion)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        var json = new JsonObject
        {
            ["algorithm"] = algorithm,
            ["content_type"] = metadata.ContentType,
            ["disclosure"] = metadata.Disclosure,
            ["envelope_version"] = envelopeVersion,
            ["generated_at_utc"] = KernelAuditCanonicalHash.FormatTime(metadata.GeneratedAtUtc),
            ["hidden_more_exist"] = metadata.HiddenMoreExist,
            ["key_id"] = keyId,
            ["known_at_utc"] = KernelAuditCanonicalHash.FormatTime(metadata.KnownAtUtc),
            ["payload_sha256"] = metadata.PayloadSha256.ToLowerInvariant(),
            ["subject_ref"] = metadata.SubjectRef,
            ["valid_at_utc"] = KernelAuditCanonicalHash.FormatTime(metadata.ValidAtUtc),
        }.ToJsonString();

        string canonical = ContentHash.Canonicalize(json);
        return Encoding.UTF8.GetBytes(canonical);
    }

    /// <summary>Verifies a <see cref="ProtectedExportSignatureEnvelope"/> signature against an independently supplied public PEM key.</summary>
    public static bool VerifyEnvelopeSignature(
        ProtectedExportSignatureEnvelope envelope,
        string publicKeyPem,
        out string? failureCode,
        out string? failureReason)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            failureCode = "missing_public_key";
            failureReason = "Protected export verification public key PEM is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(envelope.PayloadSha256)
            || string.IsNullOrWhiteSpace(envelope.ContentType)
            || string.IsNullOrWhiteSpace(envelope.SubjectRef)
            || string.IsNullOrWhiteSpace(envelope.Disclosure)
            || string.IsNullOrWhiteSpace(envelope.KeyId)
            || string.IsNullOrWhiteSpace(envelope.Algorithm)
            || string.IsNullOrWhiteSpace(envelope.EnvelopeVersion)
            || string.IsNullOrWhiteSpace(envelope.SignatureBase64))
        {
            failureCode = "invalid_envelope";
            failureReason = "Protected export signature envelope is missing required fields.";
            return false;
        }

        if (!string.Equals(envelope.Algorithm, DefaultAlgorithm, StringComparison.Ordinal))
        {
            failureCode = "unsupported_algorithm";
            failureReason = $"Unsupported protected export algorithm '{envelope.Algorithm}'.";
            return false;
        }

        if (!string.Equals(envelope.EnvelopeVersion, EnvelopeVersionV1, StringComparison.Ordinal))
        {
            failureCode = "unsupported_envelope_version";
            failureReason = $"Unsupported protected export envelope version '{envelope.EnvelopeVersion}'.";
            return false;
        }

        var metadata = new ProtectedExportMetadata(
            envelope.PayloadSha256,
            envelope.ContentType,
            envelope.SubjectRef,
            envelope.GeneratedAtUtc,
            envelope.ValidAtUtc,
            envelope.KnownAtUtc,
            envelope.Disclosure,
            envelope.HiddenMoreExist);

        byte[] canonicalBytes = BuildCanonicalPayloadBytes(
            metadata,
            envelope.KeyId,
            envelope.Algorithm,
            envelope.EnvelopeVersion);

        if (!AuditCheckpointCrypto.TryImportNistP256PublicKey(publicKeyPem, out ECDsa? ecdsa, out string? keyFailure))
        {
            failureCode = "invalid_public_key";
            failureReason = keyFailure;
            return false;
        }

        using (ecdsa)
        {
            byte[] signatureBytes;
            try
            {
                signatureBytes = Convert.FromBase64String(envelope.SignatureBase64);
            }
            catch (FormatException)
            {
                failureCode = "invalid_signature_encoding";
                failureReason = "Protected export signature is not valid Base64.";
                return false;
            }

            if (!ecdsa!.VerifyData(canonicalBytes, signatureBytes, HashAlgorithmName.SHA256))
            {
                failureCode = "invalid_signature";
                failureReason = "Protected export asymmetric ECDSA-P256-SHA256 signature verification failed.";
                return false;
            }
        }

        failureCode = null;
        failureReason = null;
        return true;
    }

    /// <summary>Serializes a <see cref="ProtectedExportSignatureEnvelope"/> to UTF-8 JSON bytes (Native AOT-safe).</summary>
    public static byte[] SerializeEnvelopeUtf8(ProtectedExportSignatureEnvelope envelope) // deid-ignore
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return JsonSerializer.SerializeToUtf8Bytes(envelope, ProtectedExportJsonContext.Default.ProtectedExportSignatureEnvelope); // deid-ignore
    }

    /// <summary>Deserializes a <see cref="ProtectedExportSignatureEnvelope"/> from UTF-8 JSON bytes (Native AOT-safe).</summary>
    public static ProtectedExportSignatureEnvelope? DeserializeEnvelope(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize(utf8Json, ProtectedExportJsonContext.Default.ProtectedExportSignatureEnvelope);
}

/// <summary>Configuration environment variable names for <see cref="AsymmetricProtectedExportSigner"/>.</summary>
public sealed class ProtectedExportSignerOptions
{
    /// <summary>PKCS#8 ECDSA P-256 private key PEM used to sign protected clinical exports (issuer-only).</summary>
    public const string PrivateKeyPemEnvironmentVariable = "CADENCE_EXPORT_SIGNING_PRIVATE_KEY_PEM"; // pragma: allowlist secret

    /// <summary>Optional SubjectPublicKeyInfo PEM distributed to independent verifiers.</summary>
    public const string PublicKeyPemEnvironmentVariable = "CADENCE_EXPORT_SIGNING_PUBLIC_KEY_PEM";

    /// <summary>Optional explicit key identifier (<c>kid</c>) embedded into signed export envelopes and headers.</summary>
    public const string KeyIdEnvironmentVariable = "CADENCE_EXPORT_SIGNING_KEY_ID";

    /// <summary>Optional JSON object mapping retired <c>kid</c> values to SubjectPublicKeyInfo ECDSA P-256 PEM keys for verification after rotation.</summary>
    public const string RetiredPublicKeysJsonEnvironmentVariable = "CADENCE_EXPORT_SIGNING_RETIRED_PUBLIC_KEYS_JSON";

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

        Dictionary<string, string>? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize(json, ProtectedExportJsonContext.Default.DictionaryStringString);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException(
                $"Invalid JSON in {RetiredPublicKeysJsonEnvironmentVariable}: {ex.Message}",
                nameof(json),
                ex);
        }

        return parsed;
    }
}

/// <summary>
/// Asymmetric <c>ECDSA-P256-SHA256</c> signer for <see cref="ProtectedExportSignatureEnvelope"/> payloads (<c>CORE-NFR-710</c>).
/// </summary>
public sealed class AsymmetricProtectedExportSigner : IProtectedExportSigner
{
    private const int MaxCachedSignatures = 4096;
    private readonly string _privateKeyPem;
    private readonly ConcurrentDictionary<string, string> _signatureCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _verificationPublicKeys = new(StringComparer.Ordinal);

    public AsymmetricProtectedExportSigner(
        string? privateKeyPem = null,
        string? keyId = null,
        IReadOnlyDictionary<string, string>? retiredPublicKeys = null)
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

        Algorithm = ProtectedExportCrypto.DefaultAlgorithm;
        EnvelopeVersion = ProtectedExportCrypto.EnvelopeVersionV1;
        string thumbprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(PublicKeyPem)))[..12];
        KeyId = string.IsNullOrWhiteSpace(keyId) ? $"export-sig-{thumbprint}" : keyId.Trim();

        if (retiredPublicKeys is not null)
        {
            foreach (KeyValuePair<string, string> entry in retiredPublicKeys)
            {
                if (string.IsNullOrWhiteSpace(entry.Key))
                {
                    throw new ArgumentException("Retired protected export verification key id cannot be empty.", nameof(retiredPublicKeys));
                }

                if (!AuditCheckpointCrypto.TryImportNistP256PublicKey(entry.Value, out ECDsa? retiredKey, out string? failureReason))
                {
                    throw new ArgumentException(
                        $"Retired protected export verification key '{entry.Key}' is invalid: {failureReason}",
                        nameof(retiredPublicKeys));
                }

                using (retiredKey)
                {
                    _verificationPublicKeys[entry.Key.Trim()] = entry.Value.Trim();
                }
            }
        }

        _verificationPublicKeys[KeyId] = PublicKeyPem;
    }

    /// <inheritdoc />
    public string KeyId { get; }

    /// <inheritdoc />
    public string PublicKeyPem { get; }

    /// <inheritdoc />
    public string Algorithm { get; }

    /// <inheritdoc />
    public string EnvelopeVersion { get; }

    /// <inheritdoc />
    public bool IsExplicitlyConfigured { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> VerificationPublicKeys => _verificationPublicKeys;

    /// <inheritdoc />
    public bool TryGetVerificationPublicKey(string keyId, out string? publicKeyPem)
    {
        if (string.IsNullOrWhiteSpace(keyId))
        {
            publicKeyPem = null;
            return false;
        }

        return _verificationPublicKeys.TryGetValue(keyId.Trim(), out publicKeyPem);
    }

    /// <inheritdoc />
    public ProtectedExportSignatureEnvelope Sign(ProtectedExportMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentException.ThrowIfNullOrWhiteSpace(metadata.PayloadSha256);
        ArgumentException.ThrowIfNullOrWhiteSpace(metadata.ContentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(metadata.SubjectRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(metadata.Disclosure);

        string normalizedHash = metadata.PayloadSha256.Trim().ToLowerInvariant();
        var normalizedMetadata = metadata with { PayloadSha256 = normalizedHash };
        byte[] canonicalBytes = ProtectedExportCrypto.BuildCanonicalPayloadBytes(
            normalizedMetadata,
            KeyId,
            Algorithm,
            EnvelopeVersion);

        string cacheKey = Convert.ToHexStringLower(SHA256.HashData(canonicalBytes));
        if (!_signatureCache.TryGetValue(cacheKey, out string? signatureBase64))
        {
            using ECDsa ecdsa = AuditCheckpointCrypto.ImportValidatedNistP256PrivateKey(_privateKeyPem, nameof(_privateKeyPem));
            signatureBase64 = Convert.ToBase64String(ecdsa.SignData(canonicalBytes, HashAlgorithmName.SHA256));
            if (_signatureCache.Count >= MaxCachedSignatures)
            {
                _signatureCache.Clear();
            }

            _signatureCache[cacheKey] = signatureBase64;
        }

        return new ProtectedExportSignatureEnvelope(
            normalizedHash,
            metadata.ContentType,
            metadata.SubjectRef,
            metadata.GeneratedAtUtc,
            metadata.ValidAtUtc,
            metadata.KnownAtUtc,
            metadata.Disclosure,
            metadata.HiddenMoreExist,
            KeyId,
            Algorithm,
            EnvelopeVersion,
            signatureBase64);
    }
}

/// <summary>
/// Fail-closed startup guard refusing to boot outside <c>Development</c>/<c>Testing</c> when
/// <see cref="IProtectedExportSigner"/> is not backed by an explicitly configured asymmetric private key PEM.
/// </summary>
public sealed class ProtectedExportKeyStartupCheck(
    IProtectedExportSigner signer,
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
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing") || signer.IsExplicitlyConfigured)
        {
            return;
        }

        throw new InvalidOperationException(
            $"Protected export ECDSA private key is not explicitly configured outside Development. " +
            $"Configure {ProtectedExportSignerOptions.PrivateKeyPemEnvironmentVariable} with a PKCS#8 ECDSA P-256 private key PEM.");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true)]
[JsonSerializable(typeof(ProtectedExportSignatureEnvelope))]
[JsonSerializable(typeof(ExportArchiveManifestDocument))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class ProtectedExportJsonContext : JsonSerializerContext;
