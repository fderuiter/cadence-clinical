using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

using Cadence.Kernel.Serialization;

namespace Cadence.Kernel;

/// <summary>
/// Strongly-typed UUIDv7 identifier for one version of a work-queue definition: which items are due for whoever holds a
/// capability (spec §9.3, Canvas D10, ADR-2486).
/// </summary>
[TypeConverter(typeof(EntityIdTypeConverter<WorkQueueDefinitionId>))]
[JsonConverter(typeof(EntityIdJsonConverter<WorkQueueDefinitionId>))]
public readonly record struct WorkQueueDefinitionId(Guid Value) : IEntityId<WorkQueueDefinitionId>
{
    public static WorkQueueDefinitionId New() => new(Guid.CreateVersion7());

    public static WorkQueueDefinitionId New(DateTimeOffset timestamp) => new(Guid.CreateVersion7(timestamp));

    public static WorkQueueDefinitionId FromGuid(Guid value) => new(value);

    public static WorkQueueDefinitionId Empty => new(Guid.Empty);

    public bool IsEmpty => Value == Guid.Empty;

    public static explicit operator Guid(WorkQueueDefinitionId id) => id.Value;

    public static explicit operator WorkQueueDefinitionId(Guid value) => new(value);

    public override string ToString() => Value.ToString();

    public string ToString(string? format, IFormatProvider? formatProvider) => Value.ToString(format, formatProvider);

    public int CompareTo(WorkQueueDefinitionId other) => Value.CompareTo(other.Value);

    public int CompareTo(object? obj) => EntityIdOperations.CompareTo(this, obj);

    public static bool operator <(WorkQueueDefinitionId left, WorkQueueDefinitionId right) => left.CompareTo(right) < 0;
    public static bool operator <=(WorkQueueDefinitionId left, WorkQueueDefinitionId right) => left.CompareTo(right) <= 0;
    public static bool operator >(WorkQueueDefinitionId left, WorkQueueDefinitionId right) => left.CompareTo(right) > 0;
    public static bool operator >=(WorkQueueDefinitionId left, WorkQueueDefinitionId right) => left.CompareTo(right) >= 0;

    public static WorkQueueDefinitionId Parse(string s) => EntityIdOperations.Parse<WorkQueueDefinitionId>(s);

    public static WorkQueueDefinitionId Parse(string s, IFormatProvider? provider) => EntityIdOperations.Parse<WorkQueueDefinitionId>(s, provider);

    public static WorkQueueDefinitionId Parse(ReadOnlySpan<char> s) => EntityIdOperations.Parse<WorkQueueDefinitionId>(s);

    public static WorkQueueDefinitionId Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => EntityIdOperations.Parse<WorkQueueDefinitionId>(s, provider);

    public static bool TryParse([NotNullWhen(true)] string? s, out WorkQueueDefinitionId result) => EntityIdOperations.TryParse(s, null, out result);

    public static bool TryParse(ReadOnlySpan<char> s, out WorkQueueDefinitionId result) => EntityIdOperations.TryParse(s, null, out result);

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out WorkQueueDefinitionId result) =>
        EntityIdOperations.TryParse(s, provider, out result);

    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out WorkQueueDefinitionId result) =>
        EntityIdOperations.TryParse(s, provider, out result);
}

/// <summary>Compatibility <see cref="TypeConverter"/> forwarding to <see cref="EntityIdTypeConverter{TId}"/> for <see cref="WorkQueueDefinitionId"/>.</summary>
public sealed class WorkQueueDefinitionIdTypeConverter : EntityIdTypeConverter<WorkQueueDefinitionId>;

/// <summary>Compatibility JSON converter forwarding to <see cref="EntityIdJsonConverter{TId}"/> for <see cref="WorkQueueDefinitionId"/>.</summary>
public sealed class WorkQueueDefinitionIdJsonConverter : EntityIdJsonConverter<WorkQueueDefinitionId>;
