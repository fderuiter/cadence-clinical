using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Application.Commands;

/// <summary>
/// Deterministic semantic payload canonicalizer for scoped idempotency reconciliation (<c>CORE-FEAT-704</c>).
/// </summary>
public sealed class SemanticPayloadCanonicalizer : ISemanticPayloadCanonicalizer
{
    /// <summary>Shared stateless instance used as the default pipeline canonicalizer.</summary>
    public static SemanticPayloadCanonicalizer Instance { get; } = new();

    private static readonly HashSet<string> ExcludedMetadataProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "fileName",
        "idempotencyKey",
        "recordedAt",
        "activityId",
        "correlationId",
        "causationId",
        "receiptTimestamp",
        "hasReasonDetail",
    };

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <inheritdoc />
    public string Canonicalize(ICommand command, Type commandType, ProposalId? proposal = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(commandType);

        string rawJson;
        if (command is ImportProtocolDraft { RequestFingerprint: { Length: > 0 } } importDraft)
        {
            rawJson = JsonSerializer.Serialize(
                new
                {
                    importDraft.TenantId,
                    importDraft.StudyId,
                    importDraft.RequestFingerprint,
                    importDraft.ExpectedCurrentVersionId,
                    importDraft.IdempotencyKey,
                    importDraft.ReasonForChange,
                },
                KernelCommandPipeline.JsonOptions);
        }
        else
        {
            rawJson = JsonSerializer.Serialize(command, commandType, KernelCommandPipeline.JsonOptions);
        }

        return CanonicalizeJson(rawJson);
    }

    /// <inheritdoc />
    public string CanonicalizeJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            WriteCanonicalElement(writer, document.RootElement, isRootCommandObject: true);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <inheritdoc />
    public string ComputeDigest(ICommand command, Type commandType, ProposalId? proposal = null)
    {
        var canonical = Canonicalize(command, commandType, proposal);
        var payload = commandType.FullName + "\n" + canonical;
        if (proposal is { } executed)
        {
            payload += "\nproposal:" + executed;
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    private static void WriteCanonicalElement(Utf8JsonWriter writer, JsonElement element, bool isRootCommandObject)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteCanonicalObject(writer, element, isRootCommandObject);
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonicalElement(writer, item, isRootCommandObject: false);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                WriteCanonicalString(writer, element.GetString() ?? string.Empty);
                break;
            case JsonValueKind.Number:
                WriteCanonicalNumber(writer, element);
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                writer.WriteNullValue();
                break;
        }
    }

    private static void WriteCanonicalObject(Utf8JsonWriter writer, JsonElement element, bool isRootCommandObject)
    {
        var hasReasonDetailFlag = false;
        var hasReasonDetailValue = false;
        if (isRootCommandObject && element.TryGetProperty("hasReasonDetail", out var flagProp) && flagProp.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            hasReasonDetailFlag = true;
            hasReasonDetailValue = flagProp.GetBoolean();
        }

        var properties = new List<(string NormalizedName, JsonElement Value)>();
        foreach (var prop in element.EnumerateObject())
        {
            if (ExcludedMetadataProperties.Contains(prop.Name))
            {
                continue;
            }

            // Preserve omission vs explicit null when the command carries HasReasonDetail.
            if (hasReasonDetailFlag
                && string.Equals(prop.Name, "reasonDetail", StringComparison.OrdinalIgnoreCase)
                && !hasReasonDetailValue
                && prop.Value.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            var normalizedName = prop.Name.Normalize(NormalizationForm.FormC);
            properties.Add((normalizedName, prop.Value));
        }

        properties.Sort((a, b) => string.CompareOrdinal(a.NormalizedName, b.NormalizedName));

        writer.WriteStartObject();
        foreach (var (name, value) in properties)
        {
            writer.WritePropertyName(name);
            WriteCanonicalElement(writer, value, isRootCommandObject: false);
        }

        writer.WriteEndObject();
    }

    private static void WriteCanonicalString(Utf8JsonWriter writer, string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormC);
        var trimmed = normalized.Trim();
        if (trimmed.Length >= 2 && ((trimmed[0] == '{' && trimmed[^1] == '}') || (trimmed[0] == '[' && trimmed[^1] == ']')))
        {
            try
            {
                using var nested = JsonDocument.Parse(trimmed);
                using var nestedBuffer = new MemoryStream();
                using (var nestedWriter = new Utf8JsonWriter(nestedBuffer, WriterOptions))
                {
                    WriteCanonicalElement(nestedWriter, nested.RootElement, isRootCommandObject: false);
                }

                writer.WriteStringValue(Encoding.UTF8.GetString(nestedBuffer.ToArray()));
                return;
            }
            catch (JsonException)
            {
                // Plain string that happens to start/end with braces; emit normalized text as-is.
            }
        }

        writer.WriteStringValue(normalized);
    }

    private static void WriteCanonicalNumber(Utf8JsonWriter writer, JsonElement element)
    {
        var raw = element.GetRawText();
        if (decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var dec))
        {
            writer.WriteRawValue(NormalizeDecimal(dec), skipInputValidation: true);
            return;
        }

        if (element.TryGetDouble(out var dbl))
        {
            var normalized = BitConverter.DoubleToInt64Bits(dbl) == BitConverter.DoubleToInt64Bits(-0.0d) ? 0d : dbl;
            writer.WriteNumberValue(normalized);
            return;
        }

        writer.WriteRawValue(raw, skipInputValidation: true);
    }

    private static string NormalizeDecimal(decimal value)
    {
        if (value == 0m)
        {
            return "0";
        }

        var text = value.ToString("0.############################", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }
}

/// <summary>
/// Extracts the explicit <see cref="IdempotencyScope"/> tuple from a <see cref="CommandExecution"/>.
/// </summary>
public static class IdempotencyScopeResolver
{
    private static readonly ConcurrentDictionary<Type, ScopeAccessors> Cache = new();

    /// <summary>Resolves the scoped idempotency tuple for <paramref name="execution"/>.</summary>
    public static IdempotencyScope Resolve(CommandExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        var accessors = Cache.GetOrAdd(execution.Command.GetType(), BuildAccessors);

        var sponsorId = execution.Metadata.SponsorId is { IsEmpty: false } metaSponsor
            ? metaSponsor.Value
            : accessors.GetSponsorId(execution.Command);

        var studyId = execution.Metadata.StudyId is { IsEmpty: false } metaStudy
            ? metaStudy.Value
            : accessors.GetStudyId(execution.Command);

        var delegatedClientId = (execution.Metadata.DelegatedClientId ?? string.Empty).Trim();
        return new IdempotencyScope(sponsorId, studyId, delegatedClientId, execution.CommandType);
    }

    private static ScopeAccessors BuildAccessors(Type commandType)
    {
        var sponsorProp = commandType.GetProperty("SponsorId", BindingFlags.Public | BindingFlags.Instance);
        var studyProp = commandType.GetProperty("StudyId", BindingFlags.Public | BindingFlags.Instance);

        return new ScopeAccessors(
            cmd => ExtractGuid(sponsorProp?.GetValue(cmd)),
            cmd => ExtractGuid(studyProp?.GetValue(cmd)));
    }

    private static Guid ExtractGuid(object? value) => value switch
    {
        OrganizationId org when !org.IsEmpty => org.Value,
        StudyId study when !study.IsEmpty => study.Value,
        Guid guid => guid,
        _ => Guid.Empty,
    };

    private sealed record ScopeAccessors(Func<ICommand, Guid> GetSponsorId, Func<ICommand, Guid> GetStudyId);
}
