using System;
using System.Globalization;

namespace Cadence.Kernel.Time;

/// <summary>
/// A strongly typed clinical instant preserving the canonical UTC instant (at microsecond precision matching PostgreSQL
/// <c>timestamptz</c> and ADR-2449), the original source UTC offset in minutes (bounded to <c>[-840, +840]</c>), and an
/// optional validated IANA timezone identifier (<c>CORE-NFR-713</c>, <c>PLAT-NFR-708</c>).
/// </summary>
public sealed record ClinicalInstant
{
    private ClinicalInstant(DateTimeOffset utcInstant, short sourceOffsetMinutes, string? timeZoneId)
    {
        UtcInstant = utcInstant;
        SourceOffsetMinutes = sourceOffsetMinutes;
        TimeZoneId = timeZoneId;
    }

    /// <summary>Canonical UTC instant truncated to whole microseconds via <see cref="KernelTimestamps.ToStoredPrecision"/>.</summary>
    public DateTimeOffset UtcInstant { get; }

    /// <summary>Original source UTC offset in whole minutes, bounded to <c>[-840, +840]</c> (<c>-14:00</c> to <c>+14:00</c>).</summary>
    public short SourceOffsetMinutes { get; }

    /// <summary>Optional validated IANA timezone identifier (for example <c>America/New_York</c>).</summary>
    public string? TimeZoneId { get; }

    /// <summary>
    /// Creates a <see cref="ClinicalInstant"/> from a <see cref="DateTimeOffset"/> and optional IANA timezone identifier.
    /// Validates offset bounds and, when <paramref name="timeZoneId"/> is supplied, verifies that the offset matches the
    /// IANA zone at that instant (including historic offsets and DST transitions).
    /// </summary>
    public static ClinicalInstant From(DateTimeOffset instant, string? timeZoneId = null)
    {
        if (!TryCreate(instant, timeZoneId, out var clinicalInstant, out var error) || clinicalInstant is null)
        {
            throw new ArgumentException(error ?? "Invalid clinical instant.", nameof(instant));
        }

        return clinicalInstant;
    }

    /// <summary>
    /// Attempts to construct a <see cref="ClinicalInstant"/>, returning <c>false</c> and a descriptive error when the
    /// offset is out of bounds or inconsistent with <paramref name="timeZoneId"/>.
    /// </summary>
    public static bool TryCreate(
        DateTimeOffset instant,
        string? timeZoneId,
        out ClinicalInstant? clinicalInstant,
        out string? error)
    {
        var normalizedZone = string.IsNullOrWhiteSpace(timeZoneId) ? null : timeZoneId.Trim();
        error = TemporalValidator.ValidateInstantWithZone(instant, normalizedZone);
        if (error is not null)
        {
            clinicalInstant = null;
            return false;
        }

        var offsetMinutes = checked((short)(instant.Offset.Ticks / TimeSpan.TicksPerMinute));
        var utc = KernelTimestamps.ToStoredPrecision(instant);
        clinicalInstant = new ClinicalInstant(utc, offsetMinutes, normalizedZone);
        return true;
    }

    /// <summary>
    /// Reconstructs a <see cref="ClinicalInstant"/> from persisted canonical UTC <c>timestamptz</c> and nullable companion
    /// offset and IANA timezone columns.
    /// </summary>
    public static ClinicalInstant FromStored(DateTimeOffset utcInstant, short? sourceOffsetMinutes, string? timeZoneId = null)
    {
        var offset = sourceOffsetMinutes ?? (short)(utcInstant.Offset.Ticks / TimeSpan.TicksPerMinute);
        if (!TemporalValidator.IsValidOffsetMinutes(offset))
        {
            throw new ArgumentOutOfRangeException(
                nameof(sourceOffsetMinutes),
                offset,
                $"Source offset minutes must be between {TemporalValidator.MinOffsetMinutes} and {TemporalValidator.MaxOffsetMinutes}.");
        }

        var normalizedZone = string.IsNullOrWhiteSpace(timeZoneId) ? null : timeZoneId.Trim();
        return new ClinicalInstant(KernelTimestamps.ToStoredPrecision(utcInstant), offset, normalizedZone);
    }

    /// <summary>Returns the instant expressed at its preserved <see cref="SourceOffsetMinutes"/>.</summary>
    public DateTimeOffset ToSourceDateTimeOffset() =>
        UtcInstant.ToOffset(TimeSpan.FromMinutes(SourceOffsetMinutes));

    /// <summary>Formats the instant as an ISO 8601 round-trip string carrying the preserved source UTC offset.</summary>
    public string FormatWithSourceOffset() =>
        ToSourceDateTimeOffset().ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Formats any <see cref="DateTimeOffset"/> using an optional preserved source offset in minutes.</summary>
    public static string FormatInstantWithOffset(DateTimeOffset instant, short? sourceOffsetMinutes)
    {
        var utc = instant.ToUniversalTime();
        if (sourceOffsetMinutes is { } minutes && TemporalValidator.IsValidOffsetMinutes(minutes))
        {
            return utc.ToOffset(TimeSpan.FromMinutes(minutes)).ToString("O", CultureInfo.InvariantCulture);
        }

        return utc.ToString("O", CultureInfo.InvariantCulture);
    }
}
