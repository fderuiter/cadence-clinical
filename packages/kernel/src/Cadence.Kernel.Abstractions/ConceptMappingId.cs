using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

using Cadence.Kernel.Serialization;

namespace Cadence.Kernel;

/// <summary>
/// Strongly-typed UUIDv7 identifier for a mapping from a Concept to a code in a pinned code-system version.
/// </summary>
[TypeConverter(typeof(EntityIdTypeConverter<ConceptMappingId>))]
[JsonConverter(typeof(EntityIdJsonConverter<ConceptMappingId>))]
public readonly record struct ConceptMappingId(Guid Value) : IEntityId<ConceptMappingId>
{
    public static ConceptMappingId New() => new(Guid.CreateVersion7());

    public static ConceptMappingId New(DateTimeOffset timestamp) => new(Guid.CreateVersion7(timestamp));

    public static ConceptMappingId FromGuid(Guid value) => new(value);

    public static ConceptMappingId Empty => new(Guid.Empty);

    public bool IsEmpty => Value == Guid.Empty;

    public static explicit operator Guid(ConceptMappingId id) => id.Value;

    public static explicit operator ConceptMappingId(Guid value) => new(value);

    public override string ToString() => Value.ToString();

    public string ToString(string? format, IFormatProvider? formatProvider) => Value.ToString(format, formatProvider);

    public int CompareTo(ConceptMappingId other) => Value.CompareTo(other.Value);

    public int CompareTo(object? obj) => EntityIdOperations.CompareTo(this, obj);

    public static bool operator <(ConceptMappingId left, ConceptMappingId right) => left.CompareTo(right) < 0;
    public static bool operator <=(ConceptMappingId left, ConceptMappingId right) => left.CompareTo(right) <= 0;
    public static bool operator >(ConceptMappingId left, ConceptMappingId right) => left.CompareTo(right) > 0;
    public static bool operator >=(ConceptMappingId left, ConceptMappingId right) => left.CompareTo(right) >= 0;

    public static ConceptMappingId Parse(string s) => EntityIdOperations.Parse<ConceptMappingId>(s);

    public static ConceptMappingId Parse(string s, IFormatProvider? provider) => EntityIdOperations.Parse<ConceptMappingId>(s, provider);

    public static ConceptMappingId Parse(ReadOnlySpan<char> s) => EntityIdOperations.Parse<ConceptMappingId>(s);

    public static ConceptMappingId Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => EntityIdOperations.Parse<ConceptMappingId>(s, provider);

    public static bool TryParse([NotNullWhen(true)] string? s, out ConceptMappingId result) => EntityIdOperations.TryParse(s, null, out result);

    public static bool TryParse(ReadOnlySpan<char> s, out ConceptMappingId result) => EntityIdOperations.TryParse(s, null, out result);

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ConceptMappingId result) =>
        EntityIdOperations.TryParse(s, provider, out result);

    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out ConceptMappingId result) =>
        EntityIdOperations.TryParse(s, provider, out result);
}

/// <summary>Compatibility <see cref="TypeConverter"/> forwarding to <see cref="EntityIdTypeConverter{TId}"/> for <see cref="ConceptMappingId"/>.</summary>
public sealed class ConceptMappingIdTypeConverter : EntityIdTypeConverter<ConceptMappingId>;

/// <summary>Compatibility JSON converter forwarding to <see cref="EntityIdJsonConverter{TId}"/> for <see cref="ConceptMappingId"/>.</summary>
public sealed class ConceptMappingIdJsonConverter : EntityIdJsonConverter<ConceptMappingId>;
