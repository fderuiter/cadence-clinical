using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cadence.Kernel.Serialization;

/// <summary>
/// Generic <see cref="JsonConverter{T}"/> for strongly-typed GUID value objects that writes canonical UUID strings
/// and accepts both plain UUID strings and legacy <c>{"value":"..."}</c> objects on read.
/// </summary>
/// <typeparam name="TId">The strongly-typed GUID struct identifier.</typeparam>
public abstract class GuidValueObjectJsonConverter<TId> : JsonConverter<TId>
    where TId : struct
{
    /// <summary>Constructs a typed identifier from a <see cref="Guid"/>.</summary>
    /// <param name="value">Underlying UUID value.</param>
    protected abstract TId Create(Guid value);

    /// <summary>Extracts the underlying <see cref="Guid"/> from a typed identifier.</summary>
    /// <param name="id">Typed identifier instance.</param>
    protected abstract Guid GetValue(TId id);

    /// <inheritdoc />
    public override TId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return Create(Guid.Empty);
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            return ParseGuidString(ref reader);
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            return ReadLegacyObject(ref reader);
        }

        throw new JsonException($"Unexpected token {reader.TokenType} when parsing {typeof(TId).Name}.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, TId value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(GetValue(value));
    }

    /// <inheritdoc />
    public override TId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string? raw = reader.GetString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Create(Guid.Empty);
        }

        if (Guid.TryParse(raw, out Guid guid))
        {
            return Create(guid);
        }

        throw new JsonException($"Unable to parse property name '{raw}' as {typeof(TId).Name}.");
    }

    /// <inheritdoc />
    public override void WriteAsPropertyName(Utf8JsonWriter writer, TId value, JsonSerializerOptions options)
    {
        writer.WritePropertyName(GetValue(value).ToString("D"));
    }

    private TId ReadLegacyObject(ref Utf8JsonReader reader)
    {
        Guid parsed = Guid.Empty;
        bool foundValue = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return foundValue ? Create(parsed) : Create(Guid.Empty);
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException($"Unexpected token {reader.TokenType} when parsing {typeof(TId).Name}.");
            }

            string? propName = reader.GetString();
            if (!reader.Read())
            {
                throw new JsonException($"Unexpected end of JSON when parsing {typeof(TId).Name}.");
            }

            if (string.Equals(propName, "value", StringComparison.OrdinalIgnoreCase))
            {
                parsed = reader.TokenType == JsonTokenType.Null
                    ? Guid.Empty
                    : GetValue(ParseGuidString(ref reader));
                foundValue = true;
            }
            else
            {
                reader.Skip();
            }
        }

        throw new JsonException($"Incomplete JSON object when parsing {typeof(TId).Name}.");
    }

    private TId ParseGuidString(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException($"Expected GUID string when parsing {typeof(TId).Name}, got {reader.TokenType}.");
        }

        if (reader.TryGetGuid(out Guid guid))
        {
            return Create(guid);
        }

        string? str = reader.GetString();
        if (string.IsNullOrWhiteSpace(str))
        {
            return Create(Guid.Empty);
        }

        if (Guid.TryParse(str, out guid))
        {
            return Create(guid);
        }

        throw new JsonException($"Unable to parse '{str}' as {typeof(TId).Name}.");
    }
}
