using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

using Cadence.Core.GxP.Identity;

using Microsoft.Extensions.Options;

namespace Cadence.Products.Beacon.Security;

/// <summary>
/// A per-tenant key-encryption key (KEK) returned by <see cref="IDemographicsKeyProvider"/>.
/// Callers own <see cref="Material"/> and must zero it via <see cref="CryptographicOperations.ZeroMemory"/> after use.
/// </summary>
/// <param name="Id">Opaque key version identifier stored inside each encrypted demographics envelope.</param>
/// <param name="Material">32-byte (256-bit) KEK material.</param>
public sealed record DemographicsKey(string Id, byte[] Material);

/// <summary>
/// Replaceable port supplying per-tenant key-encryption keys (KEKs) for Beacon demographics envelope encryption.
/// Allows drop-in KMS or Kernel <c>IVaultKeyProvider</c> backing without changing encryption callers.
/// @req:PRD-SUB-001
/// </summary>
public interface IDemographicsKeyProvider
{
    /// <summary>Returns the tenant's current 256-bit KEK for wrapping newly generated per-record DEKs.</summary>
    DemographicsKey CurrentKey(ClinicalTenantId tenantId);

    /// <summary>Returns the tenant's 256-bit KEK identified by <paramref name="keyId"/> for unwrapping stored DEKs.</summary>
    DemographicsKey Key(ClinicalTenantId tenantId, string keyId);

    /// <summary>
    /// Returns fresh copies of raw legacy <c>v1</c> AES keys (current followed by retired) for decrypting
    /// pre-envelope demographics blobs prior to transparent <c>v2</c> upgrade. Callers must zero each returned buffer.
    /// </summary>
    IReadOnlyList<byte[]> LegacyV1Keys() => [];

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="keyId"/> identifies the currently active master key.
    /// Returns <see langword="false"/> for retired or unknown key identifiers.
    /// </summary>
    bool IsCurrentKeyId(string keyId) => true;
}

/// <summary>
/// HKDF-SHA256 per-tenant KEK provider modeled on Kernel <c>LocalVaultKeyProvider</c> (ADR-2458).
/// Derives a tenant-isolated 256-bit KEK from <see cref="DemographicsEncryptionOptions.KeyBase64"/> salted with
/// <c>tenantId.Value.ToByteArray(bigEndian: true)</c> and info <c>"cadence.beacon.demographics.kek.v2"</c>.
/// Retains <see cref="DemographicsEncryptionOptions.RetiredKeysBase64"/> for decryption-only key rotation continuity.
/// @req:PRD-SUB-001
/// </summary>
public sealed class HkdfDemographicsKeyProvider : IDemographicsKeyProvider
{
    private const int KeySize = 32;
    private static readonly byte[] KekInfo = Encoding.UTF8.GetBytes("cadence.beacon.demographics.kek.v2");

    private readonly IOptions<DemographicsEncryptionOptions> _options;
    private KeyRing? _cachedKeyRing;

    public HkdfDemographicsKeyProvider(IOptions<DemographicsEncryptionOptions> options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public DemographicsKey CurrentKey(ClinicalTenantId tenantId)
    {
        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(tenantId));
        }

        KeyRing ring = ResolveKeyRing();
        return new DemographicsKey(ring.CurrentKeyId, DeriveKek(ring.CurrentMasterKey, tenantId));
    }

    public DemographicsKey Key(ClinicalTenantId tenantId, string keyId)
    {
        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(tenantId));
        }

        if (string.IsNullOrWhiteSpace(keyId))
        {
            throw new CryptographicException("Demographics key id cannot be empty.");
        }

        KeyRing ring = ResolveKeyRing();
        if (!ring.MasterKeysById.TryGetValue(keyId, out byte[]? masterKey))
        {
            throw new CryptographicException("Requested demographics key id is not available.");
        }

        return new DemographicsKey(keyId, DeriveKek(masterKey, tenantId));
    }

    public IReadOnlyList<byte[]> LegacyV1Keys()
    {
        KeyRing ring = ResolveKeyRing();
        var copies = new List<byte[]>(ring.OrderedMasterKeys.Count);
        foreach (byte[] key in ring.OrderedMasterKeys)
        {
            copies.Add([.. key]);
        }

        return copies;
    }

    public bool IsCurrentKeyId(string keyId) =>
        !string.IsNullOrWhiteSpace(keyId)
        && string.Equals(ResolveKeyRing().CurrentKeyId, keyId, StringComparison.Ordinal);

    private static byte[] DeriveKek(byte[] masterKey, ClinicalTenantId tenantId) =>
        HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            masterKey,
            KeySize,
            tenantId.Value.ToByteArray(bigEndian: true),
            KekInfo);

    private static string ComputeKeyId(byte[] masterKey)
    {
        byte[] idInput = new byte[KekInfo.Length + masterKey.Length];
        try
        {
            KekInfo.CopyTo(idInput, 0);
            masterKey.CopyTo(idInput, KekInfo.Length);
            return "local-v2-" + Convert.ToHexStringLower(SHA256.HashData(idInput))[..16];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(idInput);
        }
    }

    private KeyRing ResolveKeyRing()
    {
        if (_cachedKeyRing is not null)
        {
            return _cachedKeyRing;
        }

        DemographicsEncryptionOptions opts = _options.Value;
        string raw = opts.KeyBase64;
        if (!DemographicsEncryptionOptions.IsValidKey(raw))
        {
            throw new InvalidOperationException(DemographicsEncryptionOptions.InvalidKeyMessage);
        }

        byte[] currentMasterKey = Convert.FromBase64String(raw.Trim());
        string currentKeyId = ComputeKeyId(currentMasterKey);
        var byId = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [currentKeyId] = currentMasterKey,
        };
        var ordered = new List<byte[]> { currentMasterKey };

        if (opts.RetiredKeysBase64 is { Count: > 0 })
        {
            foreach (string retiredRaw in opts.RetiredKeysBase64)
            {
                if (string.IsNullOrWhiteSpace(retiredRaw))
                {
                    continue;
                }

                if (!DemographicsEncryptionOptions.IsValidKey(retiredRaw))
                {
                    throw new InvalidOperationException(DemographicsEncryptionOptions.InvalidRetiredKeyMessage);
                }

                byte[] retiredKey = Convert.FromBase64String(retiredRaw.Trim());
                string retiredKeyId = ComputeKeyId(retiredKey);
                if (byId.TryAdd(retiredKeyId, retiredKey))
                {
                    ordered.Add(retiredKey);
                }
            }
        }

        _cachedKeyRing = new KeyRing(currentKeyId, currentMasterKey, byId, ordered);
        return _cachedKeyRing;
    }

    private sealed record KeyRing(
        string CurrentKeyId,
        byte[] CurrentMasterKey,
        IReadOnlyDictionary<string, byte[]> MasterKeysById,
        IReadOnlyList<byte[]> OrderedMasterKeys);
}
