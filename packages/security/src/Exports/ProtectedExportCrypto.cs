using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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

/// <summary>Pure, DB-free verifier for detached protected exports and signed ZIP export archives (<c>CORE-NFR-710</c>).</summary>
public sealed class AsymmetricProtectedExportVerifier : IProtectedExportVerifier
{
    /// <summary>Shared stateless verifier instance.</summary>
    public static readonly AsymmetricProtectedExportVerifier Instance = new();

    /// <inheritdoc />
    public ExportIntegrityVerificationResult VerifyDetached(
        ReadOnlySpan<byte> payloadBytes,
        ProtectedExportSignatureEnvelope envelope,
        string publicKeyPem)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        string actualSha256 = Convert.ToHexStringLower(SHA256.HashData(payloadBytes));
        if (!ProtectedExportCrypto.VerifyEnvelopeSignature(envelope, publicKeyPem, out string? code, out string? reason))
        {
            return ExportIntegrityVerificationResult.Invalid(
                code ?? "invalid_signature",
                reason ?? "Protected export signature verification failed.",
                payloadSha256: actualSha256);
        }

        if (!string.Equals(actualSha256, envelope.PayloadSha256, StringComparison.OrdinalIgnoreCase))
        {
            return ExportIntegrityVerificationResult.Invalid(
                "payload_digest_mismatch",
                $"Protected export SHA-256 digest mismatch (expected {envelope.PayloadSha256}, actual {actualSha256}).",
                payloadSha256: actualSha256);
        }

