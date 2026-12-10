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
    public KernelError? Authorize(RecoveryCallerContext caller, RecoveryScope scope, string requiredCapability)
    {
        if (caller is null
            || scope is null
            || string.IsNullOrWhiteSpace(requiredCapability)
            || caller.Actor is null
            || string.IsNullOrWhiteSpace(caller.Actor.Id)
            || caller.GrantedCapabilities is null
            || !caller.GrantedCapabilities.Contains(requiredCapability))
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        if (scope.TenantIds is null
            || scope.TenantIds.Count == 0
            || caller.AuthorizedTenants is null
            || caller.AuthorizedTenants.Count == 0)
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        foreach (var tenantId in scope.TenantIds)
        {
            if (tenantId.IsEmpty || !caller.AuthorizedTenants.Contains(tenantId))
            {
                return RecoveryErrors.UnauthorizedScope;
            }
        }

        if (scope.StudyId is { } studyId)
        {
            if (studyId.IsEmpty || (caller.AuthorizedStudies is not null && !caller.AuthorizedStudies.Contains(studyId)))
            {
                return RecoveryErrors.UnauthorizedScope;
            }
        }
        else if (caller.AuthorizedStudies is { Count: > 0 })
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        if (scope.SiteId is { } siteId)
        {
            if (siteId.IsEmpty || (caller.AuthorizedSites is not null && !caller.AuthorizedSites.Contains(siteId)))
            {
                return RecoveryErrors.UnauthorizedScope;
            }
        }
        else if (caller.AuthorizedSites is { Count: > 0 })
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        if (scope.ParticipantId is { } participantId)
        {
            if (participantId.IsEmpty || (caller.AuthorizedParticipants is not null && !caller.AuthorizedParticipants.Contains(participantId)))
            {
                return RecoveryErrors.UnauthorizedScope;
            }
        }
        else if (caller.AuthorizedParticipants is { Count: > 0 })
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        if (scope.IncludeBlindedRecords && !caller.CanAccessBlindedScope)
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        return null;
    }
}

/// <summary>
/// Canonical HMAC-SHA256 manifest sealer and reconciliation certificate signer for <c>Cadence.Cli</c>, byte-for-byte
/// compatible with <c>Cadence.Kernel.Persistence.Recovery.RecoveryManifestSigner</c>.
/// </summary>
public sealed class CliRecoverySigner
{
    public const int MinimumSecretBytes = 32;
    public const string SigningKeyEnvironmentVariable = "CADENCE_RECOVERY_SIGNING_KEY";

    private const string ManifestEnvelopeVersion = "cadence.kernel.recovery.manifest/v1";
    private const string CertificateEnvelopeVersion = "cadence.kernel.recovery.certificate/v1";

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

    public string ComputeManifestSeal(BackupManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return Convert.ToHexStringLower(HMACSHA256.HashData(_key, SerializeCanonicalManifest(manifest)));
    }

    public bool VerifyManifestSeal(BackupManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (string.IsNullOrWhiteSpace(manifest.ManifestIntegritySeal))
        {
            return false;
        }

        return FixedTimeEqualsHex(ComputeManifestSeal(manifest), manifest.ManifestIntegritySeal);
    }

    public string ComputeCertificateSignature(ReconciliationCertificate certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return Convert.ToHexStringLower(HMACSHA256.HashData(_key, SerializeCanonicalCertificate(certificate)));
    }

    public bool VerifyCertificateSignature(ReconciliationCertificate certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        if (string.IsNullOrWhiteSpace(certificate.CertificateSignature))
        {
            return false;
        }

        return FixedTimeEqualsHex(ComputeCertificateSignature(certificate), certificate.CertificateSignature);
    }

    private static bool FixedTimeEqualsHex(string expected, string actual)
    {
        var left = Encoding.UTF8.GetBytes(expected);
        var right = Encoding.UTF8.GetBytes(actual);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    private static byte[] SerializeCanonicalManifest(BackupManifest manifest)
    {
        var buffer = new ArrayBufferWriter<byte>(1024);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(ManifestEnvelopeVersion);
            writer.WriteStringValue(manifest.BackupId.ToString("D"));
            writer.WriteStringValue(FormatUtc(manifest.CapturedAtUtc));
            writer.WriteStringValue(manifest.PostgresVersion);
            writer.WriteStringValue(manifest.ConsistencyWatermarkLsn);
            writer.WriteStringValue(manifest.ExportedSnapshotId);
            writer.WriteNumberValue(manifest.ActiveRecoveryEpoch);
            writer.WriteStringValue(manifest.CompletenessStatus.ToString());
            writer.WriteBooleanValue(manifest.IsEligibleForActivation);

            writer.WriteStartArray();
            foreach (var tenant in manifest.DeclaredScope.TenantIds.OrderBy(t => t.Value))
            {
                writer.WriteStringValue(tenant.Value.ToString("D"));
            }

            writer.WriteEndArray();
            WriteNullableGuid(writer, manifest.DeclaredScope.StudyId?.Value);
            WriteNullableGuid(writer, manifest.DeclaredScope.SiteId?.Value);
            WriteNullableGuid(writer, manifest.DeclaredScope.ParticipantId?.Value);
            writer.WriteBooleanValue(manifest.DeclaredScope.IncludeBlindedRecords);

            writer.WriteStartArray();
            foreach (var wm in manifest.TenantWatermarks.OrderBy(w => w.TenantId.Value))
            {
                writer.WriteStartArray();
                writer.WriteStringValue(wm.TenantId.Value.ToString("D"));
                writer.WriteNumberValue(wm.AuditHeadSequence);
                writer.WriteStringValue(wm.AuditHeadHash);
                writer.WriteNumberValue(wm.LatestSealSequence);
                WriteNullableString(writer, wm.LatestSealHash);
                writer.WriteNumberValue(wm.AuditEntryCount);
                writer.WriteNumberValue(wm.IdempotencyRecordCount);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();

            writer.WriteStartArray();
            foreach (var artifact in manifest.Artifacts.OrderBy(a => a.RelativePath, StringComparer.Ordinal))
            {
                writer.WriteStartArray();
                writer.WriteStringValue(artifact.RelativePath);
                writer.WriteStringValue(artifact.Sha256Hex);
                writer.WriteNumberValue(artifact.ByteLength);
                writer.WriteStringValue(artifact.Category);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();

            writer.WriteStartArray();
            foreach (var finding in manifest.CompletenessFindings.OrderBy(f => f, StringComparer.Ordinal))
            {
                writer.WriteStringValue(finding);
            }

            writer.WriteEndArray();
            writer.WriteEndArray();
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static byte[] SerializeCanonicalCertificate(ReconciliationCertificate certificate)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(CertificateEnvelopeVersion);
            writer.WriteStringValue(certificate.CertificateId.ToString("D"));
            writer.WriteStringValue(certificate.BackupId.ToString("D"));
            writer.WriteStringValue(certificate.CandidateDigest);
            writer.WriteStringValue(FormatUtc(certificate.IssuedAtUtc));
            writer.WriteStringValue(certificate.IssuedBy);
            writer.WriteNumberValue(certificate.VerifiedReceipts);
            writer.WriteNumberValue(certificate.VerifiedVersions);
            writer.WriteNumberValue(certificate.VerifiedAuditEntries);
            writer.WriteEndArray();
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static string FormatUtc(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);

    private static void WriteNullableGuid(Utf8JsonWriter writer, Guid? value)
    {
        if (value is { } id)
        {
            writer.WriteStringValue(id.ToString("D"));
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string? value)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }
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
