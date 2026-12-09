using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Beacon.Consent;

/// <summary>
/// Configuration for HMAC-SHA256 signing and verification of short-lived consent comprehension attestation tokens.
/// </summary>
public sealed class BeaconComprehensionOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "BeaconComprehension";

    /// <summary>Configuration key (<c>BEACON_COMPREHENSION_TOKEN_KEY</c>, base64 of 32 bytes).</summary>
    public const string ConfigurationKey = "BEACON_COMPREHENSION_TOKEN_KEY";

    /// <summary>Required decoded key length in bytes (256-bit HMAC).</summary>
    public const int KeySizeBytes = 32;

    /// <summary>Base64-encoded 256-bit HMAC key distinct from staff gateway and participant step-up secrets.</summary>
    public string? KeyBase64 { get; set; }

    /// <summary>Returns true when <paramref name="keyBase64"/> decodes to a 32-byte key.</summary>
    public static bool IsValidKey(string? keyBase64)
    {
        if (string.IsNullOrWhiteSpace(keyBase64))
        {
            return false;
        }

        try
        {
            return Convert.FromBase64String(keyBase64.Trim()).Length == KeySizeBytes;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Decodes and validates the configured 32-byte HMAC key.</summary>
    public byte[] DecodeKey()
    {
        if (!IsValidKey(KeyBase64))
        {
            throw new InvalidOperationException($"{ConfigurationKey} must be set to a base64-encoded {KeySizeBytes}-byte key.");
        }

        return Convert.FromBase64String(KeyBase64!.Trim());
    }
}

/// <summary>
/// Registers startup-validated <see cref="BeaconComprehensionOptions"/> so hosts fail closed when
/// <c>BEACON_COMPREHENSION_TOKEN_KEY</c> is missing, malformed, or reuses another signing secret.
/// </summary>
public static class BeaconComprehensionServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="BeaconComprehensionOptions"/> with fail-closed startup validation and key-isolation checks.
    /// </summary>
    public static IServiceCollection AddBeaconComprehensionAttestation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<BeaconComprehensionOptions>()
            .Configure<IServiceProvider>((options, sp) =>
            {
                IConfiguration? cfg = sp.GetService<IConfiguration>();
                if (cfg is null)
                {
                    return;
                }

                cfg.GetSection(BeaconComprehensionOptions.SectionName).Bind(options);
                options.KeyBase64 ??= cfg[BeaconComprehensionOptions.ConfigurationKey];
            })
            .Validate(
                options => BeaconComprehensionOptions.IsValidKey(options.KeyBase64),
                $"{BeaconComprehensionOptions.ConfigurationKey} must be set to a base64-encoded {BeaconComprehensionOptions.KeySizeBytes}-byte key.")
            .ValidateOnStart();

        services.AddOptions<BeaconComprehensionOptions>()
            .Validate<IConfiguration>(
                (options, cfg) => IsIsolatedFromOtherSecrets(options.KeyBase64, cfg),
                $"{BeaconComprehensionOptions.ConfigurationKey} must be cryptographically distinct from staff gateway and participant step-up secrets.")
            .ValidateOnStart();

        return services;
    }

    private static bool IsIsolatedFromOtherSecrets(string? keyBase64, IConfiguration cfg)
    {
        if (string.IsNullOrWhiteSpace(keyBase64))
        {
            return false;
        }

        string trimmed = keyBase64.Trim();
        string? gatewaySecret = cfg[GxPAttestationConstants.GatewaySecretConfigurationKey];
        if (!string.IsNullOrWhiteSpace(gatewaySecret)
            && string.Equals(trimmed, gatewaySecret.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        string? portalSigSecret = cfg["BEACON_PORTAL_SIGNATURE_SECRET"]
            ?? cfg["BeaconPortal:SignatureSigningSecret"];
        if (!string.IsNullOrWhiteSpace(portalSigSecret)
            && string.Equals(trimmed, portalSigSecret.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }
}

/// <summary>Payload claims stored inside a server-signed consent comprehension attestation token.</summary>
public sealed record ConsentComprehensionTokenData(
    string Subject,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string TemplateCode,
    string ConsentRevision,
    string Locale,
    string DocumentDigestSha256,
    int Score,
    long IssuedAtUnix,
    long ExpiresAtUnix,
    string Jti);

/// <summary>
/// Issues and verifies short-lived, single-use HMAC-SHA256 signed consent comprehension attestation tokens.
/// </summary>
public static class ConsentComprehensionTokenService
{
    /// <summary>Prefix prepended when recording single-use comprehension token IDs in <see cref="IGxPSingleUseTokenStore"/>.</summary>
    public const string UseStoreKeyPrefix = "comprehension:";

    /// <summary>Maximum allowed comprehension attestation token lifetime (15 minutes).</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromMinutes(15);

    /// <summary>Allowed clock skew between issuing and verifying calls (5 seconds).</summary>
    public static readonly TimeSpan ClockSkew = GxPAttestationConstants.ClockSkew;

    private const int MaxJtiLength = 128 - 14; // 128 minus "comprehension:".Length

    /// <summary>
    /// Issues an HMAC-SHA256 signed comprehension attestation token bound to participant, tenant, study,
    /// pinned template revision, locale, document SHA-256 digest, and server-computed score.
    /// </summary>
    public static (string Token, DateTimeOffset ExpiresAtUtc) IssueToken(
        string participantSubject,
        string tenantId,
        string studyId,
        string templateCode,
        string consentRevision,
        string locale,
        string documentDigestSha256,
        int score,
        byte[] secret,
        DateTimeOffset now,
        TimeSpan? lifetime = null)
    {
        ValidateSecret(secret);
        ArgumentException.ThrowIfNullOrWhiteSpace(participantSubject);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(studyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(templateCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(consentRevision);
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentDigestSha256);

        if (score is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(score), "Comprehension score must be between 0 and 100.");
        }

        TimeSpan ttl = lifetime ?? MaxLifetime;
        if (ttl <= TimeSpan.Zero || ttl > MaxLifetime)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Token lifetime must be positive and within MaxLifetime.");
        }

        DateTimeOffset expiresAt = now.Add(ttl);
        var payload = new Dictionary<string, object>
        {
            ["sub"] = participantSubject.Trim(),
            ["tenant_id"] = tenantId.Trim(),
            ["study_id"] = studyId.Trim(),
            ["template_code"] = templateCode.Trim(),
            ["consent_revision"] = consentRevision.Trim(),
            ["locale"] = locale.Trim(),
            ["document_digest_sha256"] = documentDigestSha256.Trim(),
            ["score"] = score,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = expiresAt.ToUnixTimeSeconds(),
            ["jti"] = Guid.NewGuid().ToString("D"),
        };

        string json = JsonSerializer.Serialize(payload);
        string encodedPayload = Base64UrlEncode(Encoding.UTF8.GetBytes(json));
        byte[] sig = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(encodedPayload));
        string encodedSig = Base64UrlEncode(sig);

        return ($"{encodedPayload}.{encodedSig}", expiresAt);
    }

    /// <summary>
    /// Verifies signature, acceptance window, score bounds, and exact scope + pinned document bindings
    /// of a comprehension attestation token.
    /// </summary>
    public static bool VerifyToken(
        string? token,
        string expectedSubject,
        string expectedTenantId,
        string expectedStudyId,
        string expectedTemplateCode,
        string expectedConsentRevision,
        string expectedLocale,
        string expectedDocumentDigestSha256,
        byte[] secret,
        DateTimeOffset now,
        out ConsentComprehensionTokenData? tokenData)
    {
        tokenData = null;
        ValidateSecret(secret);

        if (string.IsNullOrWhiteSpace(token)
            || string.IsNullOrWhiteSpace(expectedSubject)
            || string.IsNullOrWhiteSpace(expectedTenantId)
            || string.IsNullOrWhiteSpace(expectedStudyId)
            || string.IsNullOrWhiteSpace(expectedTemplateCode)
            || string.IsNullOrWhiteSpace(expectedConsentRevision)
            || string.IsNullOrWhiteSpace(expectedLocale)
            || string.IsNullOrWhiteSpace(expectedDocumentDigestSha256))
        {
            return false;
        }

        string[] parts = token.Trim().Split('.');
        if (parts.Length != 2)
        {
            return false;
        }

        string encodedPayload = parts[0];
        string encodedSig = parts[1];
        string expectedSig = Base64UrlEncode(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(encodedPayload)));
        byte[] actualSigBytes = Encoding.ASCII.GetBytes(encodedSig);
        byte[] expectedSigBytes = Encoding.ASCII.GetBytes(expectedSig);
        if (actualSigBytes.Length != expectedSigBytes.Length
            || !CryptographicOperations.FixedTimeEquals(actualSigBytes, expectedSigBytes))
        {
            return false;
        }

        try
        {
            byte[] payloadBytes = Base64UrlDecode(encodedPayload);
            using JsonDocument doc = JsonDocument.Parse(payloadBytes);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryGetRequiredString(root, "sub", out string subject)
                || !TryGetRequiredString(root, "tenant_id", out string tenant)
                || !TryGetRequiredString(root, "study_id", out string study)
                || !TryGetRequiredString(root, "template_code", out string templateCode)
                || !TryGetRequiredString(root, "consent_revision", out string consentRevision)
                || !TryGetRequiredString(root, "locale", out string locale)
                || !TryGetRequiredString(root, "document_digest_sha256", out string documentDigestSha256)
                || !TryGetRequiredString(root, "jti", out string jti)
                || !root.TryGetProperty("score", out JsonElement scoreEl) || !scoreEl.TryGetInt32(out int score)
                || !root.TryGetProperty("iat", out JsonElement iatEl) || !iatEl.TryGetInt64(out long issuedAtUnix)
                || !root.TryGetProperty("exp", out JsonElement expEl) || !expEl.TryGetInt64(out long expiresAtUnix)
                || jti.Length > MaxJtiLength
                || score is < 0 or > 100)
            {
                return false;
            }

            DateTimeOffset issuedAt = DateTimeOffset.FromUnixTimeSeconds(issuedAtUnix);
            DateTimeOffset expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiresAtUnix);
            if (expiresAt <= issuedAt
                || expiresAt - issuedAt > MaxLifetime
                || now < issuedAt - ClockSkew
                || now >= expiresAt + ClockSkew)
            {
                return false;
            }

            if (!string.Equals(subject.Trim(), expectedSubject.Trim(), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(tenant.Trim(), expectedTenantId.Trim(), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(study.Trim(), expectedStudyId.Trim(), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(templateCode.Trim(), expectedTemplateCode.Trim(), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(consentRevision.Trim(), expectedConsentRevision.Trim(), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(locale.Trim(), expectedLocale.Trim(), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(documentDigestSha256.Trim(), expectedDocumentDigestSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!Guid.TryParse(tenant.Trim(), out Guid parsedTenantGuid)
                || !Guid.TryParse(study.Trim(), out Guid parsedStudyGuid))
            {
                return false;
            }

            tokenData = new ConsentComprehensionTokenData(
                subject,
                new ClinicalTenantId(parsedTenantGuid),
                new ClinicalStudyId(parsedStudyGuid),
                templateCode,
                consentRevision,
                locale,
                documentDigestSha256,
                score,
                issuedAtUnix,
                expiresAtUnix,
                jti);
            return true;
        }
        catch
        {
            tokenData = null;
            return false;
        }
    }

    private static bool TryGetRequiredString(JsonElement root, string propertyName, out string value)
    {
        if (root.TryGetProperty(propertyName, out JsonElement element)
            && element.ValueKind == JsonValueKind.String)
        {
            string? text = element.GetString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                value = text;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static void ValidateSecret(byte[] secret)
    {
        if (secret is null || secret.Length != BeaconComprehensionOptions.KeySizeBytes)
        {
            throw new ArgumentException(
                $"A {BeaconComprehensionOptions.KeySizeBytes}-byte HMAC secret ({BeaconComprehensionOptions.ConfigurationKey}) is required.",
                nameof(secret));
        }
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        string padded = value.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }

        return Convert.FromBase64String(padded);
    }
}
