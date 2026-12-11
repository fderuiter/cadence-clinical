using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Recovery;

namespace Cadence.Cli.Services.Recovery;

/// <summary>
/// Fail-closed scope and capability authorizer for <c>cadence gxp recovery</c> commands, matching
/// <c>RecoveryScopeAuthorizer</c> semantics and revealing zero restricted records, fields, counts, or identifiers.
/// </summary>
public sealed class CliRecoveryScopeAuthorizer : IRecoveryScopeAuthorizer
{
    public KernelError? Authorize(RecoveryCallerContext caller, RecoveryScope scope, string requiredCapability) =>
        RecoveryCanonicalSigner.AuthorizeScope(caller, scope, requiredCapability);
}

/// <summary>
/// Canonical HMAC-SHA256 manifest sealer and reconciliation certificate signer for <c>Cadence.Cli</c>, byte-for-byte
/// compatible with <c>Cadence.Kernel.Persistence.Recovery.RecoveryManifestSigner</c>.
/// </summary>
public sealed class CliRecoverySigner
{
    public const int MinimumSecretBytes = RecoveryCanonicalSigner.MinimumSecretBytes;
    public const string SigningKeyEnvironmentVariable = "CADENCE_RECOVERY_SIGNING_KEY";

    private readonly byte[] _key;

    public CliRecoverySigner(byte[] signingKey)
    {
        if (signingKey is null || signingKey.Length < MinimumSecretBytes)
        {
            throw new ArgumentException(
                $"Recovery signing key must be at least {MinimumSecretBytes} bytes.",
                nameof(signingKey));
        }

        _key = [.. signingKey];
    }

    public static byte[] ResolveSigningKey(string? explicitKey = null, Func<string, string?>? getEnv = null)
    {
        string? raw;
        if (!string.IsNullOrWhiteSpace(explicitKey))
        {
            raw = explicitKey.Trim();
        }
        else
        {
            var envVal = getEnv is not null
                ? getEnv(SigningKeyEnvironmentVariable)
                : Environment.GetEnvironmentVariable(SigningKeyEnvironmentVariable);
            raw = envVal?.Trim();
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException(
                $"Recovery signing key is required. Pass --signing-key or set {SigningKeyEnvironmentVariable}.");
        }

        if (raw.StartsWith("base64:", StringComparison.OrdinalIgnoreCase))
        {
            var decoded = Convert.FromBase64String(raw["base64:".Length..]);
            if (decoded.Length < MinimumSecretBytes)
            {
                throw new InvalidOperationException($"Decoded recovery signing key must be at least {MinimumSecretBytes} bytes.");
            }

            return decoded;
        }

        var utf8 = Encoding.UTF8.GetBytes(raw);
        if (utf8.Length < MinimumSecretBytes)
        {
            throw new InvalidOperationException($"Recovery signing key must be at least {MinimumSecretBytes} bytes.");
        }

        return utf8;
    }

    public string ComputeManifestSeal(BackupManifest manifest) =>
        RecoveryCanonicalSigner.ComputeManifestSeal(_key, manifest);

    public bool VerifyManifestSeal(BackupManifest manifest) =>
        RecoveryCanonicalSigner.VerifyManifestSeal(_key, manifest);

    public string ComputeCertificateSignature(ReconciliationCertificate certificate) =>
        RecoveryCanonicalSigner.ComputeCertificateSignature(_key, certificate);

    public bool VerifyCertificateSignature(ReconciliationCertificate certificate) =>
        RecoveryCanonicalSigner.VerifyCertificateSignature(_key, certificate);
}

/// <summary>
/// Redacts blinded treatment assignments and IdentityVault PII from operator-facing reconciliation outputs
/// (<c>CORE-FEAT-754</c>).
/// </summary>
public static partial class CliRecoveryRedactor
{
    public const string RedactedPlaceholder = "[REDACTED]";

    private static readonly Regex SensitiveKeyValuePattern = BuildSensitiveKeyValueRegex();
    private static readonly Regex EmailPattern = BuildEmailRegex();
    private static readonly Regex SsnPattern = BuildSsnRegex();

    public static string RedactOperatorText(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var result = SensitiveKeyValuePattern.Replace(input, match => $"{match.Groups[1].Value}={RedactedPlaceholder}");
        result = SsnPattern.Replace(result, RedactedPlaceholder);
        result = EmailPattern.Replace(result, RedactedPlaceholder);
        return result;
    }

    public static bool ContainsSensitiveMarker(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        return SensitiveKeyValuePattern.IsMatch(input)
            || SsnPattern.IsMatch(input)
            || EmailPattern.IsMatch(input);
    }

    [GeneratedRegex(
        @"(?i)\b(treatment_arm|treatmentArm|arm_assignment|armAssignment|randomization_code|randomizationCode|unblinded_arm|blinding_code|full_name|fullName|first_name|last_name|date_of_birth|dateOfBirth|dob|ssn|national_id|phone_number|identity_vault_payload)\s*[:=]\s*""?[^"",;\r\n\}\]]+""?",
        RegexOptions.CultureInvariant)]
    private static partial Regex BuildSensitiveKeyValueRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex BuildEmailRegex();

    [GeneratedRegex(@"\b\d{3}-\d{2}-\d{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex BuildSsnRegex();
}
