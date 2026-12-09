using System;
using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Cadence.Kernel.Persistence.Commands;

/// <summary>
/// The kernel audit chain's hashing rule (spec §5.3, CORE-FEAT-742): SHA-256, lower-case hex, over a canonical JSON
/// array of every field of <see cref="AuditEntryRecord"/> except <see cref="AuditEntryRecord.Hash"/>, in a fixed
/// order. Times are UTC with exactly six fractional digits, the precision PostgreSQL stores, so a chain verifies after
/// a database round-trip. Supports <see cref="EnvelopeV1"/> for legacy rows and <see cref="EnvelopeV2"/> for new rows
/// capturing delegated client identity, event time (<see cref="AuditEntryRecord.OccurredValid"/>), and outcome.
/// </summary>
internal static class KernelAuditHash
{
    /// <summary>Predecessor of a tenant's first entry.</summary>
    public const string Genesis = "";

    /// <summary>Legacy v1 canonical audit envelope identifier.</summary>
    public const string EnvelopeV1 = "cadence.kernel.audit/v1";

    /// <summary>Version 2 canonical audit envelope including delegated client, event time, and outcome.</summary>
    public const string EnvelopeV2 = "cadence.kernel.audit/v2";

    public static string Compute(AuditEntryRecord entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return string.Equals(entry.HashVersion, EnvelopeV1, StringComparison.Ordinal)
            ? ComputeV1(entry)
            : ComputeV2(entry);
    }

    internal static string ComputeV1(AuditEntryRecord entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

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

    internal static string ComputeV2(AuditEntryRecord entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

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

    internal static string FormatTime(DateTimeOffset value) =>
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
        if (value is { } timestamp)
        {
            writer.WriteStringValue(FormatTime(timestamp));
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}
