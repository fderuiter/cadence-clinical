using System;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Configuration;

namespace Cadence.Apps.Interop.Infrastructure.Security;

/// <summary>
/// Resolves the private key that signs a registered EHR endpoint's SMART Backend Services client assertions. Keys are
/// held server-side per tenant and named by the endpoint's <c>SigningKeyRef</c>; a request never carries one (#5436).
/// </summary>
public interface ISmartSigningKeys
{
    /// <summary>
    /// Returns the RSA private key named <paramref name="keyRef"/> for <paramref name="tenantId"/>, which the caller
    /// disposes, or false with the reason when the tenant identifier or reference is missing, invalid, not configured,
    /// or not a usable RSA private key of at least 2048 bits.
    /// </summary>
    bool TryGetPrivateKey(string? tenantId, string? keyRef, [NotNullWhen(true)] out RSA? key, out string error);
}

/// <summary>
/// Reads each key as PEM from configuration <c>SmartSigningKeys:&lt;tenantId&gt;:&lt;ref&gt;</c> (environment variable
/// <c>SmartSigningKeys__&lt;tenantId&gt;__&lt;ref&gt;</c>, normally fed from a secret store). There is no default and no
/// generated fallback: a missing or invalid tenant or key signs nothing (AGENTS.md §5, ADR-2256).
/// </summary>
public sealed partial class ConfigurationSmartSigningKeys(IConfiguration configuration) : ISmartSigningKeys
{
    /// <summary>The configuration section the keys are read from.</summary>
    public const string SectionName = "SmartSigningKeys";

    /// <summary>The smallest RSA key accepted for RS384/RS256 client assertions.</summary>
    public const int MinimumKeySizeBits = 2048;

    /// <summary>
    /// Whether <paramref name="tenantId"/> can scope a key lookup: ASCII letters, digits, hyphens and single underscores,
    /// at most 128 characters, without configuration-section delimiters (<c>__</c>).
    /// </summary>
    public static bool IsValidTenantId([NotNullWhen(true)] string? tenantId) =>
        tenantId is not null
        && !tenantId.Contains("__", StringComparison.Ordinal)
        && TenantIdPattern().IsMatch(tenantId);

    /// <summary>Whether <paramref name="keyRef"/> can name a key: letters, digits and underscores, at most 64.</summary>
    public static bool IsValidReference([NotNullWhen(true)] string? keyRef) =>
        keyRef is not null && KeyRefPattern().IsMatch(keyRef);

    /// <inheritdoc />
    public bool TryGetPrivateKey(string? tenantId, string? keyRef, [NotNullWhen(true)] out RSA? key, out string error)
    {
        key = null;
        if (!IsValidTenantId(tenantId))
        {
            error = "A valid tenant identifier is required to resolve a SMART signing key.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(keyRef))
        {
            error = "The endpoint has no signing key reference.";
            return false;
        }

        if (!IsValidReference(keyRef) || configuration[$"{SectionName}:{tenantId}:{keyRef}"] is not { Length: > 0 } pem)
        {
            error = $"Signing key '{keyRef}' is not configured.";
            return false;
        }

        var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(pem);
            // A public key imports too; only a private key can sign.
            _ = rsa.ExportParameters(includePrivateParameters: true);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            rsa.Dispose();
            error = $"Signing key '{keyRef}' is not a valid RSA private key in PEM form.";
            return false;
        }

        if (rsa.KeySize < MinimumKeySizeBits)
        {
            rsa.Dispose();
            error = $"Signing key '{keyRef}' is shorter than {MinimumKeySizeBits} bits.";
            return false;
        }

        key = rsa;
        error = string.Empty;
        return true;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,128}$")]
    private static partial Regex TenantIdPattern();

    [GeneratedRegex("^[A-Za-z0-9_]{1,64}$")]
    private static partial Regex KeyRefPattern();
}
