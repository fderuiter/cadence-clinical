using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Beacon.Subjects;

namespace Cadence.Products.Beacon.Security;

/// <summary>Contract for per-tenant, subject-bound AES-256-GCM envelope encryption of participant demographics.</summary>
public interface IDemographicsEncryptionService
{
    string Encrypt(ClinicalTenantId tenantId, BeaconSubjectId subjectId, IReadOnlyDictionary<string, object?> payload);

    Dictionary<string, object?> Decrypt(ClinicalTenantId tenantId, BeaconSubjectId subjectId, string ciphertextEnvelope);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="ciphertextEnvelope"/> uses a legacy format (such as a pre-v2
    /// raw Base64 blob) or a <c>v2</c> envelope wrapped under a retired key that should be transparently re-encrypted
    /// under the current active key on reveal.
    /// </summary>
    bool RequiresEnvelopeUpgrade(string ciphertextEnvelope) => false;
}

/// <summary>
/// Versioned <c>v2</c> AES-256-GCM envelope encryptor backed by <see cref="IDemographicsKeyProvider"/>.
/// Generates a fresh 256-bit per-record DEK per <see cref="Encrypt"/> call, wraps the DEK under the tenant's
/// HKDF-SHA256 KEK, encrypts the UTF-8 JSON demographics payload under the DEK, binds
/// <c>cadence.beacon.demographics.v2|{tenantId:D}|{subjectId:D}</c> as AAD to both operations,
/// and zeroes all transient KEK, DEK, and plaintext buffers in <c>finally</c> blocks.
/// @req:PRD-SUB-001
/// </summary>
public sealed class AesGcmDemographicsEncryptionService : IDemographicsEncryptionService
{
    private const int EnvelopeVersion = 2;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int DekSize = 32;

    private readonly IDemographicsKeyProvider _keyProvider;

    public AesGcmDemographicsEncryptionService(IDemographicsKeyProvider keyProvider)
    {
        _keyProvider = keyProvider ?? throw new ArgumentNullException(nameof(keyProvider));
    }

    public string Encrypt(ClinicalTenantId tenantId, BeaconSubjectId subjectId, IReadOnlyDictionary<string, object?> payload)
    {
        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(tenantId));
        }

        if (subjectId.Value == Guid.Empty)
        {
            throw new ArgumentException("SubjectId must be non-empty.", nameof(subjectId));
        }

        ArgumentNullException.ThrowIfNull(payload);

