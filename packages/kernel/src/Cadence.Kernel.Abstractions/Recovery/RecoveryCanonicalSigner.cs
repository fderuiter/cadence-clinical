using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Recovery;

/// <summary>
/// Native AOT-compatible shared authorization, canonical HMAC-SHA256 signing, and fencing payload helpers
/// used by both <c>Cadence.Cli</c> and <c>Cadence.Kernel.Persistence</c>.
/// </summary>
public static class RecoveryCanonicalSigner
{
    public const int MinimumSecretBytes = 32;
    public const string ManifestEnvelopeVersion = "cadence.kernel.recovery.manifest/v1";
    public const string CertificateEnvelopeVersion = "cadence.kernel.recovery.certificate/v1";

    public static KernelError? AuthorizeScope(
        RecoveryCallerContext? caller,
        RecoveryScope? scope,
        string? requiredCapability)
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

        if (!IsOptionalScopeAuthorized(scope.StudyId, caller.AuthorizedStudies)
            || !IsOptionalScopeAuthorized(scope.SiteId, caller.AuthorizedSites)
            || !IsOptionalScopeAuthorized(scope.ParticipantId, caller.AuthorizedParticipants))
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        if (scope.IncludeBlindedRecords && !caller.CanAccessBlindedScope)
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        return null;
    }

    public static string ComputeManifestSeal(byte[] key, BackupManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(manifest);
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, SerializeCanonicalManifest(manifest)));
    }

    public static bool VerifyManifestSeal(byte[] key, BackupManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(manifest);
        if (string.IsNullOrWhiteSpace(manifest.ManifestIntegritySeal))
        {
            return false;
        }

        return FixedTimeEqualsHex(ComputeManifestSeal(key, manifest), manifest.ManifestIntegritySeal);
    }

    public static string ComputeCertificateSignature(byte[] key, ReconciliationCertificate certificate)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(certificate);
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, SerializeCanonicalCertificate(certificate)));
    }

    public static bool VerifyCertificateSignature(byte[] key, ReconciliationCertificate certificate)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(certificate);
        if (string.IsNullOrWhiteSpace(certificate.CertificateSignature))
        {
            return false;
        }

        return FixedTimeEqualsHex(ComputeCertificateSignature(key, certificate), certificate.CertificateSignature);
    }

    public static CommandResult<BackupManifest> BuildSignedManifest(
        Guid backupId,
        DateTimeOffset capturedAt,
        RecoveryScope scope,
        string pgVersion,
        string walLsn,
        string snapshotId,
        long activeEpoch,
        IReadOnlyList<TenantAuditWatermark> watermarks,
        IReadOnlyList<BackupArtifactDigest> artifacts,
        Func<BackupManifest, string> computeManifestSeal,
        IReadOnlyList<SchemaAuditWatermark>? schemaWatermarks = null,
        IReadOnlyList<SignatureReceiptWatermark>? signatureWatermarks = null)
    {
        ArgumentNullException.ThrowIfNull(computeManifestSeal);

        var findings = RecoverySharedLogic.EvaluateCompleteness(watermarks, artifacts);
        var isEligible = findings.Count == 0;
        var completeness = isEligible
            ? BackupCompletenessStatus.Complete
            : BackupCompletenessStatus.IneligibleForActivation;

        var unsignedManifest = new BackupManifest(
            backupId,
            capturedAt,
            scope,
            pgVersion,
            walLsn,
            snapshotId,
            activeEpoch,
            watermarks,
            artifacts,
            completeness,
            isEligible,
            findings,
            ManifestIntegritySeal: string.Empty,
            SchemaWatermarks: schemaWatermarks is { Count: > 0 } ? schemaWatermarks : null,
            SignatureWatermarks: signatureWatermarks is { Count: > 0 } ? signatureWatermarks : null);

        var seal = computeManifestSeal(unsignedManifest);
        return CommandResult<BackupManifest>.Success(unsignedManifest with { ManifestIntegritySeal = seal });
    }

    public static string SerializeFencingPayload(
        long previousEpoch,
        long activeEpoch,
        Guid backupId,
        Guid certificateId,
        string candidateDigest)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("previous_epoch", previousEpoch);
            writer.WriteNumber("active_epoch", activeEpoch);
            writer.WriteString("backup_id", backupId.ToString("D"));
            writer.WriteString("certificate_id", certificateId.ToString("D"));
            writer.WriteString("candidate_digest", candidateDigest);
            writer.WriteBoolean("fenced_prior_epochs", true);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static bool IsOptionalScopeAuthorized<TId>(TId? requested, IReadOnlySet<TId>? allowed)
        where TId : struct
    {
        if (requested is { } id)
        {
            if (EqualityComparer<TId>.Default.Equals(id, default)
                || (allowed is not null && !allowed.Contains(id)))
            {
                return false;
            }
        }
        else if (allowed is { Count: > 0 })
        {
            return false;
        }

        return true;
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

            if (manifest.SchemaWatermarks is { Count: > 0 } || manifest.SignatureWatermarks is { Count: > 0 })
            {
                writer.WriteStartArray();
                if (manifest.SchemaWatermarks is { Count: > 0 } schemaWms)
                {
                    foreach (var sw in schemaWms
                        .OrderBy(w => w.TenantId.Value)
                        .ThenBy(w => w.SchemaName, StringComparer.Ordinal))
                    {
                        writer.WriteStartArray();
                        writer.WriteStringValue(sw.TenantId.Value.ToString("D"));
                        writer.WriteStringValue(sw.SchemaName);
                        writer.WriteNumberValue(sw.EntryCount);
                        writer.WriteStringValue(sw.SchemaMerkleRootSha256);
                        WriteNullableString(writer, sw.LatestBlockHash);
                        writer.WriteBooleanValue(sw.RequiresBlindingAuthority);
                        writer.WriteBooleanValue(sw.BlindedScopeWithheld);
                        writer.WriteEndArray();
                    }
                }

                writer.WriteEndArray();

                writer.WriteStartArray();
                if (manifest.SignatureWatermarks is { Count: > 0 } sigWms)
                {
                    foreach (var sig in sigWms.OrderBy(w => w.TenantId.Value))
                    {
                        writer.WriteStartArray();
                        writer.WriteStringValue(sig.TenantId.Value.ToString("D"));
                        writer.WriteNumberValue(sig.ReceiptCount);
                        writer.WriteNumberValue(sig.ConsumedTokenCount);
                        writer.WriteStringValue(sig.ReceiptsDigestSha256);
                        writer.WriteEndArray();
                    }
                }

                writer.WriteEndArray();
            }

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
