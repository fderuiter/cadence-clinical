using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

using Cadence.Kernel.Exports;

namespace Cadence.Security.Exports;

public sealed partial class AsymmetricProtectedExportVerifier
{
    /// <inheritdoc />
    public ExportIntegrityVerificationResult VerifyZipArchive(
        Stream zipStream,
        ProtectedExportSignatureEnvelope detachedEnvelope,
        string publicKeyPem)
    {
        ArgumentNullException.ThrowIfNull(zipStream);
        ArgumentNullException.ThrowIfNull(detachedEnvelope);

        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            return ExportIntegrityVerificationResult.Invalid(
                "missing_public_key",
                "Protected export verification public key PEM is required.");
        }

        return VerifyZipArchiveDetachedCore(zipStream, detachedEnvelope, _ => (publicKeyPem, null, null));
    }

    /// <inheritdoc />
    public ExportIntegrityVerificationResult VerifyZipArchive(
        Stream zipStream,
        ProtectedExportSignatureEnvelope detachedEnvelope,
        IReadOnlyDictionary<string, string> publicKeysByKeyId)
    {
        ArgumentNullException.ThrowIfNull(zipStream);
        ArgumentNullException.ThrowIfNull(detachedEnvelope);
        ArgumentNullException.ThrowIfNull(publicKeysByKeyId);

        if (publicKeysByKeyId.Count == 0)
        {
            return ExportIntegrityVerificationResult.Invalid(
                "missing_public_key",
                "Protected export verification key ring is empty.");
        }

        return VerifyZipArchiveDetachedCore(
            zipStream,
            detachedEnvelope,
            keyId => ResolveKeyFromRing(publicKeysByKeyId, keyId));
    }

    private static ExportIntegrityVerificationResult VerifyZipArchiveDetachedCore(
        Stream zipStream,
        ProtectedExportSignatureEnvelope detachedEnvelope,
        Func<string, (string? PublicKeyPem, string? FailureCode, string? FailureReason)> resolvePublicKey)
    {
        (string? resolvedPublicKeyPem, string? keyFailureCode, string? keyFailureReason) = resolvePublicKey(detachedEnvelope.KeyId);
        if (string.IsNullOrWhiteSpace(resolvedPublicKeyPem))
        {
            return ExportIntegrityVerificationResult.Invalid(
                keyFailureCode ?? "missing_public_key",
                keyFailureReason ?? "Protected export verification public key PEM is required.");
        }

        Stream archiveStream = zipStream;
        MemoryStream? bufferedStream = null;
        try
        {
            string actualZipSha256 = ComputeStreamSha256AndRewind(zipStream, out bufferedStream);
            if (bufferedStream is not null)
            {
                archiveStream = bufferedStream;
            }

            if (!ProtectedExportCrypto.VerifyEnvelopeSignature(detachedEnvelope, resolvedPublicKeyPem, out string? sigCode, out string? sigReason))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    sigCode ?? "invalid_signature",
                    sigReason ?? "Protected export signature verification failed.",
                    payloadSha256: actualZipSha256);
            }

            if (!string.Equals(actualZipSha256, detachedEnvelope.PayloadSha256, StringComparison.OrdinalIgnoreCase))
            {
                return ExportIntegrityVerificationResult.Invalid(
                    "payload_digest_mismatch",
                    $"Protected export SHA-256 digest mismatch (expected {detachedEnvelope.PayloadSha256}, actual {actualZipSha256}).",
                    payloadSha256: actualZipSha256);
            }

            using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: true);
            if (!TryIndexArchiveAndReadManifest(
                    archive,
                    out Dictionary<string, ZipArchiveEntry>? entriesByNormalizedPath,
                    out byte[]? manifestBytes,
                    out ExportIntegrityVerificationResult? indexError))
            {
                return indexError! with { PayloadSha256 = actualZipSha256 };
            }

            return VerifyManifestAndMembers(
                archive,
                entriesByNormalizedPath!,
                manifestBytes!,
                actualZipSha256,
                allowManifestSignatureEntry: false);
        }
        catch (InvalidDataException ex)
        {
            return ExportIntegrityVerificationResult.Invalid(
                "corrupt_zip_archive",
                $"Protected export ZIP archive is corrupted or unreadable: {ex.Message}");
        }
        finally
        {
            bufferedStream?.Dispose();
        }
    }

    private static string ComputeStreamSha256AndRewind(Stream source, out MemoryStream? buffered)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[80 * 1024];

        if (source.CanSeek)
        {
            buffered = null;
            long startPosition = source.Position;
            while (true)
            {
                int read = source.Read(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    break;
                }

                hash.AppendData(buffer, 0, read);
            }

            source.Position = startPosition;
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }

        buffered = new MemoryStream();
        while (true)
        {
            int read = source.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            hash.AppendData(buffer, 0, read);
            buffered.Write(buffer, 0, read);
        }

        buffered.Position = 0;
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