        return ExportIntegrityVerificationResult.Valid(1, actualSha256);
    }

    /// <summary>Maximum uncompressed byte length allowed for <c>manifest.json</c> (10 MiB).</summary>
    public const int MaxManifestBytes = 10 * 1024 * 1024;

    /// <summary>Maximum uncompressed byte length allowed for <c>manifest.signature.json</c> (64 KiB).</summary>
    public const int MaxSignatureEnvelopeBytes = 64 * 1024;

    /// <inheritdoc />
    public ExportIntegrityVerificationResult VerifyZipArchive(Stream zipStream, string publicKeyPem)
    {
        ArgumentNullException.ThrowIfNull(zipStream);

        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            return ExportIntegrityVerificationResult.Invalid(
                "missing_public_key",
                "Protected export verification public key PEM is required.");
        }

        return VerifyZipArchiveCore(zipStream, _ => (publicKeyPem, null, null));
    }

    /// <inheritdoc />
    public ExportIntegrityVerificationResult VerifyZipArchive(
        Stream zipStream,
        IReadOnlyDictionary<string, string> publicKeysByKeyId)
    {
        ArgumentNullException.ThrowIfNull(zipStream);
        ArgumentNullException.ThrowIfNull(publicKeysByKeyId);

        if (publicKeysByKeyId.Count == 0)
        {
            return ExportIntegrityVerificationResult.Invalid(
                "missing_public_key",
                "Protected export verification key ring is empty.");
        }

        return VerifyZipArchiveCore(
            zipStream,
            keyId =>
            {
                if (!string.IsNullOrWhiteSpace(keyId)
                    && publicKeysByKeyId.TryGetValue(keyId.Trim(), out string? pem)
                    && !string.IsNullOrWhiteSpace(pem))
                {
                    return (pem, null, null);
                }

                return (
                    null,
                    "unknown_key_id",
                    $"Export signature key id '{keyId}' is not in the host's trusted verification key ring.");
            });
    }

    private ExportIntegrityVerificationResult VerifyZipArchiveCore(
        Stream zipStream,
        Func<string, (string? PublicKeyPem, string? FailureCode, string? FailureReason)> resolvePublicKey)
    {
        try
        {
            using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);

            // Reject duplicate member names (normalized for case and path separators) before reading any entry.
            var entriesByNormalizedPath = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string normalizedPath = NormalizeArchiveEntryPath(entry.FullName);
                if (!entriesByNormalizedPath.TryAdd(normalizedPath, entry))
                {
                    return ExportIntegrityVerificationResult.Invalid(
                        "duplicate_archive_member",
                        $"Archive contains duplicate member '{entry.FullName}'.",
                        entry.FullName);
                }
            }

            if (!entriesByNormalizedPath.TryGetValue(ProtectedExportCrypto.ManifestEntryName, out ZipArchiveEntry? manifestEntry)
                || !string.Equals(NormalizeArchiveEntryPath(manifestEntry.FullName), ProtectedExportCrypto.ManifestEntryName, StringComparison.Ordinal))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "missing_manifest",
                    $"Archive is missing required '{ProtectedExportCrypto.ManifestEntryName}'.",
                    ProtectedExportCrypto.ManifestEntryName);
            }

            if (!entriesByNormalizedPath.TryGetValue(ProtectedExportCrypto.ManifestSignatureEntryName, out ZipArchiveEntry? sigEntry)
                || !string.Equals(NormalizeArchiveEntryPath(sigEntry.FullName), ProtectedExportCrypto.ManifestSignatureEntryName, StringComparison.Ordinal))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "missing_manifest_signature",
                    $"Archive is missing required '{ProtectedExportCrypto.ManifestSignatureEntryName}'.",
                    ProtectedExportCrypto.ManifestSignatureEntryName);
            }

            if (!TryReadBoundedEntryBytes(manifestEntry, MaxManifestBytes, out byte[]? manifestBytes))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "manifest_too_large",
                    $"'{ProtectedExportCrypto.ManifestEntryName}' exceeds the maximum allowed size of {MaxManifestBytes} bytes.",
                    ProtectedExportCrypto.ManifestEntryName);
            }

            if (!TryReadBoundedEntryBytes(sigEntry, MaxSignatureEnvelopeBytes, out byte[]? sigBytes))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "manifest_signature_too_large",
                    $"'{ProtectedExportCrypto.ManifestSignatureEntryName}' exceeds the maximum allowed size of {MaxSignatureEnvelopeBytes} bytes.",
                    ProtectedExportCrypto.ManifestSignatureEntryName);
            }

            ProtectedExportSignatureEnvelope? envelope;
            try
            {
                envelope = ProtectedExportCrypto.DeserializeEnvelope(sigBytes!);
            }
            catch (JsonException ex)
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "malformed_manifest_signature",
                    $"Failed to parse '{ProtectedExportCrypto.ManifestSignatureEntryName}': {ex.Message}",
                    ProtectedExportCrypto.ManifestSignatureEntryName);
            }

            if (envelope is null)
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "malformed_manifest_signature",
                    $"'{ProtectedExportCrypto.ManifestSignatureEntryName}' is empty or null.",
                    ProtectedExportCrypto.ManifestSignatureEntryName);
            }

            (string? resolvedPublicKeyPem, string? keyFailureCode, string? keyFailureReason) = resolvePublicKey(envelope.KeyId);
            if (string.IsNullOrWhiteSpace(resolvedPublicKeyPem))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    keyFailureCode ?? "missing_public_key",
                    keyFailureReason ?? "Protected export verification public key PEM is required.",
                    ProtectedExportCrypto.ManifestSignatureEntryName);
            }

            ExportIntegrityVerificationResult manifestCheck = VerifyDetached(manifestBytes!, envelope, resolvedPublicKeyPem);
            if (!manifestCheck.IsValid)
            {
                return manifestCheck with { FailedEntryPath = ProtectedExportCrypto.ManifestEntryName };
            }

            ExportArchiveManifestDocument? manifestDoc;
            try
            {
                manifestDoc = JsonSerializer.Deserialize(
                    manifestBytes!,
                    ProtectedExportJsonContext.Default.ExportArchiveManifestDocument);
            }
            catch (JsonException ex)
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "malformed_manifest",
                    $"Failed to parse '{ProtectedExportCrypto.ManifestEntryName}': {ex.Message}",
                    ProtectedExportCrypto.ManifestEntryName,
                    payloadSha256: manifestCheck.PayloadSha256);
            }

            if (manifestDoc?.Files is null || manifestDoc.Files.Count == 0)
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "empty_manifest_files",
                    $"'{ProtectedExportCrypto.ManifestEntryName}' lists zero files.",
                    ProtectedExportCrypto.ManifestEntryName,
                    payloadSha256: manifestCheck.PayloadSha256);
            }

            var expectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ProtectedExportCrypto.ManifestEntryName,
                ProtectedExportCrypto.ManifestSignatureEntryName,
            };

            int verifiedFiles = 0;
            foreach (ExportArchiveManifestFile file in manifestDoc.Files)
            {
                if (string.IsNullOrWhiteSpace(file.Path) || string.IsNullOrWhiteSpace(file.Sha256) || file.ByteLength < 0)
                {
                    return ExportIntegrityVerificationResult.Invalid(
                        "invalid_manifest_entry",
                        "Manifest contains a file entry missing path, sha256, or valid byte_length.",
                        file.Path,
                        verifiedFiles,
                        manifestCheck.PayloadSha256);
                }

                string normalizedFilePath = NormalizeArchiveEntryPath(file.Path);
                if (!expectedPaths.Add(normalizedFilePath))
                {
                    return ExportIntegrityVerificationResult.Invalid(
                        "duplicate_manifest_entry",
                        $"Manifest lists duplicate file entry '{file.Path}'.",
                        file.Path,
                        verifiedFiles,
                        manifestCheck.PayloadSha256);
                }

                if (!entriesByNormalizedPath.TryGetValue(normalizedFilePath, out ZipArchiveEntry? member)
                    || !string.Equals(NormalizeArchiveEntryPath(member.FullName), normalizedFilePath, StringComparison.Ordinal))
                {
                    return ExportIntegrityVerificationResult.Invalid(
                        "missing_archive_member",
                        $"Archive member '{file.Path}' listed in manifest is missing.",
                        file.Path,
                        verifiedFiles,
                        manifestCheck.PayloadSha256);
                }

                // Compare declared uncompressed length against manifest before opening the member stream.
                if (member.Length != file.ByteLength)
                {
                    return ExportIntegrityVerificationResult.Invalid(
                        "member_length_mismatch",
                        $"Archive member '{file.Path}' byte length mismatch (expected {file.ByteLength}, declared {member.Length}).",
                        file.Path,
                        verifiedFiles,
                        manifestCheck.PayloadSha256);
                }

                // Stream-hash with a hard read ceiling so a spoofed ZIP header cannot exhaust memory.
                if (!TryComputeBoundedEntrySha256(member, file.ByteLength, out string? memberSha, out long actualBytesRead))
                {
                    return ExportIntegrityVerificationResult.Invalid(
                        "member_length_mismatch",
                        $"Archive member '{file.Path}' byte length mismatch (expected {file.ByteLength}, read {actualBytesRead}).",
                        file.Path,
                        verifiedFiles,
                        manifestCheck.PayloadSha256);
                }

                if (!string.Equals(memberSha, file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return ExportIntegrityVerificationResult.Invalid(
                        "member_digest_mismatch",
                        $"Archive member '{file.Path}' SHA-256 mismatch (expected {file.Sha256}, actual {memberSha}).",
                        file.Path,
                        verifiedFiles,
                        manifestCheck.PayloadSha256);
                }

                verifiedFiles++;
            }

            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (!expectedPaths.Contains(NormalizeArchiveEntryPath(entry.FullName)))
                {
                    return ExportIntegrityVerificationResult.Invalid(
                        "unlisted_archive_member",
                        $"Archive contains unlisted member '{entry.FullName}' not covered by signed manifest.",
                        entry.FullName,
                        verifiedFiles,
                        manifestCheck.PayloadSha256);
                }
            }

            return ExportIntegrityVerificationResult.Valid(verifiedFiles, manifestCheck.PayloadSha256!);
        }
        catch (InvalidDataException ex)
        {
            return ExportIntegrityVerificationResult.Invalid(
                "corrupt_zip_archive",
                $"Protected export ZIP archive is corrupted or unreadable: {ex.Message}");
        }
    }

    private static string NormalizeArchiveEntryPath(string path) =>
        path.Replace('\\', '/');

    private static bool TryReadBoundedEntryBytes(ZipArchiveEntry entry, int maxBytes, out byte[]? bytes)
    {
        bytes = null;
        if (entry.Length < 0 || entry.Length > maxBytes)
        {
            return false;
        }

        using Stream stream = entry.Open();
        using var ms = new MemoryStream(capacity: (int)Math.Min(entry.Length, 4096));
        byte[] buffer = new byte[8192];
        int totalRead = 0;
        while (true)
        {
            int read = stream.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > maxBytes)
            {
                return false;
            }

            ms.Write(buffer, 0, read);
        }

        bytes = ms.ToArray();
        return true;
    }

    private static bool TryComputeBoundedEntrySha256(
        ZipArchiveEntry entry,
        long expectedLength,
        out string? sha256Hex,
        out long totalBytesRead)
    {
        sha256Hex = null;
        totalBytesRead = 0;

        using Stream stream = entry.Open();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[80 * 1024];
        while (true)
        {
            int read = stream.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            totalBytesRead += read;
            if (totalBytesRead > expectedLength)
            {
                return false;
            }

            hash.AppendData(buffer, 0, read);
        }

        if (totalBytesRead != expectedLength)
        {
            return false;
        }

        sha256Hex = Convert.ToHexStringLower(hash.GetHashAndReset());
        return true;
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

internal sealed record ExportArchiveManifestDocument(
    [property: JsonPropertyName("files")] IReadOnlyList<ExportArchiveManifestFile>? Files);

internal sealed record ExportArchiveManifestFile(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("byte_length")] long ByteLength);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true)]
[JsonSerializable(typeof(ProtectedExportSignatureEnvelope))]
[JsonSerializable(typeof(ExportArchiveManifestDocument))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class ProtectedExportJsonContext : JsonSerializerContext;
