using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Security.Cryptography;

using Cadence.Kernel.Evidence;

namespace Cadence.Security.Audit;

/// <summary>
/// Public-key trust store resolving <c>kid -> publicKeyPem</c> across the active <see cref="IAuditCheckpointSigner"/>
/// key and optional retired NIST P-256 verification keys (<c>CADENCE_AUDIT_CHECKPOINT_RETIRED_PUBLIC_KEYS_JSON</c>)
/// (<c>PLAT-FEAT-703</c> Req 5).
/// </summary>
public sealed class AuditCheckpointTrustStore : IAuditCheckpointTrustStore
{
    private readonly ReadOnlyDictionary<string, string> _keys;

    /// <summary>Creates a trust store from an active signer and optional retired verification keys.</summary>
    public AuditCheckpointTrustStore(
        IAuditCheckpointSigner activeSigner,
        IReadOnlyDictionary<string, string>? retiredPublicKeys = null)
    {
        ArgumentNullException.ThrowIfNull(activeSigner);
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        AddValidatedKey(keys, activeSigner.KeyId, activeSigner.PublicKeyPem, nameof(activeSigner));

        if (retiredPublicKeys is not null)
        {
            foreach (KeyValuePair<string, string> entry in retiredPublicKeys)
            {
                if (string.IsNullOrWhiteSpace(entry.Key))
                {
                    throw new ArgumentException("Retired audit checkpoint key id must not be empty.", nameof(retiredPublicKeys));
                }

                string trimmedKid = entry.Key.Trim();
                if (string.Equals(trimmedKid, activeSigner.KeyId, StringComparison.Ordinal))
                {
                    continue;
                }

                AddValidatedKey(keys, trimmedKid, entry.Value, nameof(retiredPublicKeys));
            }
        }

        _keys = new ReadOnlyDictionary<string, string>(keys);
    }

    /// <summary>Creates a trust store directly from an explicit dictionary of <c>kid -> publicKeyPem</c>.</summary>
    public AuditCheckpointTrustStore(IReadOnlyDictionary<string, string> trustedPublicKeys)
    {
        ArgumentNullException.ThrowIfNull(trustedPublicKeys);
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> entry in trustedPublicKeys)
        {
            AddValidatedKey(keys, entry.Key, entry.Value, nameof(trustedPublicKeys));
        }

        _keys = new ReadOnlyDictionary<string, string>(keys);
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string> TrustedKeyIds => _keys.Keys;

    /// <inheritdoc />
    public bool TryGetPublicKeyPem(string keyId, out string? publicKeyPem)
    {
        if (string.IsNullOrWhiteSpace(keyId))
        {
            publicKeyPem = null;
            return false;
        }

        return _keys.TryGetValue(keyId.Trim(), out publicKeyPem);
    }

    private static void AddValidatedKey(
        Dictionary<string, string> keys,
        string keyId,
        string publicKeyPem,
        string paramName)
    {
        if (string.IsNullOrWhiteSpace(keyId))
        {
            throw new ArgumentException("Audit checkpoint key id must not be empty.", paramName);
        }

        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            throw new ArgumentException($"Audit checkpoint public key PEM for '{keyId}' must not be empty.", paramName);
        }

        if (!AuditCheckpointCrypto.TryImportNistP256PublicKey(publicKeyPem, out ECDsa? ecdsa, out string? failureReason))
        {
            throw new ArgumentException(
                $"Audit checkpoint trusted public key '{keyId}' is invalid: {failureReason}",
                paramName);
        }

        using (ecdsa)
        {
            keys[keyId.Trim()] = ecdsa!.ExportSubjectPublicKeyInfoPem();
        }
    }
}
