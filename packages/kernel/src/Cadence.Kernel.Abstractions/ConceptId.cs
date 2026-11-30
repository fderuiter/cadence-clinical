using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

using Cadence.Kernel.Serialization;

namespace Cadence.Kernel;

/// <summary>
/// Strongly-typed UUIDv7 identifier for a Concept in the Concept Registry, the kernel's key of clinical meaning (spec §6.1).
/// </summary>
[TypeConverter(typeof(EntityIdTypeConverter<ConceptId>))]
[JsonConverter(typeof(EntityIdJsonConverter<ConceptId>))]
public readonly record struct ConceptId(Guid Value) : IEntityId<ConceptId>
{
    public static ConceptId New() => new(Guid.CreateVersion7());

    public static ConceptId New(DateTimeOffset timestamp) => new(Guid.CreateVersion7(timestamp));

    public static ConceptId FromGuid(Guid value) => new(value);

    public static ConceptId Empty => new(Guid.Empty);

    public bool IsEmpty => Value == Guid.Empty;

    public static explicit operator Guid(ConceptId id) => id.Value;

    public static explicit operator ConceptId(Guid value) => new(value);

    public override string ToString() => Value.ToString();

    public string ToString(string? format, IFormatProvider? formatProvider) => Value.ToString(format, formatProvider);

    public int CompareTo(ConceptId other) => Value.CompareTo(other.Value);

    public int CompareTo(object? obj) => EntityIdOperations.CompareTo(this, obj);

    public static bool operator <(ConceptId left, ConceptId right) => left.CompareTo(right) < 0;
    public static bool operator <=(ConceptId left, ConceptId right) => left.CompareTo(right) <= 0;
    public static bool operator >(ConceptId left, ConceptId right) => left.CompareTo(right) > 0;
    public static bool operator >=(ConceptId left, ConceptId right) => left.CompareTo(right) >= 0;

    public static ConceptId Parse(string s) => EntityIdOperations.Parse<ConceptId>(s);

    public static ConceptId Parse(string s, IFormatProvider? provider) => EntityIdOperations.Parse<ConceptId>(s, provider);

    public static ConceptId Parse(ReadOnlySpan<char> s) => EntityIdOperations.Parse<ConceptId>(s);

    public static ConceptId Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => EntityIdOperations.Parse<ConceptId>(s, provider);

    public static bool TryParse([NotNullWhen(true)] string? s, out ConceptId result) => EntityIdOperations.TryParse(s, null, out result);

    public static bool TryParse(ReadOnlySpan<char> s, out ConceptId result) => EntityIdOperations.TryParse(s, null, out result);

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ConceptId result) =>
        EntityIdOperations.TryParse(s, provider, out result);

    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out ConceptId result) =>
        EntityIdOperations.TryParse(s, provider, out result);
}

/// <summary>Compatibility <see cref="TypeConverter"/> forwarding to <see cref="EntityIdTypeConverter{TId}"/> for <see cref="ConceptId"/>.</summary>
public sealed class ConceptIdTypeConverter : EntityIdTypeConverter<ConceptId>;

/// <summary>Compatibility JSON converter forwarding to <see cref="EntityIdJsonConverter{TId}"/> for <see cref="ConceptId"/>.</summary>
public sealed class ConceptIdJsonConverter : EntityIdJsonConverter<ConceptId>;
