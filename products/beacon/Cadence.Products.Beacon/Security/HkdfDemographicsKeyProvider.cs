using System;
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
}

/// <summary>
/// HKDF-SHA256 per-tenant KEK provider modeled on Kernel <c>LocalVaultKeyProvider</c> (ADR-2458).
/// Derives a tenant-isolated 256-bit KEK from <see cref="DemographicsEncryptionOptions.KeyBase64"/> salted with
/// <c>tenantId.Value.ToByteArray(bigEndian: true)</c> and info <c>"cadence.beacon.demographics.kek.v2"</c>.
/// @req:PRD-SUB-001
/// </summary>
public sealed class HkdfDemographicsKeyProvider : IDemographicsKeyProvider
{
    private const int KeySize = 32;
    private static readonly byte[] KekInfo = Encoding.UTF8.GetBytes("cadence.beacon.demographics.kek.v2");

    private readonly IOptions<DemographicsEncryptionOptions> _options;
    private byte[]? _cachedMasterKey;
    private string? _cachedKeyId;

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

        (byte[] masterKey, string keyId) = ResolveMasterKey();
        byte[] kek = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            masterKey,
            KeySize,
            tenantId.Value.ToByteArray(bigEndian: true),
            KekInfo);
        return new DemographicsKey(keyId, kek);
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

        (_, string currentKeyId) = ResolveMasterKey();
        if (!string.Equals(keyId, currentKeyId, StringComparison.Ordinal))
        {
            throw new CryptographicException("Requested demographics key id is not available.");
        }

        return CurrentKey(tenantId);
    }

    private (byte[] MasterKey, string KeyId) ResolveMasterKey()
    {
        if (_cachedMasterKey is not null && _cachedKeyId is not null)
        {
            return (_cachedMasterKey, _cachedKeyId);
        }

        string raw = _options.Value.KeyBase64;
        if (!DemographicsEncryptionOptions.IsValidKey(raw))
        {
            throw new InvalidOperationException(DemographicsEncryptionOptions.InvalidKeyMessage);
        }

        byte[] masterKey = Convert.FromBase64String(raw.Trim());
        byte[] idInput = new byte[KekInfo.Length + masterKey.Length];
        try
        {
            KekInfo.CopyTo(idInput, 0);
            masterKey.CopyTo(idInput, KekInfo.Length);
            string keyId = "local-v2-" + Convert.ToHexStringLower(SHA256.HashData(idInput))[..16];
            _cachedMasterKey = masterKey;
            _cachedKeyId = keyId;
            return (masterKey, keyId);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(idInput);
        }
    }
}
