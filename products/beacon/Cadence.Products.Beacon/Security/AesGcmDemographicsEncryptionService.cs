using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Options;

namespace Cadence.Products.Beacon.Security;

/// <summary>Contract for AES-GCM encryption/decryption of participant demographics blobs.</summary>
public interface IDemographicsEncryptionService
{
    string Encrypt(IReadOnlyDictionary<string, object?> payload);

    Dictionary<string, object?> Decrypt(string ciphertextBase64);
}

/// <summary>
/// Authenticated AES-GCM demographics encryptor using <c>System.Security.Cryptography</c> directly
/// and key material bound from <c>DemographicsEncryption__KeyBase64</c>.
/// Wire format: <c>base64(nonce[12] || ciphertext[N] || tag[16])</c>.
/// @req:PRD-SUB-001
/// </summary>
public sealed class AesGcmDemographicsEncryptionService : IDemographicsEncryptionService
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly IOptions<DemographicsEncryptionOptions> _options;
    private byte[]? _cachedKey;

    public AesGcmDemographicsEncryptionService(IOptions<DemographicsEncryptionOptions> options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public string Encrypt(IReadOnlyDictionary<string, object?> payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        byte[] key = ResolveKey();
        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(payload); // deid-ignore
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[TagSize];

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag);

        byte[] output = new byte[NonceSize + ciphertext.Length + TagSize];
        nonce.CopyTo(output, 0);
        ciphertext.CopyTo(output, NonceSize);
        tag.CopyTo(output, NonceSize + ciphertext.Length);
        return Convert.ToBase64String(output);
    }

    public Dictionary<string, object?> Decrypt(string ciphertextBase64)
    {
        if (string.IsNullOrWhiteSpace(ciphertextBase64))
        {
            throw new DemographicsDecryptionFailedException("Demographics payload cannot be empty.");
        }

        byte[] key = ResolveKey();
        byte[] blob;
        try
        {
            blob = Convert.FromBase64String(ciphertextBase64);
        }
        catch (FormatException ex)
        {
            throw new DemographicsDecryptionFailedException("Demographics payload was not valid Base64.", ex);
        }

        if (blob.Length < NonceSize + TagSize)
        {
            throw new DemographicsDecryptionFailedException("Demographics payload was truncated.");
        }

        ReadOnlySpan<byte> span = blob;
        ReadOnlySpan<byte> nonce = span[..NonceSize];
        ReadOnlySpan<byte> ciphertext = span[NonceSize..(blob.Length - TagSize)];
        ReadOnlySpan<byte> tag = span[^TagSize..];
        byte[] plaintext = new byte[ciphertext.Length];

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
        }
        catch (CryptographicException ex)
        {
            throw new DemographicsDecryptionFailedException("Demographics authentication or decryption failed.", ex);
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(plaintext);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new DemographicsDecryptionFailedException("Decrypted payload was not a JSON object.");
            }

            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                result[prop.Name] = UnwrapJsonValue(prop.Value);
            }

            return result;
        }
        catch (JsonException ex)
        {
            throw new DemographicsDecryptionFailedException("Decrypted payload was not valid JSON.", ex);
        }
    }

    private byte[] ResolveKey()
    {
        if (_cachedKey is not null)
        {
            return _cachedKey;
        }

        string raw = _options.Value.KeyBase64;
        if (!DemographicsEncryptionOptions.IsValidKey(raw))
        {
            throw new InvalidOperationException(DemographicsEncryptionOptions.InvalidKeyMessage);
        }

        _cachedKey = Convert.FromBase64String(raw.Trim());
        return _cachedKey;
    }

    private static object? UnwrapJsonValue(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out long l) ? l : element.GetDouble(),
            JsonValueKind.Array => DeserializeArray(element),
            JsonValueKind.Object => DeserializeObject(element),
            _ => element.GetRawText(),
        };

    private static List<object?> DeserializeArray(JsonElement element)
    {
        var list = new List<object?>();
        foreach (JsonElement item in element.EnumerateArray())
        {
            list.Add(UnwrapJsonValue(item));
        }

        return list;
    }

    private static Dictionary<string, object?> DeserializeObject(JsonElement element)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (JsonProperty prop in element.EnumerateObject())
        {
            dict[prop.Name] = UnwrapJsonValue(prop.Value);
        }

        return dict;
    }
}
