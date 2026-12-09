using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Configuration;

namespace Cadence.Products.Atlas.Startup;

/// <summary>
/// Issues and verifies HMAC-SHA256 site greenlight certification tokens sealed with <c>GATEWAY_SECRET</c>.
/// </summary>
public static class AtlasGreenlightTokenService
{
    private const string TokenType = "SITE_GREENLIGHT_ACTIVATION";
    private const string TokenVersion = "1";

    /// <summary>
    /// Resolves the required <c>GATEWAY_SECRET</c> used to seal and verify Atlas greenlight tokens.
    /// </summary>
    public static string ResolveSecret(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string? secret = configuration["GATEWAY_SECRET"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException("GATEWAY_SECRET is not configured; Atlas greenlight tokens cannot be sealed.");
        }

        return secret;
    }

    /// <summary>
    /// Generates a signed HMAC-SHA256 greenlight activation token for a certified clinical site.
    /// </summary>
    public static string GenerateToken(
        string siteIdentifier,
        string studyIdentifier,
        string countryCode,
        string certifiedBy,
        string secret,
        long issuedAtUnixSeconds,
        long expiresAtUnixSeconds,
        bool isOverridden = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(siteIdentifier);
        ArgumentException.ThrowIfNullOrWhiteSpace(studyIdentifier);
        ArgumentException.ThrowIfNullOrWhiteSpace(countryCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(certifiedBy);
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);

        var payload = new Dictionary<string, object?>
        {
            ["certified_by"] = certifiedBy.Trim(),
            ["country_code"] = countryCode.Trim().ToUpperInvariant(),
            ["expires_at"] = expiresAtUnixSeconds,
            ["is_overridden"] = isOverridden,
            ["issued_at"] = issuedAtUnixSeconds,
            ["site_id"] = siteIdentifier.Trim(),
            ["study_id"] = studyIdentifier.Trim(),
            ["token_type"] = TokenType,
            ["token_version"] = TokenVersion,
        };

        string json = JsonSerializer.Serialize(payload);
        string b64Payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        string signatureHex = ComputeSignatureHex(b64Payload, secret);
        return $"{b64Payload}.{signatureHex}";
    }

    /// <summary>
    /// Verifies that <paramref name="token"/> carries a valid HMAC-SHA256 signature, has not expired,
    /// and matches the expected study and site identifiers.
    /// </summary>
    public static bool VerifyToken(
        string? token,
        string expectedSiteIdentifier,
        string expectedStudyIdentifier,
        string secret,
        DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(token)
            || string.IsNullOrWhiteSpace(expectedSiteIdentifier)
            || string.IsNullOrWhiteSpace(expectedStudyIdentifier)
            || string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        string[] parts = token.Split('.');
        if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
        {
            return false;
        }

        string expectedHex = ComputeSignatureHex(parts[0], secret);
        byte[] expectedBytes = Encoding.ASCII.GetBytes(expectedHex);
        byte[] actualBytes = Encoding.ASCII.GetBytes(parts[1]);
        if (expectedBytes.Length != actualBytes.Length
            || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
        {
            return false;
        }

        try
        {
            string padded = parts[0].Replace('-', '+').Replace('_', '/');
            int remainder = padded.Length % 4;
            if (remainder > 0)
            {
                padded = padded.PadRight(padded.Length + (4 - remainder), '=');
            }

            byte[] payloadBytes = Convert.FromBase64String(padded);
            using JsonDocument doc = JsonDocument.Parse(payloadBytes);
            JsonElement root = doc.RootElement;

            if (!root.TryGetProperty("token_type", out JsonElement typeEl)
                || !string.Equals(typeEl.GetString(), TokenType, StringComparison.Ordinal))
            {
                return false;
            }

            if (!root.TryGetProperty("site_id", out JsonElement siteEl)
                || !string.Equals(siteEl.GetString(), expectedSiteIdentifier.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!root.TryGetProperty("study_id", out JsonElement studyEl)
                || !string.Equals(studyEl.GetString(), expectedStudyIdentifier.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!root.TryGetProperty("expires_at", out JsonElement expEl)
                || !expEl.TryGetInt64(out long expiresAt)
                || expiresAt <= nowUtc.ToUnixTimeSeconds())
            {
                return false;
            }

            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string ComputeSignatureHex(string base64UrlPayload, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        byte[] hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(base64UrlPayload));
        return Convert.ToHexStringLower(hash);
    }
}
