using System;
using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Cadence.Kernel.Recovery;

/// <summary>
/// Common contract for audit trail entries that can be hashed into the Kernel Merkle audit chain.
/// </summary>
public interface IKernelAuditHashable
{
    long Sequence { get; }
    DateTimeOffset RecordedAt { get; }
    DateTimeOffset? OccurredValid { get; }
    string ActorId { get; }
    string? DelegatedClientId { get; }
    string Action { get; }
    string Outcome { get; }
    string? AggregateType { get; }
    string? AggregateId { get; }
    long? AggregateVersion { get; }
    string ReasonForChange { get; }
    Guid ActivityId { get; }
    string Changes { get; }
    string PredecessorHash { get; }
    string HashVersion { get; }
}

/// <summary>
/// Canonical input fields for Kernel Merkle audit chain hashing (<see cref="KernelAuditCanonicalHash"/>).
/// </summary>
public readonly record struct KernelAuditHashInput(
    TenantId TenantId,
    long Sequence,
    DateTimeOffset RecordedAt,
    DateTimeOffset? OccurredValid,
    string ActorId,
    string? DelegatedClientId,
    string Action,
    string Outcome,
    string? AggregateType,
    string? AggregateId,
    long? AggregateVersion,
    string ReasonForChange,
    Guid ActivityId,
    string Changes,
    string PredecessorHash,
    string HashVersion)
{
    /// <summary>Builds a canonical hash input from any <see cref="IKernelAuditHashable"/> audit entry.</summary>
    public static KernelAuditHashInput From(TenantId tenantId, IKernelAuditHashable entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new(
            tenantId,
            entry.Sequence,
            entry.RecordedAt,
            entry.OccurredValid,
            entry.ActorId,
            entry.DelegatedClientId,
            entry.Action,
            entry.Outcome,
            entry.AggregateType,
            entry.AggregateId,
            entry.AggregateVersion,
            entry.ReasonForChange,
            entry.ActivityId,
            entry.Changes,
            entry.PredecessorHash,
            entry.HashVersion);
    }
}

/// <summary>
/// Shared Native AOT-compatible SHA-256 canonical audit chain hash engine used by both
/// <c>Cadence.Kernel.Persistence</c> and <c>Cadence.Cli</c>.
/// </summary>
public static class KernelAuditCanonicalHash
{
    public const string Genesis = "";
    public const string EnvelopeV1 = "cadence.kernel.audit/v1";
    public const string EnvelopeV2 = "cadence.kernel.audit/v2";

    public static string Compute(in KernelAuditHashInput entry) =>
        string.Equals(entry.HashVersion, EnvelopeV1, StringComparison.Ordinal)
            ? ComputeV1(in entry)
            : ComputeV2(in entry);

    public static string ComputeV1(in KernelAuditHashInput entry)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(EnvelopeV1);
            writer.WriteStringValue(entry.TenantId.Value.ToString("D"));
            writer.WriteNumberValue(entry.Sequence);
            writer.WriteStringValue(FormatTime(entry.RecordedAt));
            writer.WriteStringValue(entry.ActorId);
            writer.WriteStringValue(entry.Action);
            WriteNullable(writer, entry.AggregateType);
            WriteNullable(writer, entry.AggregateId);
            WriteNullableLong(writer, entry.AggregateVersion);
            writer.WriteStringValue(entry.ReasonForChange);
            writer.WriteStringValue(entry.ActivityId.ToString("D"));
            writer.WriteStringValue(entry.Changes);
            writer.WriteStringValue(entry.PredecessorHash);
            writer.WriteEndArray();
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.WrittenSpan));
    }

    public static string ComputeV2(in KernelAuditHashInput entry)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(EnvelopeV2);
            writer.WriteStringValue(entry.TenantId.Value.ToString("D"));
            writer.WriteNumberValue(entry.Sequence);
            writer.WriteStringValue(FormatTime(entry.RecordedAt));
            WriteNullableTime(writer, entry.OccurredValid);
            writer.WriteStringValue(entry.ActorId);
            WriteNullable(writer, entry.DelegatedClientId);
            writer.WriteStringValue(entry.Action);
            writer.WriteStringValue(entry.Outcome);
            WriteNullable(writer, entry.AggregateType);
            WriteNullable(writer, entry.AggregateId);
            WriteNullableLong(writer, entry.AggregateVersion);
            writer.WriteStringValue(entry.ReasonForChange);
            writer.WriteStringValue(entry.ActivityId.ToString("D"));
            writer.WriteStringValue(entry.Changes);
            writer.WriteStringValue(entry.PredecessorHash);
            writer.WriteEndArray();
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.WrittenSpan));
    }

    public static string FormatTime(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);

    private static void WriteNullable(Utf8JsonWriter writer, string? value)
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

    private static void WriteNullableLong(Utf8JsonWriter writer, long? value)
    {
        if (value is { } number)
        {
            writer.WriteNumberValue(number);
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    private static void WriteNullableTime(Utf8JsonWriter writer, DateTimeOffset? value)
    {
        if (value is { } ts)
        {
            writer.WriteStringValue(FormatTime(ts));
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}
