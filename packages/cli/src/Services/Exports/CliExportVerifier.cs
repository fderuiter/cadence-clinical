using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

using Cadence.Kernel.Exports;
using Cadence.Security.Exports;

namespace Cadence.Cli.Services.Exports;

/// <summary>
/// Native AOT DB-free offline verifier for protected clinical exports (<c>CORE-NFR-710</c>).
/// Supports both signed ZIP export archives (<c>StudyArchive</c>, <c>SasBundle</c>, <c>RBundle</c>) and
/// single-file detached exports verified against a SubjectPublicKeyInfo ECDSA P-256 PEM key.
/// </summary>
public static class CliExportVerifier
{
    public const int ExitValid = 0;
    public const int ExitInvalid = 1;
    public const int ExitUsageError = 2;

    /// <summary>Verifies an export file on disk offline without any database connection.</summary>
    public static ExportIntegrityVerificationResult VerifyFile(
        string filePath,
        string publicKeyPemPath,
        string? signatureBase64 = null,
        string? metadataJsonPath = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return ExportIntegrityVerificationResult.Invalid(
                "file_not_found",
                $"Export file not found: '{filePath}'.");
        }

        if (string.IsNullOrWhiteSpace(publicKeyPemPath) || !File.Exists(publicKeyPemPath))
        {
            return ExportIntegrityVerificationResult.Invalid(
                "public_key_not_found",
                $"Public key PEM file not found: '{publicKeyPemPath}'.");
        }

        string publicKeyPem = File.ReadAllText(publicKeyPemPath);
        if (string.IsNullOrWhiteSpace(metadataJsonPath) && string.IsNullOrWhiteSpace(signatureBase64))
        {
            using FileStream stream = File.OpenRead(filePath);
            return AsymmetricProtectedExportVerifier.Instance.VerifyZipArchive(stream, publicKeyPem);
        }

        if (string.IsNullOrWhiteSpace(metadataJsonPath) || !File.Exists(metadataJsonPath))
        {
            return ExportIntegrityVerificationResult.Invalid(
                "metadata_not_found",
                $"Detached export verification requires an existing --metadata JSON file (path: '{metadataJsonPath}').");
        }

        byte[] metadataBytes = File.ReadAllBytes(metadataJsonPath);
        ProtectedExportSignatureEnvelope? envelope;
        try
        {
            envelope = ProtectedExportCrypto.DeserializeEnvelope(metadataBytes);
        }
        catch (JsonException ex)
        {
            return ExportIntegrityVerificationResult.Invalid(
                "malformed_metadata",
                $"Failed to parse detached export metadata JSON: {ex.Message}");
        }

        if (envelope is null)
        {
            return ExportIntegrityVerificationResult.Invalid(
                "malformed_metadata",
                "Detached export metadata JSON is empty or null.");
        }

        if (!string.IsNullOrWhiteSpace(signatureBase64))
        {
            envelope = envelope with { SignatureBase64 = signatureBase64.Trim() };
        }

        if (IsZipArchiveFile(filePath))
        {
            using FileStream zipStream = File.OpenRead(filePath);
            return AsymmetricProtectedExportVerifier.Instance.VerifyZipArchive(zipStream, envelope, publicKeyPem);
        }

        byte[] payloadBytes = File.ReadAllBytes(filePath);
        return AsymmetricProtectedExportVerifier.Instance.VerifyDetached(payloadBytes, envelope, publicKeyPem);
    }

    private static bool IsZipArchiveFile(string filePath)
    {
        if (string.Equals(Path.GetExtension(filePath), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        Span<byte> header = stackalloc byte[4];
        using FileStream probe = File.OpenRead(filePath);
        int read = probe.Read(header);
        return read == 4
            && header[0] == 0x50
            && header[1] == 0x4B
            && header[2] == 0x03
            && header[3] == 0x04;
    }

    /// <summary>Executes offline export verification and writes human-readable or JSON output.</summary>
    public static int Execute(
        string filePath,
        string publicKeyPemPath,
        string? signatureBase64,
        string? metadataJsonPath,
        bool emitJson,
        TextWriter stdout,
        TextWriter stderr)
    {
        ExportIntegrityVerificationResult result = VerifyFile(filePath, publicKeyPemPath, signatureBase64, metadataJsonPath);
        if (emitJson)
        {
            string json = JsonSerializer.Serialize(
                result,
                CliExportVerificationJsonContext.Default.ExportIntegrityVerificationResult);
            stdout.WriteLine(json);
            return result.IsValid ? ExitValid : ExitInvalid;
        }

        if (result.IsValid)
        {
            stdout.WriteLine($"PASS: Protected export verified ({result.VerifiedFileCount} file(s), sha256={result.PayloadSha256}).");
            return ExitValid;
        }

        stderr.WriteLine($"FAIL [{result.FailureCode}]: {result.FailureReason}");
        if (!string.IsNullOrWhiteSpace(result.FailedEntryPath))
        {
            stderr.WriteLine($"  Entry: {result.FailedEntryPath}");
        }

        return ExitInvalid;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true)]
[JsonSerializable(typeof(ExportIntegrityVerificationResult))]
internal sealed partial class CliExportVerificationJsonContext : JsonSerializerContext;
