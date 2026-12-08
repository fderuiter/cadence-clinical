using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;

namespace Cadence.Products.Allocate.Security;

/// <summary>
/// Encrypts and authenticates randomization arm assignments under the isolated randomization key.
/// </summary>
public interface IAllocationProtector
{
    string Protect(string arm, string purpose);

    IReadOnlyList<string> ProtectBatch(IReadOnlyList<(string Arm, string Purpose)> items);

    string Reveal(string ciphertext, string purpose);
}

/// <summary>
/// AES-256-GCM implementation of <see cref="IAllocationProtector"/> using <see cref="System.Security.Cryptography.AesGcm"/> directly.
/// </summary>
public sealed class AesGcmAllocationProtector(IOptions<AllocationProtectionOptions> options) : IAllocationProtector
{
    private const string FormatPrefix = "enc:v1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _key = AllocationKeyCodec.Decode(options.Value.KeyBase64, AllocationProtectionOptions.ConfigurationKey);
    private readonly string _keyId = ComputeKeyId(options.Value.KeyBase64);

    public string Protect(string arm, string purpose)
    {
        ArgumentNullException.ThrowIfNull(arm);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);

        using var aes = new AesGcm(_key, TagSize);
        return EncryptCore(aes, arm, purpose);
    }

    public IReadOnlyList<string> ProtectBatch(IReadOnlyList<(string Arm, string Purpose)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return [];
        }

        var results = new string[items.Count];
        using var aes = new AesGcm(_key, TagSize);
        for (int i = 0; i < items.Count; i++)
        {
            (string arm, string purpose) = items[i];
            ArgumentNullException.ThrowIfNull(arm);
            ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
            results[i] = EncryptCore(aes, arm, purpose);
        }

        return results;
    }

    public string Reveal(string ciphertext, string purpose)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);

        if (!ciphertext.StartsWith(FormatPrefix, StringComparison.Ordinal))
        {
            throw new CryptographicException("Stored allocation ciphertext does not match expected format.");
        }

        int separator = ciphertext.IndexOf(':', FormatPrefix.Length);
        if (separator < 0)
        {
            throw new CryptographicException("Stored allocation ciphertext is missing key identifier.");
        }

        string keyId = ciphertext[FormatPrefix.Length..separator];
        if (!string.Equals(keyId, _keyId, StringComparison.Ordinal))
        {
            throw new CryptographicException($"Allocation ciphertext key '{keyId}' does not match configured key '{_keyId}'.");
        }

        byte[] blob = Convert.FromBase64String(ciphertext[(separator + 1)..]);
        if (blob.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Allocation ciphertext payload is truncated.");
        }

        ReadOnlySpan<byte> nonce = blob.AsSpan(0, NonceSize);
        ReadOnlySpan<byte> cipherSpan = blob.AsSpan(NonceSize, blob.Length - NonceSize - TagSize);
        ReadOnlySpan<byte> tag = blob.AsSpan(blob.Length - TagSize, TagSize);
        byte[] plaintext = new byte[cipherSpan.Length];
        byte[] ad = Encoding.UTF8.GetBytes($"{FormatPrefix}{_keyId}:{purpose}");

        try
        {
            using var aes = new AesGcm(_key, TagSize);
            aes.Decrypt(nonce, cipherSpan, tag, plaintext, ad);
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private string EncryptCore(AesGcm aes, string plaintext, string purpose)
    {
        byte[] plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        byte[] ad = Encoding.UTF8.GetBytes($"{FormatPrefix}{_keyId}:{purpose}");
        byte[] blob = new byte[NonceSize + plaintextBytes.Length + TagSize];

        try
        {
            Span<byte> nonce = blob.AsSpan(0, NonceSize);
            Span<byte> cipherSpan = blob.AsSpan(NonceSize, plaintextBytes.Length);
            Span<byte> tag = blob.AsSpan(NonceSize + plaintextBytes.Length, TagSize);

            RandomNumberGenerator.Fill(nonce);
            aes.Encrypt(nonce, plaintextBytes, cipherSpan, tag, ad);
            return $"{FormatPrefix}{_keyId}:{Convert.ToBase64String(blob)}";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    private static string ComputeKeyId(string? keyBase64)
    {
        byte[] key = AllocationKeyCodec.Decode(keyBase64, AllocationProtectionOptions.ConfigurationKey);
        return AllocationKeyCodec.ComputeKeyId(key, "cadence.field-encryption.key-id.v1");
    }
}
