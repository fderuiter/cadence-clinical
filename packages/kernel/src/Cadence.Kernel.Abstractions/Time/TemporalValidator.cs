using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

using Cadence.Kernel.Evidence;

namespace Cadence.Kernel.Time;

/// <summary>
/// Precision-preserving parse result for an ISO 8601 / FHIR temporal literal (<c>CORE-NFR-713</c>, <c>PLAT-NFR-708</c>).
/// Date-only values (<see cref="DateTimePrecision.Year"/>, <see cref="DateTimePrecision.Month"/>,
/// <see cref="DateTimePrecision.Day"/>) and floating wall-clock values never fabricate a UTC instant.
/// </summary>
/// <param name="RawText">Original ISO 8601 text.</param>
/// <param name="Precision">Known temporal precision.</param>
/// <param name="UtcInstant">Canonical UTC instant when an explicit UTC offset (or unambiguous offset-qualified time) was present; otherwise null.</param>
/// <param name="SourceOffsetMinutes">Original UTC offset in minutes when an explicit offset was present; otherwise null.</param>
/// <param name="TimeZoneId">Validated IANA timezone identifier when supplied; otherwise null.</param>
/// <param name="HasExplicitOffset">True when the input carried <c>Z</c> or a numeric <c>±HH:MM</c> offset.</param>
public sealed record ParsedTemporalValue(
    string RawText,
    DateTimePrecision Precision,
    DateTimeOffset? UtcInstant,
    short? SourceOffsetMinutes,
    string? TimeZoneId,
    bool HasExplicitOffset);

/// <summary>
/// Centralized validator for IANA timezones, UTC offset bounds, DST spring-forward gaps, DST fall-back repeated times
/// (folds), historic IANA offsets, and precision-preserving ISO 8601 / FHIR temporal parsing (<c>CORE-NFR-713</c>,
/// <c>PLAT-NFR-708</c>).
/// </summary>
public static partial class TemporalValidator
{
    /// <summary>Minimum allowed UTC offset in minutes (<c>-14:00</c>).</summary>
    public const short MinOffsetMinutes = -840;

    /// <summary>Maximum allowed UTC offset in minutes (<c>+14:00</c>).</summary>
    public const short MaxOffsetMinutes = 840;

    /// <summary>Maximum persisted length for an IANA timezone identifier.</summary>
    public const int MaxTimeZoneIdLength = 64;

    /// <summary>Returns true when <paramref name="offsetMinutes"/> is within <c>[-840, +840]</c>.</summary>
    public static bool IsValidOffsetMinutes(int offsetMinutes) =>
        offsetMinutes is >= MinOffsetMinutes and <= MaxOffsetMinutes;

    /// <summary>
    /// Validates and resolves an IANA timezone identifier via <see cref="TimeZoneInfo.TryFindSystemTimeZoneById"/>.
    /// Rejects blank, overlong, unrecognized, and non-IANA identifiers.
    /// </summary>
    public static bool TryResolveTimeZone(string? timeZoneId, out TimeZoneInfo? timeZone, out string? error)
    {
        timeZone = null;
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            error = "IANA time zone identifier is required.";
            return false;
        }

        var trimmed = timeZoneId.Trim();
        if (trimmed.Length > MaxTimeZoneIdLength)
        {
            error = $"IANA time zone identifier '{trimmed}' exceeds maximum length of {MaxTimeZoneIdLength} characters.";
            return false;
        }

