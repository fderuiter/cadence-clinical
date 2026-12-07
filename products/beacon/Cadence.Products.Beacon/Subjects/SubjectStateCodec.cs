using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Cadence.Products.Beacon.Subjects;

/// <summary>
/// Bijective string &lt;-&gt; <see cref="SubjectState"/> codec preserving SCREAMING_SNAKE_CASE wire codes.
/// @req:PRD-SUB-001
/// </summary>
public static class SubjectStateCodec
{
    private static readonly Dictionary<string, SubjectState> ByCode = new(StringComparer.Ordinal)
    {
        ["SCREENING"] = SubjectState.Screening,
        ["SCREEN_FAILED"] = SubjectState.ScreenFailed,
        ["ENROLLED"] = SubjectState.Enrolled,
        ["RANDOMIZED"] = SubjectState.Randomized,
        ["ACTIVE"] = SubjectState.Active,
        ["UNBLINDED"] = SubjectState.Unblinded,
        ["COMPLETED"] = SubjectState.Completed,
        ["WITHDRAWN"] = SubjectState.Withdrawn,
        ["RECONSENT_REQUIRED"] = SubjectState.ReconsentRequired,
    };

    private static readonly Dictionary<SubjectState, string> ByState = new()
    {
        [SubjectState.Screening] = "SCREENING",
        [SubjectState.ScreenFailed] = "SCREEN_FAILED",
        [SubjectState.Enrolled] = "ENROLLED",
        [SubjectState.Randomized] = "RANDOMIZED",
        [SubjectState.Active] = "ACTIVE",
        [SubjectState.Unblinded] = "UNBLINDED",
        [SubjectState.Completed] = "COMPLETED",
        [SubjectState.Withdrawn] = "WITHDRAWN",
        [SubjectState.ReconsentRequired] = "RECONSENT_REQUIRED",
    };

    /// <summary>Converts a <see cref="SubjectState"/> to its canonical SCREAMING_SNAKE_CASE wire code.</summary>
    public static string ToCode(SubjectState state) => ByState[state];

    /// <summary>Attempts to parse a wire state code (case-insensitive, trimmed) into <see cref="SubjectState"/>.</summary>
    public static bool TryParse([NotNullWhen(true)] string? raw, out SubjectState state)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            state = default;
            return false;
        }

        string normalized = raw.Trim().ToUpperInvariant();
        return ByCode.TryGetValue(normalized, out state);
    }
}
