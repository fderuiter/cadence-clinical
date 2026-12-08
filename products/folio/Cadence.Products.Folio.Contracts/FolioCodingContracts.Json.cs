using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cadence.Products.Folio.Contracts;

internal static class FolioWireJsonHelpers
{
    internal static string? ReadOptionalString(JsonElement root, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop))
            {
                return prop.ValueKind == JsonValueKind.Null ? null : prop.GetString();
            }
        }

        return null;
    }

    internal static int ReadInt(JsonElement root, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop) && prop.TryGetInt32(out int val))
            {
                return val;
            }
        }

        return 0;
    }

    internal static Guid ReadGuid(JsonElement root, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop) && prop.ValueKind == JsonValueKind.String && prop.TryGetGuid(out Guid g))
            {
                return g;
            }
        }

        return Guid.Empty;
    }

    internal static DateTime ReadDateTime(JsonElement root, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop)
                && prop.ValueKind == JsonValueKind.String
                && DateTime.TryParse(prop.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime dt))
            {
                return dt;
            }
        }

        return default;
    }

    internal static void WriteOptionalString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }
}

/// <summary>JSON converter for <see cref="SynonymRuleResponse"/>.</summary>
public sealed class SynonymRuleResponseJsonConverter : JsonConverter<SynonymRuleResponse>
{
    /// <inheritdoc />
    public override SynonymRuleResponse Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        return new SynonymRuleResponse(
            FolioWireJsonHelpers.ReadGuid(root, "id", "Id"),
            FolioWireJsonHelpers.ReadOptionalString(root, "scope", "Scope") ?? string.Empty,
            FolioWireJsonHelpers.ReadOptionalString(root, "study_key", "studyKey", "StudyKey", "study_id", "studyId", "StudyId"),
            FolioWireJsonHelpers.ReadOptionalString(root, "verbatim_text", "verbatimText", "VerbatimText") ?? string.Empty,
            FolioWireJsonHelpers.ReadOptionalString(root, "dictionary_type", "dictionaryType", "DictionaryType") ?? string.Empty,
            FolioWireJsonHelpers.ReadOptionalString(root, "dictionary_version", "dictionaryVersion", "DictionaryVersion") ?? string.Empty,
            FolioWireJsonHelpers.ReadOptionalString(root, "target_code", "targetCode", "TargetCode") ?? string.Empty,
            FolioWireJsonHelpers.ReadOptionalString(root, "target_term", "targetTerm", "TargetTerm") ?? string.Empty,
            FolioWireJsonHelpers.ReadOptionalString(root, "target_level", "targetLevel", "TargetLevel"),
            FolioWireJsonHelpers.ReadOptionalString(root, "status", "Status") ?? string.Empty,
            FolioWireJsonHelpers.ReadGuid(root, "import_job_id", "importJobId", "ImportJobId"),
            FolioWireJsonHelpers.ReadOptionalString(root, "created_by", "createdBy", "CreatedBy") ?? string.Empty,
            FolioWireJsonHelpers.ReadDateTime(root, "created_at", "createdAt", "CreatedAt"),
            FolioWireJsonHelpers.ReadOptionalString(root, "reason_for_change", "reasonForChange", "ReasonForChange") ?? string.Empty);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SynonymRuleResponse value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("id", value.Id);
        writer.WriteString("scope", value.Scope);
        FolioWireJsonHelpers.WriteOptionalString(writer, "study_id", value.StudyKey);
        writer.WriteString("verbatim_text", value.VerbatimText);
        writer.WriteString("dictionary_type", value.DictionaryType);
        writer.WriteString("dictionary_version", value.DictionaryVersion);
        writer.WriteString("target_code", value.TargetCode);
        writer.WriteString("target_term", value.TargetTerm);
        FolioWireJsonHelpers.WriteOptionalString(writer, "target_level", value.TargetLevel);
        writer.WriteString("status", value.Status);
        writer.WriteString("import_job_id", value.ImportJobId);
        writer.WriteString("created_by", value.CreatedBy);
        writer.WriteString("created_at", value.CreatedAt);
        writer.WriteString("reason_for_change", value.ReasonForChange);
        writer.WriteEndObject();
    }
}

/// <summary>JSON converter for <see cref="BulkSynonymImportJobResponse"/>.</summary>
public sealed class BulkSynonymImportJobResponseJsonConverter : JsonConverter<BulkSynonymImportJobResponse>
{
    /// <inheritdoc />
    public override BulkSynonymImportJobResponse Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        return new BulkSynonymImportJobResponse(
            FolioWireJsonHelpers.ReadGuid(root, "id", "Id"),
            FolioWireJsonHelpers.ReadOptionalString(root, "scope", "Scope") ?? string.Empty,
            FolioWireJsonHelpers.ReadOptionalString(root, "study_key", "studyKey", "StudyKey", "study_id", "studyId", "StudyId"),
            FolioWireJsonHelpers.ReadOptionalString(root, "file_name", "fileName", "FileName") ?? string.Empty,
            FolioWireJsonHelpers.ReadOptionalString(root, "file_hash", "fileHash", "FileHash") ?? string.Empty,
            FolioWireJsonHelpers.ReadInt(root, "total_rows", "totalRows", "TotalRows"),
            FolioWireJsonHelpers.ReadInt(root, "valid_rows", "validRows", "ValidRows"),
            FolioWireJsonHelpers.ReadInt(root, "duplicate_rows", "duplicateRows", "DuplicateRows"),
            FolioWireJsonHelpers.ReadInt(root, "invalid_rows", "invalidRows", "InvalidRows"),
            FolioWireJsonHelpers.ReadOptionalString(root, "status", "Status") ?? string.Empty,
            FolioWireJsonHelpers.ReadOptionalString(root, "created_by", "createdBy", "CreatedBy") ?? string.Empty,
            FolioWireJsonHelpers.ReadDateTime(root, "created_at", "createdAt", "CreatedAt"),
            FolioWireJsonHelpers.ReadOptionalString(root, "reason_for_change", "reasonForChange", "ReasonForChange") ?? string.Empty);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, BulkSynonymImportJobResponse value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("id", value.Id);
        writer.WriteString("scope", value.Scope);
        FolioWireJsonHelpers.WriteOptionalString(writer, "study_id", value.StudyKey);
        writer.WriteString("file_name", value.FileName);
        writer.WriteString("file_hash", value.FileHash);
        writer.WriteNumber("total_rows", value.TotalRows);
        writer.WriteNumber("valid_rows", value.ValidRows);
        writer.WriteNumber("duplicate_rows", value.DuplicateRows);
        writer.WriteNumber("invalid_rows", value.InvalidRows);
        writer.WriteString("status", value.Status);
        writer.WriteString("created_by", value.CreatedBy);
        writer.WriteString("created_at", value.CreatedAt);
        writer.WriteString("reason_for_change", value.ReasonForChange);
        writer.WriteEndObject();
    }
}