        if (!TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out var resolved)
            || (!resolved.HasIanaId && !string.Equals(trimmed, "UTC", StringComparison.Ordinal)))
        {
            error = $"Time zone '{trimmed}' is not a recognized IANA time zone identifier.";
            return false;
        }

        timeZone = resolved;
        error = null;
        return true;
    }

    /// <summary>
    /// Validates an optional IANA timezone identifier, returning <c>null</c> when <paramref name="timeZoneId"/> is null
    /// or valid, and an actionable error message otherwise.
    /// </summary>
    public static string? ValidateOptionalTimeZone(string? timeZoneId)
    {
        if (timeZoneId is null)
        {
            return null;
        }

        return TryResolveTimeZone(timeZoneId, out _, out var error) ? null : error;
    }

    /// <summary>
    /// Validates a <see cref="DateTimeOffset"/> instant against UTC offset bounds and an optional IANA timezone
    /// (verifying historic and DST offsets at that exact instant).
    /// </summary>
    public static string? ValidateInstantWithZone(DateTimeOffset instant, string? timeZoneId = null)
    {
        if (instant.Offset.Ticks % TimeSpan.TicksPerMinute != 0)
        {
            return $"UTC offset '{instant.Offset}' must be expressed in whole minutes.";
        }

        var offsetMinutes = (int)(instant.Offset.Ticks / TimeSpan.TicksPerMinute);
        if (!IsValidOffsetMinutes(offsetMinutes))
        {
            return $"UTC offset minutes {offsetMinutes} must be between {MinOffsetMinutes} and {MaxOffsetMinutes}.";
        }

        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return null;
        }

        if (!TryResolveTimeZone(timeZoneId, out var tz, out var tzError) || tz is null)
        {
            return tzError;
        }

        var expectedOffset = tz.GetUtcOffset(instant);
        if (expectedOffset != instant.Offset)
        {
            return $"UTC offset {FormatOffset(instant.Offset)} does not match IANA time zone '{tz.Id}' (expected {FormatOffset(expectedOffset)}) at {instant.ToUniversalTime():O}.";
        }

        return null;
    }

    /// <summary>
    /// Validates a local wall-clock date/time against an optional explicit UTC offset and IANA timezone:
    /// rejects nonexistent spring-forward DST gap times (<see cref="TimeZoneInfo.IsInvalidTime"/>), requires an explicit
    /// disambiguating offset for fall-back DST fold times (<see cref="TimeZoneInfo.IsAmbiguousTime(DateTime)"/>), and verifies
    /// historic IANA offset agreement.
    /// </summary>
    public static string? ValidateLocalDateTime(DateTime localDateTime, TimeSpan? explicitOffset, string? timeZoneId)
    {
        if (explicitOffset is { } offset)
        {
            if (offset.Ticks % TimeSpan.TicksPerMinute != 0)
            {
                return $"UTC offset '{offset}' must be expressed in whole minutes.";
            }

            var offsetMinutes = (int)(offset.Ticks / TimeSpan.TicksPerMinute);
            if (!IsValidOffsetMinutes(offsetMinutes))
            {
                return $"UTC offset minutes {offsetMinutes} must be between {MinOffsetMinutes} and {MaxOffsetMinutes}.";
            }
        }

        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return null;
        }

        if (!TryResolveTimeZone(timeZoneId, out var tz, out var tzError) || tz is null)
        {
            return tzError;
        }

        var unspecified = DateTime.SpecifyKind(localDateTime, DateTimeKind.Unspecified);

        if (tz.IsInvalidTime(unspecified))
        {
            return $"Local time '{unspecified:yyyy-MM-ddTHH:mm:ss}' does not exist in IANA time zone '{tz.Id}' because it falls inside a daylight-saving spring-forward gap.";
        }

        if (tz.IsAmbiguousTime(unspecified))
        {
            var validOffsets = tz.GetAmbiguousTimeOffsets(unspecified);
            if (explicitOffset is null)
            {
                var choices = string.Join(" or ", validOffsets.Select(FormatOffset));
                return $"Local time '{unspecified:yyyy-MM-ddTHH:mm:ss}' is ambiguous in IANA time zone '{tz.Id}' (daylight-saving fall-back fold); specify an explicit UTC offset ({choices}).";
            }

            if (!validOffsets.Contains(explicitOffset.Value))
            {
                var choices = string.Join(" or ", validOffsets.Select(FormatOffset));
                return $"UTC offset {FormatOffset(explicitOffset.Value)} is not valid for ambiguous local time '{unspecified:yyyy-MM-ddTHH:mm:ss}' in IANA time zone '{tz.Id}' (expected {choices}).";
            }

            return null;
        }

        if (explicitOffset is { } provided)
        {
            var expectedOffset = tz.GetUtcOffset(unspecified);
            if (expectedOffset != provided)
            {
                return $"UTC offset {FormatOffset(provided)} does not match IANA time zone '{tz.Id}' (expected {FormatOffset(expectedOffset)}) for local time '{unspecified:yyyy-MM-ddTHH:mm:ss}'.";
            }
        }

        return null;
    }

    /// <summary>
    /// Parses an ISO 8601 / FHIR temporal string at its exact known precision without coercing date-only or floating
    /// wall-clock values to UTC, and validates DST gaps, folds, and historic offsets when <paramref name="timeZoneId"/>
    /// is supplied.
    /// </summary>
    public static bool TryParseIsoDateTime(
        string? raw,
        string? timeZoneId,
        bool allowFractionalSeconds,
        out ParsedTemporalValue? parsed,
        out string? error)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Temporal value is required.";
            return false;
        }

        var normalizedZone = string.IsNullOrWhiteSpace(timeZoneId) ? null : timeZoneId.Trim();
        if (normalizedZone is not null && !TryResolveTimeZone(normalizedZone, out _, out var tzError))
        {
            error = tzError;
            return false;
        }

        var pattern = allowFractionalSeconds ? IsoWithFractionalPattern() : IsoStrictPattern();
        var match = pattern.Match(raw);
        if (!match.Success)
        {
            error = $"\"{raw}\" is not an ISO 8601 date or time: use YYYY, YYYY-MM, YYYY-MM-DD, YYYY-MM-DDThh:mm or YYYY-MM-DDThh:mm:ss, optionally with Z or an offset.";
            return false;
        }

        var year = int.Parse(match.Groups["year"].Value, CultureInfo.InvariantCulture);
        if (year < 1)
        {
            error = $"\"{raw}\" has an invalid year.";
            return false;
        }

        if (!match.Groups["month"].Success)
        {
            parsed = new ParsedTemporalValue(raw, DateTimePrecision.Year, null, null, normalizedZone, false);
            error = null;
            return true;
        }

        var month = int.Parse(match.Groups["month"].Value, CultureInfo.InvariantCulture);
        if (month is < 1 or > 12)
        {
            error = $"\"{raw}\" has an invalid month.";
            return false;
        }

        if (!match.Groups["day"].Success)
        {
            parsed = new ParsedTemporalValue(raw, DateTimePrecision.Month, null, null, normalizedZone, false);
            error = null;
            return true;
        }

        var day = int.Parse(match.Groups["day"].Value, CultureInfo.InvariantCulture);
        if (day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            error = $"\"{raw}\" has an invalid calendar day.";
            return false;
        }

        if (!match.Groups["hour"].Success)
        {
            parsed = new ParsedTemporalValue(raw, DateTimePrecision.Day, null, null, normalizedZone, false);
            error = null;
            return true;
        }

        var hour = int.Parse(match.Groups["hour"].Value, CultureInfo.InvariantCulture);
        var minute = int.Parse(match.Groups["minute"].Value, CultureInfo.InvariantCulture);
        var hasSecond = match.Groups["second"].Success;
        var second = hasSecond ? int.Parse(match.Groups["second"].Value, CultureInfo.InvariantCulture) : 0;

        if (hour > 23 || minute > 59 || second > 59)
        {
            error = $"\"{raw}\" has an invalid time component.";
            return false;
        }

        var fractionTicks = 0L;
        if (allowFractionalSeconds && match.Groups["fraction"].Success)
        {
            var frac = match.Groups["fraction"].Value;
            var padded = frac.Length >= 7 ? frac[..7] : frac.PadRight(7, '0');
            fractionTicks = long.Parse(padded, CultureInfo.InvariantCulture);
        }

        TimeSpan? explicitOffset = null;
        var hasExplicitOffset = false;
        if (match.Groups["zulu"].Success)
        {
            explicitOffset = TimeSpan.Zero;
            hasExplicitOffset = true;
        }
        else if (match.Groups["offsetSign"].Success)
        {
            var offsetHour = int.Parse(match.Groups["offsetHour"].Value, CultureInfo.InvariantCulture);
            var offsetMinute = int.Parse(match.Groups["offsetMinute"].Value, CultureInfo.InvariantCulture);
            if (offsetHour > 14 || offsetMinute > 59)
            {
                error = $"\"{raw}\" has an out-of-range UTC offset.";
                return false;
            }

            var totalMinutes = (offsetHour * 60) + offsetMinute;
            if (match.Groups["offsetSign"].Value == "-")
            {
                totalMinutes = -totalMinutes;
            }

            if (!IsValidOffsetMinutes(totalMinutes))
            {
                error = $"\"{raw}\" has a UTC offset outside [-14:00, +14:00].";
                return false;
            }

            explicitOffset = TimeSpan.FromMinutes(totalMinutes);
            hasExplicitOffset = true;
        }

        var localDateTime = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified).AddTicks(fractionTicks);
        var dstError = ValidateLocalDateTime(localDateTime, explicitOffset, normalizedZone);
        if (dstError is not null)
        {
            error = dstError;
            return false;
        }

        DateTimeOffset? utcInstant = null;
        short? offsetMinutes = null;
        if (explicitOffset is { } off)
        {
            offsetMinutes = checked((short)(off.Ticks / TimeSpan.TicksPerMinute));
            utcInstant = KernelTimestamps.ToStoredPrecision(new DateTimeOffset(localDateTime, off));
        }

        var precision = hasSecond ? DateTimePrecision.Second : DateTimePrecision.Minute;
        parsed = new ParsedTemporalValue(raw, precision, utcInstant, offsetMinutes, normalizedZone, hasExplicitOffset);
        error = null;
        return true;
    }

    private static string FormatOffset(TimeSpan offset)
    {
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        return string.Create(CultureInfo.InvariantCulture, $"{sign}{abs.Hours:D2}:{abs.Minutes:D2}");
    }

    [GeneratedRegex(
        @"^(?<year>\d{4})(?:-(?<month>\d{2})(?:-(?<day>\d{2})(?:T(?<hour>\d{2}):(?<minute>\d{2})(?::(?<second>\d{2}))?(?:(?<zulu>Z)|(?<offsetSign>[+-])(?<offsetHour>\d{2}):(?<offsetMinute>\d{2}))?)?)?)?$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex IsoStrictPattern();

    [GeneratedRegex(
        @"^(?<year>\d{4})(?:-(?<month>\d{2})(?:-(?<day>\d{2})(?:T(?<hour>\d{2}):(?<minute>\d{2})(?::(?<second>\d{2})(?:\.(?<fraction>\d{1,9}))?)?(?:(?<zulu>Z)|(?<offsetSign>[+-])(?<offsetHour>\d{2}):(?<offsetMinute>\d{2}))?)?)?)?$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex IsoWithFractionalPattern();
}
