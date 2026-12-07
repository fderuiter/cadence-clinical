using System;

namespace Cadence.Products.Beacon.Security;

/// <summary>
/// Binds the AES-GCM demographics encryption key from configuration (<c>DemographicsEncryption__KeyBase64</c>).
/// @req:PRD-SUB-001
/// </summary>
public sealed class DemographicsEncryptionOptions
{
    public const string SectionName = "DemographicsEncryption";

    public const string ConfigurationKey = "DemographicsEncryption__KeyBase64";

    public const string InvalidKeyMessage =
        "DemographicsEncryption__KeyBase64 must be set to a Base64-encoded AES key of 16, 24 or 32 bytes " +
        "(generate one with `openssl rand -base64 32`).";

    public string KeyBase64 { get; set; } = string.Empty;

    public static bool IsValidKey(string? keyBase64)
    {
        if (string.IsNullOrWhiteSpace(keyBase64))
        {
            return false;
        }

        Span<byte> key = stackalloc byte[64];
        return Convert.TryFromBase64String(keyBase64.Trim(), key, out int length) && length is 16 or 24 or 32;
    }
}

/// <summary>
/// Thrown by <see cref="AesGcmDemographicsEncryptionService.Decrypt"/> on tamper, wrong key, malformed
/// Base64, or non-object JSON payloads without leaking PII or ciphertext.
/// @req:PRD-SUB-001
/// </summary>
public sealed class DemographicsDecryptionFailedException(string message, Exception? inner = null)
    : Exception(message, inner);
