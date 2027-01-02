using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Clinical;

/// <summary>Strongly-typed UUIDv7 identifier for a clinical visit (<c>bc-08</c>).</summary>
public readonly record struct VisitId(Guid Value) : IEntityId<VisitId>
{
    public static VisitId New() => new(Guid.CreateVersion7());

    public static VisitId New(DateTimeOffset timestamp) => new(Guid.CreateVersion7(timestamp));

    public static VisitId FromGuid(Guid value) => new(value);

    public static VisitId Empty => new(Guid.Empty);

    public bool IsEmpty => Value == Guid.Empty;

    public override string ToString() => Value.ToString();

    public string ToString(string? format, IFormatProvider? formatProvider) => Value.ToString(format, formatProvider);

    public int CompareTo(VisitId other) => Value.CompareTo(other.Value);

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        VisitId other => CompareTo(other),
        _ => throw new ArgumentException($"Object must be of type {nameof(VisitId)}", nameof(obj)),
    };

    public static VisitId Parse(string s) => Parse(s, null);

    public static VisitId Parse(string s, IFormatProvider? provider)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new VisitId(Guid.Parse(s, provider));
    }

    public static VisitId Parse(ReadOnlySpan<char> s, IFormatProvider? provider) =>
        new(Guid.Parse(s, provider));

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out VisitId result)
    {
        if (Guid.TryParse(s, provider, out var guid))
        {
            result = new VisitId(guid);
            return true;
        }

        result = Empty;
        return false;
    }

    public static bool TryParse([NotNullWhen(true)] string? s, out VisitId result) => TryParse(s, null, out result);

    public static bool TryParse(ReadOnlySpan<char> s, out VisitId result) => TryParse(s, null, out result);

    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out VisitId result)
    {
        if (Guid.TryParse(s, provider, out var guid))
        {
            result = new VisitId(guid);
            return true;
        }

        result = Empty;
        return false;
    }

    public static bool operator <(VisitId left, VisitId right) => left.CompareTo(right) < 0;

    public static bool operator <=(VisitId left, VisitId right) => left.CompareTo(right) <= 0;

    public static bool operator >(VisitId left, VisitId right) => left.CompareTo(right) > 0;

    public static bool operator >=(VisitId left, VisitId right) => left.CompareTo(right) >= 0;
}

/// <summary>Strongly-typed UUIDv7 identifier for a clinical encounter (<c>bc-08</c>).</summary>
public readonly record struct EncounterId(Guid Value) : IEntityId<EncounterId>
{
    public static EncounterId New() => new(Guid.CreateVersion7());

    public static EncounterId New(DateTimeOffset timestamp) => new(Guid.CreateVersion7(timestamp));

    public static EncounterId FromGuid(Guid value) => new(value);

    public static EncounterId Empty => new(Guid.Empty);

    public bool IsEmpty => Value == Guid.Empty;

    public override string ToString() => Value.ToString();

    public string ToString(string? format, IFormatProvider? formatProvider) => Value.ToString(format, formatProvider);

    public int CompareTo(EncounterId other) => Value.CompareTo(other.Value);

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        EncounterId other => CompareTo(other),
        _ => throw new ArgumentException($"Object must be of type {nameof(EncounterId)}", nameof(obj)),
    };

    public static EncounterId Parse(string s) => Parse(s, null);

    public static EncounterId Parse(string s, IFormatProvider? provider)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new EncounterId(Guid.Parse(s, provider));
    }

    public static EncounterId Parse(ReadOnlySpan<char> s, IFormatProvider? provider) =>
        new(Guid.Parse(s, provider));

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out EncounterId result)
    {
        if (Guid.TryParse(s, provider, out var guid))
        {
            result = new EncounterId(guid);
            return true;
        }

        result = Empty;
        return false;
    }

    public static bool TryParse([NotNullWhen(true)] string? s, out EncounterId result) => TryParse(s, null, out result);

    public static bool TryParse(ReadOnlySpan<char> s, out EncounterId result) => TryParse(s, null, out result);

    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out EncounterId result)
    {
        if (Guid.TryParse(s, provider, out var guid))
        {
            result = new EncounterId(guid);
            return true;
        }

        result = Empty;
        return false;
    }

    public static bool operator <(EncounterId left, EncounterId right) => left.CompareTo(right) < 0;

    public static bool operator <=(EncounterId left, EncounterId right) => left.CompareTo(right) <= 0;

    public static bool operator >(EncounterId left, EncounterId right) => left.CompareTo(right) > 0;

    public static bool operator >=(EncounterId left, EncounterId right) => left.CompareTo(right) >= 0;
}

