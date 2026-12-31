using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

using Cadence.Kernel.Exports;

namespace Cadence.Security.Exports;

/// <summary>Pure, DB-free verifier for detached protected exports and signed ZIP export archives (<c>CORE-NFR-710</c>).</summary>
public sealed partial class AsymmetricProtectedExportVerifier : IProtectedExportVerifier
{
    /// <summary>Shared stateless verifier instance.</summary>
    public static readonly AsymmetricProtectedExportVerifier Instance = new();

    /// <summary>Maximum uncompressed byte length allowed for <c>manifest.json</c> (10 MiB).</summary>
    public const int MaxManifestBytes = 10 * 1024 * 1024;

    /// <summary>Maximum uncompressed byte length allowed for <c>manifest.signature.json</c> (64 KiB).</summary>
    public const int MaxSignatureEnvelopeBytes = 64 * 1024;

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

        return VerifyZipArchiveCore(zipStream, keyId => ResolveKeyFromRing(publicKeysByKeyId, keyId));
    }

    private static (string? PublicKeyPem, string? FailureCode, string? FailureReason) ResolveKeyFromRing(
        IReadOnlyDictionary<string, string> publicKeysByKeyId,
        string keyId)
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
    }

    private ExportIntegrityVerificationResult VerifyZipArchiveCore(
        Stream zipStream,
        Func<string, (string? PublicKeyPem, string? FailureCode, string? FailureReason)> resolvePublicKey)
    {
        try
        {
            using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
            if (!TryIndexArchiveAndReadManifest(
                    archive,
                    out Dictionary<string, ZipArchiveEntry>? entriesByNormalizedPath,
                    out byte[]? manifestBytes,
                    out ExportIntegrityVerificationResult? indexError))
            {
                return indexError!;
            }

            if (!entriesByNormalizedPath!.TryGetValue(ProtectedExportCrypto.ManifestSignatureEntryName, out ZipArchiveEntry? sigEntry)
                || !string.Equals(NormalizeArchiveEntryPath(sigEntry.FullName), ProtectedExportCrypto.ManifestSignatureEntryName, StringComparison.Ordinal))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "missing_manifest_signature",
                    $"Archive is missing required '{ProtectedExportCrypto.ManifestSignatureEntryName}'.",
                    ProtectedExportCrypto.ManifestSignatureEntryName);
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

            return VerifyManifestAndMembers(
                archive,
                entriesByNormalizedPath,
                manifestBytes!,
                manifestCheck.PayloadSha256!,
                allowManifestSignatureEntry: true);
        }
        catch (InvalidDataException ex)
        {
            return ExportIntegrityVerificationResult.Invalid(
                "corrupt_zip_archive",
                $"Protected export ZIP archive is corrupted or unreadable: {ex.Message}");
        }
    }

    private static bool TryIndexArchiveAndReadManifest(
        ZipArchive archive,
        out Dictionary<string, ZipArchiveEntry>? entriesByNormalizedPath,
        out byte[]? manifestBytes,
        out ExportIntegrityVerificationResult? error)
    {
        entriesByNormalizedPath = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        manifestBytes = null;
        error = null;

        // Reject duplicate member names (normalized for case and path separators) before reading any entry.
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string normalizedPath = NormalizeArchiveEntryPath(entry.FullName);
            if (!entriesByNormalizedPath.TryAdd(normalizedPath, entry))
            {
                error = ExportIntegrityVerificationResult.Invalid(
                    "duplicate_archive_member",
                    $"Archive contains duplicate member '{entry.FullName}'.",
                    entry.FullName);
                return false;
            }
        }

        if (!entriesByNormalizedPath.TryGetValue(ProtectedExportCrypto.ManifestEntryName, out ZipArchiveEntry? manifestEntry)
            || !string.Equals(NormalizeArchiveEntryPath(manifestEntry.FullName), ProtectedExportCrypto.ManifestEntryName, StringComparison.Ordinal))
        {
            error = ExportIntegrityVerificationResult.Invalid(
                "missing_manifest",
                $"Archive is missing required '{ProtectedExportCrypto.ManifestEntryName}'.",
                ProtectedExportCrypto.ManifestEntryName);
            return false;
        }

        if (!TryReadBoundedEntryBytes(manifestEntry, MaxManifestBytes, out manifestBytes))
        {
            error = ExportIntegrityVerificationResult.Invalid(
                "manifest_too_large",
                $"'{ProtectedExportCrypto.ManifestEntryName}' exceeds the maximum allowed size of {MaxManifestBytes} bytes.",
                ProtectedExportCrypto.ManifestEntryName);
            return false;
        }

        return true;
    }

    private static ExportIntegrityVerificationResult VerifyManifestAndMembers(
        ZipArchive archive,
        Dictionary<string, ZipArchiveEntry> entriesByNormalizedPath,
        byte[] manifestBytes,
        string verifiedPayloadSha256,
        bool allowManifestSignatureEntry)
    {
        ExportArchiveManifestDocument? manifestDoc;
        try
        {
            manifestDoc = JsonSerializer.Deserialize(
                manifestBytes,
                ProtectedExportJsonContext.Default.ExportArchiveManifestDocument);
        }
        catch (JsonException ex)
        {
            return ExportIntegrityVerificationResult.Invalid(
                "malformed_manifest",
                $"Failed to parse '{ProtectedExportCrypto.ManifestEntryName}': {ex.Message}",
                ProtectedExportCrypto.ManifestEntryName,
                payloadSha256: verifiedPayloadSha256);
        }

        if (manifestDoc?.Files is null || manifestDoc.Files.Count == 0)
        {
            return ExportIntegrityVerificationResult.Invalid(
                "empty_manifest_files",
                $"'{ProtectedExportCrypto.ManifestEntryName}' lists zero files.",
                ProtectedExportCrypto.ManifestEntryName,
                payloadSha256: verifiedPayloadSha256);
        }

        var expectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ProtectedExportCrypto.ManifestEntryName,
        };
        if (allowManifestSignatureEntry)
        {
            expectedPaths.Add(ProtectedExportCrypto.ManifestSignatureEntryName);
        }

        int verifiedFiles = 0;
        foreach (ExportArchiveManifestFile file in manifestDoc.Files)
        {
            if (string.IsNullOrWhiteSpace(file.Path)
                || string.IsNullOrWhiteSpace(file.Sha256)
                || !file.TryGetExpectedSizeBytes(out long expectedSizeBytes))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "invalid_manifest_entry",
                    "Manifest contains a file entry missing path, sha256, or valid size_bytes.",
                    file.Path,
                    verifiedFiles,
                    verifiedPayloadSha256);
            }

            string normalizedFilePath = NormalizeArchiveEntryPath(file.Path);
            if (!expectedPaths.Add(normalizedFilePath))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "duplicate_manifest_entry",
                    $"Manifest lists duplicate file entry '{file.Path}'.",
                    file.Path,
                    verifiedFiles,
                    verifiedPayloadSha256);
            }

            if (!entriesByNormalizedPath.TryGetValue(normalizedFilePath, out ZipArchiveEntry? member)
                || !string.Equals(NormalizeArchiveEntryPath(member.FullName), normalizedFilePath, StringComparison.Ordinal))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "missing_archive_member",
                    $"Archive member '{file.Path}' listed in manifest is missing.",
                    file.Path,
                    verifiedFiles,
                    verifiedPayloadSha256);
            }

            // Compare declared uncompressed length against manifest before opening the member stream.
            if (member.Length != expectedSizeBytes)
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "member_length_mismatch",
                    $"Archive member '{file.Path}' byte length mismatch (expected {expectedSizeBytes}, declared {member.Length}).",
                    file.Path,
                    verifiedFiles,
                    verifiedPayloadSha256);
            }

            // Stream-hash with a hard read ceiling so a spoofed ZIP header cannot exhaust memory.
            if (!TryComputeBoundedEntrySha256(member, expectedSizeBytes, out string? memberSha, out long actualBytesRead))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "member_length_mismatch",
                    $"Archive member '{file.Path}' byte length mismatch (expected {expectedSizeBytes}, read {actualBytesRead}).",
                    file.Path,
                    verifiedFiles,
                    verifiedPayloadSha256);
            }

            if (!string.Equals(memberSha, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "member_digest_mismatch",
                    $"Archive member '{file.Path}' SHA-256 mismatch (expected {file.Sha256}, actual {memberSha}).",
                    file.Path,
                    verifiedFiles,
                    verifiedPayloadSha256);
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
                    verifiedPayloadSha256);
            }
        }

        return ExportIntegrityVerificationResult.Valid(verifiedFiles, verifiedPayloadSha256);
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

internal sealed record ExportArchiveManifestDocument(
    [property: JsonPropertyName("files")] IReadOnlyList<ExportArchiveManifestFile>? Files);

internal sealed record ExportArchiveManifestFile(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("size_bytes")] long? SizeBytes = null,
    [property: JsonPropertyName("byte_length")] long? ByteLength = null)
{
    public bool TryGetExpectedSizeBytes(out long expectedSizeBytes)
    {
        if (SizeBytes.HasValue && ByteLength.HasValue && SizeBytes.Value != ByteLength.Value)
        {
            expectedSizeBytes = -1;
            return false;
        }

        long? resolved = SizeBytes ?? ByteLength;
        if (!resolved.HasValue || resolved.Value < 0)
        {
            expectedSizeBytes = -1;
            return false;
        }

        expectedSizeBytes = resolved.Value;
        return true;
    }
}
