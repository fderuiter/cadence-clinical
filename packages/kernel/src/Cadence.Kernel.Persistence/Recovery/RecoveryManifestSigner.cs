using System;
using System.Buffers;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Cadence.Kernel.Recovery;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>Configuration options for HMAC-SHA256 signing of backup manifests and reconciliation certificates.</summary>
public sealed class RecoverySigningOptions
{
    /// <summary>Minimum signing secret length in bytes.</summary>
    public const int MinimumSecretBytes = 32;

    /// <summary>HMAC-SHA256 key bytes used to seal manifests and reconciliation certificates.</summary>
    public byte[] SigningKey { get; init; } = RandomNumberGenerator.GetBytes(MinimumSecretBytes);
}

/// <summary>
/// Canonical HMAC-SHA256 sealer and verifier for <see cref="BackupManifest"/> and
/// <see cref="ReconciliationCertificate"/> (<c>CORE-FEAT-753</c>, <c>CORE-FEAT-754</c>, <c>CORE-FEAT-755</c>).
/// </summary>
public sealed class RecoveryManifestSigner
{
    private const string ManifestEnvelopeVersion = "cadence.kernel.recovery.manifest/v1";
    private const string CertificateEnvelopeVersion = "cadence.kernel.recovery.certificate/v1";

    private readonly byte[] _key;

    public RecoveryManifestSigner(RecoverySigningOptions? options = null)
    {
        var candidate = options?.SigningKey;
        if (candidate is null || candidate.Length < RecoverySigningOptions.MinimumSecretBytes)
        {
            throw new ArgumentException(
                $"Recovery signing key must be at least {RecoverySigningOptions.MinimumSecretBytes} bytes.",
                nameof(options));
        }

        _key = [.. candidate];
    }

    public string ComputeManifestSeal(BackupManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var payload = SerializeCanonicalManifest(manifest);
        return Convert.ToHexStringLower(HMACSHA256.HashData(_key, payload));
    }

    public bool VerifyManifestSeal(BackupManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (string.IsNullOrWhiteSpace(manifest.ManifestIntegritySeal))
        {
            return false;
        }

        var expected = ComputeManifestSeal(manifest);
        return FixedTimeEqualsHex(expected, manifest.ManifestIntegritySeal);
    }

    public string ComputeCertificateSignature(ReconciliationCertificate certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        var payload = SerializeCanonicalCertificate(certificate);
        return Convert.ToHexStringLower(HMACSHA256.HashData(_key, payload));
    }

    public bool VerifyCertificateSignature(ReconciliationCertificate certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        if (string.IsNullOrWhiteSpace(certificate.CertificateSignature))
        {
            return false;
        }

        var expected = ComputeCertificateSignature(certificate);
        return FixedTimeEqualsHex(expected, certificate.CertificateSignature);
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