/// <summary>Strongly-typed UUIDv7 identifier for an encounter provider participation (<c>WORK-FEAT-752</c>).</summary>
public readonly record struct ParticipationId(Guid Value)
{
    public static ParticipationId New() => new(Guid.CreateVersion7());

    public static ParticipationId New(DateTimeOffset timestamp) => new(Guid.CreateVersion7(timestamp));

    public static ParticipationId FromGuid(Guid value) => new(value);

    public static ParticipationId Empty => new(Guid.Empty);

    public bool IsEmpty => Value == Guid.Empty;

    public override string ToString() => Value.ToString();
}

/// <summary>Canonical operation capability names for <c>bc-08</c> Encounters and Visits.</summary>
public static class EncounterVisitCapabilities
{
    public const string RecordEncounter = "encounter.record";
    public const string ReadEncounter = "encounter.read";
    public const string EditEncounter = "encounter.edit";
    public const string VoidEncounter = "encounter.void";
    public const string RestoreEncounter = "encounter.restore";
    public const string EditVisit = "visit.edit";
    public const string ReadVisit = "visit.read";
}

/// <summary>Kernel domain errors raised by <c>bc-08</c> encounter and visit commands.</summary>
public static class EncounterVisitErrors
{
    public static readonly KernelError Unauthorized =
        new("K.Encounter.Unauthorized", 403, "Caller lacks the required operation grant or target-level authority.");

    public static readonly KernelError PatientRequired =
        new("K.Encounter.PatientRequired", 422, "An encounter requires a known patient.");

    public static readonly KernelError EncounterTypeRequired =
        new("K.Encounter.TypeRequired", 422, "An encounter requires a permitted encounter type.");

    public static readonly KernelError OccurredAtInFuture =
        new("K.Encounter.OccurredAtInFuture", 422, "Encounter occurrence time cannot be in the future.");

    public static readonly KernelError VisitNotFound =
        new("K.Visit.NotFound", 404, "The specified visit was not found.");

    public static readonly KernelError EncounterNotFound =
        new("K.Encounter.NotFound", 404, "The specified encounter was not found.");

    public static readonly KernelError VisitPatientMismatch =
        new("K.Encounter.VisitPatientMismatch", 422, "The encounter patient does not match the linked visit patient.");

    public static readonly KernelError VisitPeriodViolation =
        new("K.Encounter.VisitPeriodViolation", 422, "Encounter occurrence time falls outside the linked visit period.");

    public static readonly KernelError VisitPeriodExcludesEncounters =
        new("K.Visit.PeriodExcludesEncounters", 422, "Proposed visit period excludes one or more existing linked encounters.");

    public static readonly KernelError VisitPeriodInvalid =
        new("K.Visit.PeriodInvalid", 422, "Visit stop time cannot precede visit start time.");

    public static readonly KernelError WithdrawalReasonRequired =
        new("K.Encounter.WithdrawalReasonRequired", 422, "A nonblank reason is required to withdraw an encounter.");

    public static readonly KernelError AlreadyVoided =
        new("K.Encounter.AlreadyVoided", 409, "The encounter is already withdrawn.");

    public static readonly KernelError NotVoided =
        new("K.Encounter.NotVoided", 409, "Only a withdrawn encounter can be restored.");

    public static IReadOnlyList<KernelError> All { get; } =
    [
        Unauthorized,
        PatientRequired,
        EncounterTypeRequired,
        OccurredAtInFuture,
        VisitNotFound,
        EncounterNotFound,
        VisitPatientMismatch,
        VisitPeriodViolation,
        VisitPeriodExcludesEncounters,
        VisitPeriodInvalid,
        WithdrawalReasonRequired,
        AlreadyVoided,
        NotVoided,
    ];
}
