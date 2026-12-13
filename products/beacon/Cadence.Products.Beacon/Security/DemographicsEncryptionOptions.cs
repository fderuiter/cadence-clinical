using System;
using System.Collections.Generic;

namespace Cadence.Products.Beacon.Security;

/// <summary>
/// Binds the AES-GCM demographics encryption key (<c>DemographicsEncryption__KeyBase64</c>) and optional
/// retired decryption-only keys (<c>DemographicsEncryption__RetiredKeysBase64</c>) from configuration.
/// @req:PRD-SUB-001
/// </summary>
public sealed class DemographicsEncryptionOptions
{
    public const string SectionName = "DemographicsEncryption";

    public const string ConfigurationKey = "DemographicsEncryption__KeyBase64";

    public const string RetiredKeysConfigurationKey = "DemographicsEncryption__RetiredKeysBase64";

    public const string InvalidKeyMessage =
        "DemographicsEncryption__KeyBase64 must be set to a Base64-encoded AES key of 16, 24 or 32 bytes " +
        "(generate one with `openssl rand -base64 32`).";

    public const string InvalidRetiredKeyMessage =
        "Each entry in DemographicsEncryption__RetiredKeysBase64 must be a Base64-encoded AES key of 16, 24 or 32 bytes.";

    public string KeyBase64 { get; set; } = string.Empty;

    /// <summary>
    /// Optional retired master keys retained for decryption-only continuity across key rotations
    /// (both <c>v2</c> envelopes wrapped under a prior <c>key_id</c> and legacy <c>v1</c> blobs).
    /// </summary>
    public List<string> RetiredKeysBase64 { get; set; } = [];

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
