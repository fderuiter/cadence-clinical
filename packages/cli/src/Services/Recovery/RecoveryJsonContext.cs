using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

using Cadence.Kernel;
using Cadence.Kernel.Recovery;

namespace Cadence.Cli.Services.Recovery;

/// <summary>Structured CLI output emitted by <c>cadence gxp recovery capture</c>.</summary>
public sealed record CliCaptureOutput(
    string Status,
    Guid BackupId,
    string OutputDirectory,
    string ManifestPath,
    string Sha256SumsPath,
    string PostgresVersion,
    string ConsistencyWatermarkLsn,
    string ExportedSnapshotId,
    long ActiveRecoveryEpoch,
    BackupCompletenessStatus CompletenessStatus,
    bool IsEligibleForActivation,
    int ArtifactCount,
    int TenantCount,
    IReadOnlyList<string> CompletenessFindings,
    string ManifestIntegritySeal);

/// <summary>Structured CLI output emitted by <c>cadence gxp recovery reconcile</c>.</summary>
public sealed record CliReconcileOutput(
    string Status,
    Guid ReportId,
    Guid BackupId,
    string CandidateDigest,
    ReconciliationStatus ReconciliationStatus,
    bool ManifestIntegrityValid,
    bool ArtifactChecksumsValid,
    bool EligibleForActivation,
    string ReportJsonPath,
    string ReportMarkdownPath,
    string? CertificatePath,
    int TenantsChecked,
    int ReceiptsChecked,
    int VersionsChecked,
    IReadOnlyList<string> BlockingReasons);

/// <summary>Structured CLI output emitted by <c>cadence gxp recovery activate</c>.</summary>
public sealed record CliActivateOutput(
    string Status,
    long PreviousEpoch,
    long ActiveEpoch,
    Guid BackupId,
    Guid CertificateId,
    DateTimeOffset ActivatedAtUtc,
    WriteAuthorityStatus WriteAuthority,
    IReadOnlyDictionary<TenantId, long> FencingAuditSequences);

/// <summary>Structured fail-closed error payload emitted by <c>cadence gxp recovery</c> commands.</summary>
public sealed record CliRecoveryErrorOutput(
    string Status,
    string ErrorCode,
    string Message,
    int ExitCode);

/// <summary>Native AOT-safe converter for <see cref="TenantId"/> (values and dictionary property names).</summary>
public sealed class TenantIdJsonConverter : JsonConverter<TenantId>
{
    public override TenantId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        return string.IsNullOrWhiteSpace(text) ? default : new TenantId(Guid.Parse(text));
    }

    public override void Write(Utf8JsonWriter writer, TenantId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value.ToString("D"));

    public override TenantId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(Guid.Parse(reader.GetString() ?? throw new JsonException("Expected TenantId property name.")));

    public override void WriteAsPropertyName(Utf8JsonWriter writer, TenantId value, JsonSerializerOptions options) =>
        writer.WritePropertyName(value.Value.ToString("D"));
}

/// <summary>Native AOT-safe converter for <see cref="StudyId"/>.</summary>
public sealed class StudyIdJsonConverter : JsonConverter<StudyId>
{
    public override StudyId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        return string.IsNullOrWhiteSpace(text) ? default : new StudyId(Guid.Parse(text));
    }

    public override void Write(Utf8JsonWriter writer, StudyId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value.ToString("D"));
}

/// <summary>Native AOT-safe converter for <see cref="SiteId"/>.</summary>
public sealed class SiteIdJsonConverter : JsonConverter<SiteId>
{
    public override SiteId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        return string.IsNullOrWhiteSpace(text) ? default : new SiteId(Guid.Parse(text));
    }

    public override void Write(Utf8JsonWriter writer, SiteId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value.ToString("D"));
}

