using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

using Cadence.Kernel.Serialization;

namespace Cadence.Kernel;

/// <summary>
/// Strongly-typed UUIDv7 identifier for a QualificationRequirement: a rule that exercising a capability within a scope
/// needs a current qualification of a given code (spec §9.3, K-AUTH-5).
/// </summary>
[TypeConverter(typeof(EntityIdTypeConverter<QualificationRequirementId>))]
[JsonConverter(typeof(EntityIdJsonConverter<QualificationRequirementId>))]
public readonly record struct QualificationRequirementId(Guid Value) : IEntityId<QualificationRequirementId>
{
    public static QualificationRequirementId New() => new(Guid.CreateVersion7());

    public static QualificationRequirementId New(DateTimeOffset timestamp) => new(Guid.CreateVersion7(timestamp));

    public static QualificationRequirementId FromGuid(Guid value) => new(value);

    public static QualificationRequirementId Empty => new(Guid.Empty);

    public bool IsEmpty => Value == Guid.Empty;

    public static explicit operator Guid(QualificationRequirementId id) => id.Value;

    public static explicit operator QualificationRequirementId(Guid value) => new(value);

    public override string ToString() => Value.ToString();

    public string ToString(string? format, IFormatProvider? formatProvider) => Value.ToString(format, formatProvider);

    public int CompareTo(QualificationRequirementId other) => Value.CompareTo(other.Value);

    public int CompareTo(object? obj) => EntityIdOperations.CompareTo(this, obj);

    public static bool operator <(QualificationRequirementId left, QualificationRequirementId right) => left.CompareTo(right) < 0;
    public static bool operator <=(QualificationRequirementId left, QualificationRequirementId right) => left.CompareTo(right) <= 0;
    public static bool operator >(QualificationRequirementId left, QualificationRequirementId right) => left.CompareTo(right) > 0;
    public static bool operator >=(QualificationRequirementId left, QualificationRequirementId right) => left.CompareTo(right) >= 0;

    public static QualificationRequirementId Parse(string s) => EntityIdOperations.Parse<QualificationRequirementId>(s);

    public static QualificationRequirementId Parse(string s, IFormatProvider? provider) => EntityIdOperations.Parse<QualificationRequirementId>(s, provider);

    public static QualificationRequirementId Parse(ReadOnlySpan<char> s) => EntityIdOperations.Parse<QualificationRequirementId>(s);

    public static QualificationRequirementId Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => EntityIdOperations.Parse<QualificationRequirementId>(s, provider);

    public static bool TryParse([NotNullWhen(true)] string? s, out QualificationRequirementId result) => EntityIdOperations.TryParse(s, null, out result);

    public static bool TryParse(ReadOnlySpan<char> s, out QualificationRequirementId result) => EntityIdOperations.TryParse(s, null, out result);

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out QualificationRequirementId result) =>
        EntityIdOperations.TryParse(s, provider, out result);

    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out QualificationRequirementId result) =>
        EntityIdOperations.TryParse(s, provider, out result);
}

/// <summary>Compatibility <see cref="TypeConverter"/> forwarding to <see cref="EntityIdTypeConverter{TId}"/> for <see cref="QualificationRequirementId"/>.</summary>
public sealed class QualificationRequirementIdTypeConverter : EntityIdTypeConverter<QualificationRequirementId>;

/// <summary>Compatibility JSON converter forwarding to <see cref="EntityIdJsonConverter{TId}"/> for <see cref="QualificationRequirementId"/>.</summary>
public sealed class QualificationRequirementIdJsonConverter : EntityIdJsonConverter<QualificationRequirementId>;
