using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cadence.Products.Atlas.Contracts;

internal static class AtlasWireJsonHelpers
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

    internal static bool ReadBool(JsonElement root, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop) && prop.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return prop.GetBoolean();
            }
        }

        return false;
    }

    internal static IReadOnlyList<string>? ReadStringList(JsonElement root, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop))
            {
                if (prop.ValueKind == JsonValueKind.Null)
                {
                    return null;
                }

                if (prop.ValueKind == JsonValueKind.Array)
                {
                    var items = new List<string>();
                    foreach (JsonElement item in prop.EnumerateArray())
                    {
                        if (item.GetString() is { } text)
                        {
                            items.Add(text);
                        }
                    }

                    return items;
                }
            }
        }

        return null;
    }
}

/// <summary>JSON converter for <see cref="SiteActivationRequest"/>.</summary>
public sealed class SiteActivationRequestJsonConverter : JsonConverter<SiteActivationRequest>
{
    /// <inheritdoc />
    public override SiteActivationRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        string? studyKey = AtlasWireJsonHelpers.ReadOptionalString(doc.RootElement, "study_key", "studyKey", "StudyKey", "study_id", "studyId", "StudyId");
        if (studyKey is null)
        {
            throw new JsonException("Required property 'study_key' (or 'study_id') is missing.");
        }

        return new SiteActivationRequest(studyKey);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SiteActivationRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("study_key", value.StudyKey);
        writer.WriteEndObject();
    }
}

/// <summary>JSON converter for <see cref="EtmfCompletenessWebhookPayload"/>.</summary>
public sealed class EtmfCompletenessWebhookPayloadJsonConverter : JsonConverter<EtmfCompletenessWebhookPayload>
{
    /// <inheritdoc />
    public override EtmfCompletenessWebhookPayload Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        string studyKey = AtlasWireJsonHelpers.ReadOptionalString(root, "study_key", "studyKey", "StudyKey", "study_id", "studyId", "StudyId") ?? string.Empty;
        string? siteKey = AtlasWireJsonHelpers.ReadOptionalString(root, "site_key", "siteKey", "SiteKey", "site_id", "siteId", "SiteId");
        string milestone = AtlasWireJsonHelpers.ReadOptionalString(root, "milestone", "Milestone") ?? string.Empty;
        bool isComplete = AtlasWireJsonHelpers.ReadBool(root, "is_complete", "isComplete", "IsComplete");
        IReadOnlyList<string>? missing = AtlasWireJsonHelpers.ReadStringList(root, "missing_artifacts", "missingArtifacts", "MissingArtifacts");
        return new EtmfCompletenessWebhookPayload(studyKey, siteKey, milestone, isComplete, missing);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, EtmfCompletenessWebhookPayload value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("study_key", value.StudyKey);
        if (value.SiteKey is not null)
        {
            writer.WriteString("site_key", value.SiteKey);
        }
        else
        {
            writer.WriteNull("site_key");
        }

        writer.WriteString("milestone", value.Milestone);
        writer.WriteBoolean("is_complete", value.IsComplete);
        if (value.MissingArtifacts is null)
        {
            writer.WriteNull("missing_artifacts");
        }
        else
        {
            writer.WriteStartArray("missing_artifacts");
            foreach (string item in value.MissingArtifacts)
            {
                writer.WriteStringValue(item);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }
}

/// <summary>JSON converter for <see cref="EtmfSiteCompletenessItem"/>.</summary>
public sealed class EtmfSiteCompletenessItemJsonConverter : JsonConverter<EtmfSiteCompletenessItem>
{
    /// <inheritdoc />
    public override EtmfSiteCompletenessItem Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        string? siteRaw = AtlasWireJsonHelpers.ReadOptionalString(root, "site_key", "siteKey", "SiteKey", "site_id", "siteId", "SiteId");
        AtlasSiteCode siteKey;
        try
        {
            siteKey = new AtlasSiteCode(siteRaw ?? string.Empty);
        }
        catch (ArgumentException ex)
        {
            throw new JsonException(ex.Message, ex);
        }

        bool isComplete = AtlasWireJsonHelpers.ReadBool(root, "is_complete", "isComplete", "IsComplete");
        IReadOnlyList<string>? missing = AtlasWireJsonHelpers.ReadStringList(root, "missing_artifacts", "missingArtifacts", "MissingArtifacts");
        return new EtmfSiteCompletenessItem(siteKey, isComplete, missing);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, EtmfSiteCompletenessItem value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("site_key", value.SiteKey.Value);
        writer.WriteBoolean("is_complete", value.IsComplete);
        if (value.MissingArtifacts is null)
        {
            writer.WriteNull("missing_artifacts");
        }
        else
        {
            writer.WriteStartArray("missing_artifacts");
            foreach (string item in value.MissingArtifacts)
            {
                writer.WriteStringValue(item);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }
}

/// <summary>JSON converter for <see cref="EtmfCompletenessBatchWebhookPayload"/>.</summary>
public sealed class EtmfCompletenessBatchWebhookPayloadJsonConverter : JsonConverter<EtmfCompletenessBatchWebhookPayload>
{
    /// <inheritdoc />
    public override EtmfCompletenessBatchWebhookPayload Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        string? studyRaw = AtlasWireJsonHelpers.ReadOptionalString(root, "study_key", "studyKey", "StudyKey", "study_id", "studyId", "StudyId");
        AtlasStudyCode studyKey;
        try
        {
            studyKey = new AtlasStudyCode(studyRaw ?? string.Empty);
        }
        catch (ArgumentException ex)
        {
            throw new JsonException(ex.Message, ex);
        }

        string milestone = AtlasWireJsonHelpers.ReadOptionalString(root, "milestone", "Milestone") ?? string.Empty;
        var sites = new List<EtmfSiteCompletenessItem>();
        if (root.TryGetProperty("sites", out JsonElement sitesProp) && sitesProp.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in sitesProp.EnumerateArray())
            {
                EtmfSiteCompletenessItem? parsed = JsonSerializer.Deserialize<EtmfSiteCompletenessItem>(item.GetRawText(), options);
                if (parsed is not null)
                {
                    sites.Add(parsed);
                }
            }
        }
        else if (root.TryGetProperty("Sites", out JsonElement pascalSites) && pascalSites.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in pascalSites.EnumerateArray())
            {
                EtmfSiteCompletenessItem? parsed = JsonSerializer.Deserialize<EtmfSiteCompletenessItem>(item.GetRawText(), options);
                if (parsed is not null)
                {
                    sites.Add(parsed);
                }
            }
        }

        return new EtmfCompletenessBatchWebhookPayload(studyKey, milestone, sites);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, EtmfCompletenessBatchWebhookPayload value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("study_key", value.StudyKey.Value);
        writer.WriteString("milestone", value.Milestone);
        writer.WriteStartArray("sites");
        foreach (EtmfSiteCompletenessItem site in value.Sites)
        {
            JsonSerializer.Serialize(writer, site, options);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
