using System;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Products.Allocate.Security;

/// <summary>
/// Options holding the AES-256 randomization arm protection key bound from <see cref="ConfigurationKey"/>.
/// </summary>
public sealed class AllocationProtectionOptions
{
    public const string ConfigurationKey = "RANDOMIZATION_ALLOCATION_KEY";

    public const string InvalidKeyMessage =
        "RANDOMIZATION_ALLOCATION_KEY must be set to a base64-encoded 32-byte key (generate one with `openssl rand -base64 32`).";

    public string? KeyBase64 { get; set; }
}

/// <summary>
/// Options holding the 32-byte HMAC-SHA256 signing key for CGT vein-to-vein bag barcodes bound from <see cref="ConfigurationKey"/>.
/// </summary>
public sealed class CgtBarcodeProtectionOptions
{
    public const string ConfigurationKey = "CGT_BARCODE_HMAC_KEY";

    public const string InvalidKeyMessage =
        "CGT_BARCODE_HMAC_KEY must be set to a base64-encoded 32-byte key (generate one with `openssl rand -base64 32`).";

    public string? KeyBase64 { get; set; }
}

internal static class AllocationKeyCodec
{
    internal const int KeySizeBytes = 32;

    internal static byte[] Decode(string? base64Key, string configurationKey)
    {
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            throw new InvalidOperationException(
                $"{configurationKey} must be set to a base64-encoded {KeySizeBytes}-byte key (openssl rand -base64 {KeySizeBytes}).");
        }

        byte[] key;
        try
        {
            key = Convert.FromBase64String(base64Key.Trim());
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException($"{configurationKey} is not valid base64.", ex);
        }

        if (key.Length != KeySizeBytes)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new InvalidOperationException(
                $"{configurationKey} must decode to exactly {KeySizeBytes} bytes.");
        }

        return key;
    }

    internal static string ComputeKeyId(byte[] key, string label)
    {
        byte[] mac = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(label));
        return Convert.ToHexStringLower(mac.AsSpan(0, 8));
    }
}
