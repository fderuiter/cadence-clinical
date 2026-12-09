using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Cadence.Core.GxP.Signatures;

/// <summary>
/// Provides versioned (<c>kid</c>-identified) HMAC-SHA256 signing and verification keys for Core 21 CFR Part 11
/// electronic signature receipts, supporting zero-downtime key rotation.
/// </summary>
public interface IGxPSignatureKeyProvider
{
    /// <summary>Gets the active signing key identifier (<c>kid</c>).</summary>
    string ActiveKeyId { get; }

    /// <summary>
    /// Gets whether an explicit signing key was configured via configuration or environment variables rather than
    /// falling back to a development-only key.
    /// </summary>
    bool IsExplicitlyConfigured { get; }

    /// <summary>Returns the active signing key identifier and raw HMAC-SHA256 key bytes.</summary>
    (string KeyId, byte[] Key) GetSigningKey();

    /// <summary>
    /// Attempts to resolve the verification key bytes for <paramref name="keyId"/> so receipts signed under
    /// rotated historical keys remain verifiable.
    /// </summary>
    bool TryGetVerificationKey(string keyId, out byte[] key);
}

/// <summary>
/// Configuration-backed <see cref="IGxPSignatureKeyProvider"/> supporting active and rotated <c>kid</c>-versioned
/// HMAC-SHA256 keys via <c>GXP_ESIGN_HMAC_KEY</c>, <c>GXP_ESIGN_HMAC_KEY_ID</c>, and <c>GXP_ESIGN_HMAC_KEYS</c>
/// (or <c>GxP:ESignature:SigningKey</c>, <c>GxP:ESignature:ActiveKeyId</c>, <c>GxP:ESignature:Keys</c>).
/// </summary>
public sealed class ConfiguredGxPSignatureKeyProvider : IGxPSignatureKeyProvider
{
    /// <summary>Environment variable / configuration key for the primary HMAC-SHA256 signing secret.</summary>
    public const string SigningKeyConfigurationKey = "GXP_ESIGN_HMAC_KEY"; // pragma: allowlist secret

    /// <summary>Environment variable / configuration key for the active <c>kid</c> identifier.</summary>
    public const string ActiveKeyIdConfigurationKey = "GXP_ESIGN_HMAC_KEY_ID";

    /// <summary>
    /// Environment variable / configuration key for additional rotated verification keys in
    /// <c>kid1=secret1;kid2=secret2</c> format.
    /// </summary>
    public const string RotatedKeysConfigurationKey = "GXP_ESIGN_HMAC_KEYS"; // pragma: allowlist secret

    /// <summary>Minimum character length required for configured HMAC-SHA256 signing secrets.</summary>
    public const int MinimumSecretLength = 32;

    /// <summary>Default key identifier when <c>GXP_ESIGN_HMAC_KEY_ID</c> is not specified.</summary>
    public const string DefaultKeyId = "v1";

    private static readonly byte[] DevFallbackKey = SHA256.HashData(
        Encoding.UTF8.GetBytes("cadence-core-gxp-esig-dev-only-key-do-not-use-in-production"));

    private readonly Dictionary<string, byte[]> _keys = new(StringComparer.Ordinal);

    /// <summary>Creates a key provider backed by host <paramref name="configuration"/> and environment variables.</summary>
    /// <param name="configuration">Optional host configuration.</param>
    public ConfiguredGxPSignatureKeyProvider(IConfiguration? configuration = null)
    {
        string activeKeyId = ResolveValue(configuration, ActiveKeyIdConfigurationKey, "GxP:ESignature:ActiveKeyId")
            ?? DefaultKeyId;
        activeKeyId = string.IsNullOrWhiteSpace(activeKeyId) ? DefaultKeyId : activeKeyId.Trim();

        string? primarySecret = ResolveValue(configuration, SigningKeyConfigurationKey, "GxP:ESignature:SigningKey");
        string? rotatedSpec = ResolveValue(configuration, RotatedKeysConfigurationKey, "GxP:ESignature:Keys");

        if (!string.IsNullOrWhiteSpace(rotatedSpec))
        {
            ParseRotatedKeys(rotatedSpec, _keys);
        }

        if (!string.IsNullOrWhiteSpace(primarySecret))
        {
            string trimmed = primarySecret.Trim();
            if (trimmed.Length < MinimumSecretLength)
            {
                throw new InvalidOperationException(
                    $"{SigningKeyConfigurationKey} must be at least {MinimumSecretLength} characters.");
            }

            _keys[activeKeyId] = Encoding.UTF8.GetBytes(trimmed);
            ActiveKeyId = activeKeyId;
            IsExplicitlyConfigured = true;
            return;
        }

        if (_keys.ContainsKey(activeKeyId))
        {
            ActiveKeyId = activeKeyId;
            IsExplicitlyConfigured = true;
            return;
        }

        ActiveKeyId = activeKeyId;
        _keys[activeKeyId] = DevFallbackKey;
        IsExplicitlyConfigured = false;
    }