        byte[] aad = BuildAssociatedData(tenantId, subjectId);
        DemographicsKey kek = _keyProvider.CurrentKey(tenantId);
        byte[] dek = RandomNumberGenerator.GetBytes(DekSize);
        byte[] plaintext = [];
        try
        {
            plaintext = JsonSerializer.SerializeToUtf8Bytes(payload); // deid-ignore
            byte[] wrappedDek = AesGcmEncrypt(kek.Material, dek, aad);
            byte[] ciphertext = AesGcmEncrypt(dek, plaintext, aad);

            return JsonSerializer.Serialize(new EnvelopeV2(
                EnvelopeVersion,
                kek.Id,
                Convert.ToBase64String(wrappedDek),
                Convert.ToBase64String(ciphertext)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(kek.Material);
        }
    }

    public bool RequiresEnvelopeUpgrade(string ciphertextEnvelope)
    {
        if (string.IsNullOrWhiteSpace(ciphertextEnvelope))
        {
            return false;
        }

        string trimmed = ciphertextEnvelope.Trim();
        if (!trimmed.StartsWith('{'))
        {
            return true;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (!doc.RootElement.TryGetProperty("v", out JsonElement versionEl)
                || !versionEl.TryGetInt32(out int version)
                || version != EnvelopeVersion)
            {
                return false;
            }

            if (!doc.RootElement.TryGetProperty("key_id", out JsonElement keyIdEl)
                || keyIdEl.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            string? keyId = keyIdEl.GetString();
            return !string.IsNullOrWhiteSpace(keyId) && !_keyProvider.IsCurrentKeyId(keyId);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public Dictionary<string, object?> Decrypt(ClinicalTenantId tenantId, BeaconSubjectId subjectId, string ciphertextEnvelope)
    {
        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(tenantId));
        }

        if (subjectId.Value == Guid.Empty)
        {
            throw new ArgumentException("SubjectId must be non-empty.", nameof(subjectId));
        }

        if (string.IsNullOrWhiteSpace(ciphertextEnvelope))
        {
            throw new DemographicsDecryptionFailedException("Demographics payload cannot be empty.");
        }

        string trimmed = ciphertextEnvelope.Trim();
        if (!trimmed.StartsWith('{'))
        {
            return DecryptLegacyV1(trimmed);
        }

        (string keyId, byte[] wrappedDek, byte[] ciphertext) = ParseEnvelope(trimmed);
        byte[] aad = BuildAssociatedData(tenantId, subjectId);

        byte[] dek;
        DemographicsKey kek;
        try
        {
            kek = _keyProvider.Key(tenantId, keyId);
        }
        catch (CryptographicException ex)
        {
            throw new DemographicsDecryptionFailedException("Demographics authentication or decryption failed.", ex);
        }

        try
        {
            dek = AesGcmDecrypt(kek.Material, wrappedDek, aad);
        }
        catch (CryptographicException ex)
        {
            throw new DemographicsDecryptionFailedException("Demographics authentication or decryption failed.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek.Material);
        }

        byte[] plaintext = [];
        try
        {
            plaintext = AesGcmDecrypt(dek, ciphertext, aad);
            return DeserializePayloadObject(plaintext);
        }
        catch (CryptographicException ex)
        {
            throw new DemographicsDecryptionFailedException("Demographics authentication or decryption failed.", ex);
        }
        catch (JsonException ex)
        {
            throw new DemographicsDecryptionFailedException("Decrypted payload was not valid JSON.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private Dictionary<string, object?> DecryptLegacyV1(string ciphertextBase64)
    {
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

        IReadOnlyList<byte[]> candidateKeys = _keyProvider.LegacyV1Keys();
        if (candidateKeys.Count == 0)
        {
            throw new DemographicsDecryptionFailedException("Demographics authentication or decryption failed.");
        }

        ReadOnlySpan<byte> span = blob;
        ReadOnlySpan<byte> nonce = span[..NonceSize];
        ReadOnlySpan<byte> ciphertext = span[NonceSize..(blob.Length - TagSize)];
        ReadOnlySpan<byte> tag = span[^TagSize..];
        byte[] plaintext = new byte[ciphertext.Length];

        try
        {
            bool decrypted = false;
            foreach (byte[] key in candidateKeys)
            {
                try
                {
                    using var aes = new AesGcm(key, TagSize);
                    aes.Decrypt(nonce, ciphertext, tag, plaintext);
                    decrypted = true;
                    break;
                }
                catch (CryptographicException)
                {
                    Array.Clear(plaintext);
                }
            }

            if (!decrypted)
            {
                throw new DemographicsDecryptionFailedException("Demographics authentication or decryption failed.");
            }

            try
            {
                return DeserializePayloadObject(plaintext);
            }
            catch (JsonException ex)
            {
                throw new DemographicsDecryptionFailedException("Decrypted payload was not valid JSON.", ex);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            foreach (byte[] key in candidateKeys)
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
    }

    private static byte[] BuildAssociatedData(ClinicalTenantId tenantId, BeaconSubjectId subjectId) =>
        Encoding.UTF8.GetBytes($"cadence.beacon.demographics.v2|{tenantId.Value:D}|{subjectId.Value:D}");

    private static byte[] AesGcmEncrypt(byte[] key, byte[] plaintext, byte[] aad)
    {
        byte[] output = new byte[NonceSize + plaintext.Length + TagSize];
        Span<byte> nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(
            nonce,
            plaintext,
            output.AsSpan(NonceSize, plaintext.Length),
            output.AsSpan(NonceSize + plaintext.Length, TagSize),
            aad);
        return output;
    }

    private static byte[] AesGcmDecrypt(byte[] key, byte[] blob, byte[] aad)
    {
        if (blob.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Encrypted segment was truncated.");
        }

        int cipherLength = blob.Length - NonceSize - TagSize;
        byte[] plaintext = new byte[cipherLength];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(
            blob.AsSpan(0, NonceSize),
            blob.AsSpan(NonceSize, cipherLength),
            blob.AsSpan(NonceSize + cipherLength, TagSize),
            plaintext,
            aad);
        return plaintext;
    }

    private static (string KeyId, byte[] WrappedDek, byte[] Ciphertext) ParseEnvelope(string ciphertextEnvelope)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(ciphertextEnvelope);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new DemographicsDecryptionFailedException("Demographics envelope format is invalid.");
            }

            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("v", out JsonElement versionEl)
                || !versionEl.TryGetInt32(out int version)
                || version != EnvelopeVersion)
            {
                throw new DemographicsDecryptionFailedException("Demographics envelope version is unsupported.");
            }

            string? keyId = root.TryGetProperty("key_id", out JsonElement keyIdEl) && keyIdEl.ValueKind == JsonValueKind.String
                ? keyIdEl.GetString()
                : null;
            string? wrappedDekB64 = root.TryGetProperty("wrapped_dek", out JsonElement dekEl) && dekEl.ValueKind == JsonValueKind.String
                ? dekEl.GetString()
                : null;
            string? ciphertextB64 = root.TryGetProperty("ciphertext", out JsonElement ctEl) && ctEl.ValueKind == JsonValueKind.String
                ? ctEl.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(keyId)
                || string.IsNullOrWhiteSpace(wrappedDekB64)
                || string.IsNullOrWhiteSpace(ciphertextB64))
            {
                throw new DemographicsDecryptionFailedException("Demographics envelope is missing required fields.");
            }

            byte[] wrappedDek = Convert.FromBase64String(wrappedDekB64);
            byte[] ciphertext = Convert.FromBase64String(ciphertextB64);
            if (wrappedDek.Length < NonceSize + TagSize || ciphertext.Length < NonceSize + TagSize)
            {
                throw new DemographicsDecryptionFailedException("Demographics envelope was truncated.");
            }

            return (keyId, wrappedDek, ciphertext);
        }
        catch (DemographicsDecryptionFailedException)
        {
            throw;
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            throw new DemographicsDecryptionFailedException("Demographics envelope format is invalid.", ex);
        }
    }

    private static Dictionary<string, object?> DeserializePayloadObject(byte[] plaintext)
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

    private sealed record EnvelopeV2(
        [property: JsonPropertyName("v")] int Version,
        [property: JsonPropertyName("key_id")] string KeyId,
        [property: JsonPropertyName("wrapped_dek")] string WrappedDek,
        [property: JsonPropertyName("ciphertext")] string Ciphertext);
}