/// <summary>Native AOT-safe converter for <see cref="ParticipantId"/>.</summary>
public sealed class ParticipantIdJsonConverter : JsonConverter<ParticipantId>
{
    public override ParticipantId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        return string.IsNullOrWhiteSpace(text) ? default : new ParticipantId(Guid.Parse(text));
    }

    public override void Write(Utf8JsonWriter writer, ParticipantId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value.ToString("D"));
}

/// <summary>
/// Source-generated <see cref="JsonSerializerContext"/> for all Kernel recovery contracts and CLI output payloads,
/// preserving 100% Native AOT compatibility with zero reflection-based serialization.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UseStringEnumConverter = true,
    Converters =
    [
        typeof(TenantIdJsonConverter),
        typeof(StudyIdJsonConverter),
        typeof(SiteIdJsonConverter),
        typeof(ParticipantIdJsonConverter),
    ])]
[JsonSerializable(typeof(BackupManifest))]
[JsonSerializable(typeof(SchemaAuditWatermark))]
[JsonSerializable(typeof(SignatureReceiptWatermark))]
[JsonSerializable(typeof(SchemaReconciliationSummary))]
[JsonSerializable(typeof(ProductWriteReceiptReconciliationEntry))]
[JsonSerializable(typeof(ReconciliationReport))]
[JsonSerializable(typeof(ReconciliationCertificate))]
[JsonSerializable(typeof(RecoveryActivationOutcome))]
[JsonSerializable(typeof(WriteAuthorityStatus))]
[JsonSerializable(typeof(CliCaptureOutput))]
[JsonSerializable(typeof(CliReconcileOutput))]
[JsonSerializable(typeof(CliActivateOutput))]
[JsonSerializable(typeof(CliRecoveryErrorOutput))]
public sealed partial class RecoveryJsonContext : JsonSerializerContext;

/// <summary>Native AOT serialization helpers backed strictly by <see cref="RecoveryJsonContext"/>.</summary>
public static class RecoveryJsonSerializer
{
    public static string Serialize(BackupManifest manifest) =>
        JsonSerializer.Serialize(manifest, RecoveryJsonContext.Default.BackupManifest);

    public static string Serialize(ReconciliationReport report) =>
        JsonSerializer.Serialize(report, RecoveryJsonContext.Default.ReconciliationReport);

    public static string Serialize(ReconciliationCertificate certificate) =>
        JsonSerializer.Serialize(certificate, RecoveryJsonContext.Default.ReconciliationCertificate);

    public static string Serialize(RecoveryActivationOutcome outcome) =>
        JsonSerializer.Serialize(outcome, RecoveryJsonContext.Default.RecoveryActivationOutcome);

    public static string Serialize(CliCaptureOutput output) =>
        JsonSerializer.Serialize(output, RecoveryJsonContext.Default.CliCaptureOutput);

    public static string Serialize(CliReconcileOutput output) =>
        JsonSerializer.Serialize(output, RecoveryJsonContext.Default.CliReconcileOutput);

    public static string Serialize(CliActivateOutput output) =>
        JsonSerializer.Serialize(output, RecoveryJsonContext.Default.CliActivateOutput);

    public static string Serialize(CliRecoveryErrorOutput output) =>
        JsonSerializer.Serialize(output, RecoveryJsonContext.Default.CliRecoveryErrorOutput);

    public static BackupManifest? DeserializeManifest(string json) =>
        JsonSerializer.Deserialize(json, RecoveryJsonContext.Default.BackupManifest);

    public static ReconciliationReport? DeserializeReport(string json) =>
        JsonSerializer.Deserialize(json, RecoveryJsonContext.Default.ReconciliationReport);

    public static ReconciliationCertificate? DeserializeCertificate(string json) =>
        JsonSerializer.Deserialize(json, RecoveryJsonContext.Default.ReconciliationCertificate);

    public static RecoveryActivationOutcome? DeserializeActivationOutcome(string json) =>
        JsonSerializer.Deserialize(json, RecoveryJsonContext.Default.RecoveryActivationOutcome);
}