    /// <summary>Creates a key provider directly from an explicit keyring (primarily for unit tests and rotation tests).</summary>
    /// <param name="activeKeyId">Active key identifier (<c>kid</c>).</param>
    /// <param name="keys">Keyring mapping each <c>kid</c> to its raw secret bytes.</param>
    public ConfiguredGxPSignatureKeyProvider(string activeKeyId, IReadOnlyDictionary<string, byte[]> keys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(activeKeyId);
        ArgumentNullException.ThrowIfNull(keys);

        string trimmedActive = activeKeyId.Trim();
        foreach (KeyValuePair<string, byte[]> entry in keys)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Key);
            if (entry.Value is null || entry.Value.Length < MinimumSecretLength)
            {
                throw new ArgumentException(
                    $"Signing key '{entry.Key}' must be at least {MinimumSecretLength} bytes.",
                    nameof(keys));
            }

            _keys[entry.Key.Trim()] = [.. entry.Value];
        }

        if (!_keys.ContainsKey(trimmedActive))
        {
            throw new ArgumentException($"Active key id '{trimmedActive}' was not found in the keyring.", nameof(activeKeyId));
        }

        ActiveKeyId = trimmedActive;
        IsExplicitlyConfigured = true;
    }

    /// <inheritdoc />
    public string ActiveKeyId { get; }

    /// <inheritdoc />
    public bool IsExplicitlyConfigured { get; }

    /// <inheritdoc />
    public (string KeyId, byte[] Key) GetSigningKey() => (ActiveKeyId, _keys[ActiveKeyId]);

    /// <inheritdoc />
    public bool TryGetVerificationKey(string keyId, out byte[] key)
    {
        if (string.IsNullOrWhiteSpace(keyId))
        {
            key = [];
            return false;
        }

        return _keys.TryGetValue(keyId.Trim(), out key!);
    }

    private static string? ResolveValue(IConfiguration? configuration, string primaryKey, string nestedKey)
    {
        string? fromConfig = configuration?[primaryKey] ?? configuration?[nestedKey];
        if (!string.IsNullOrWhiteSpace(fromConfig))
        {
            return fromConfig;
        }

        return Environment.GetEnvironmentVariable(primaryKey);
    }

    private static void ParseRotatedKeys(string spec, Dictionary<string, byte[]> target)
    {
        foreach (string segment in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int separator = segment.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0 || separator >= segment.Length - 1)
            {
                throw new InvalidOperationException(
                    $"{RotatedKeysConfigurationKey} entries must use 'kid=secret' format separated by ';'.");
            }

            string kid = segment[..separator].Trim();
            string secret = segment[(separator + 1)..].Trim();
            if (string.IsNullOrWhiteSpace(kid) || secret.Length < MinimumSecretLength)
            {
                throw new InvalidOperationException(
                    $"Rotated key '{kid}' in {RotatedKeysConfigurationKey} must be at least {MinimumSecretLength} characters.");
            }

            target[kid] = Encoding.UTF8.GetBytes(secret);
        }
    }
}

/// <summary>
/// Fail-closed startup guard refusing to boot outside <c>Development</c> when
/// <see cref="IGxPSignatureKeyProvider"/> is not backed by an explicitly configured HMAC-SHA256 signing key.
/// </summary>
public sealed class GxPSignatureKeyStartupCheck(
    IGxPSignatureKeyProvider keyProvider,
    IHostEnvironment environment) : IHostedLifecycleService
{
    /// <inheritdoc />
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Validate();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StartedAsync(CancellationToken cancellationToken) => StartAsync(cancellationToken);

    /// <inheritdoc />
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void Validate()
    {
        if (environment.IsDevelopment() || keyProvider.IsExplicitlyConfigured)
        {
            return;
        }

        throw new InvalidOperationException(
            $"Core GxP e-signature HMAC key is not explicitly configured outside Development. " +
            $"Configure {ConfiguredGxPSignatureKeyProvider.SigningKeyConfigurationKey} with at least " +
            $"{ConfiguredGxPSignatureKeyProvider.MinimumSecretLength} characters.");
    }
}
