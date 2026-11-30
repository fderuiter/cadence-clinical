namespace Cadence.Apps.Execution.Application.Abstractions;

/// <summary>
/// Rule 7 demographics derivation/normalization seam (`01_spec.md` §3, Rule 7): gender/sex mapping
/// and the fixed `/365.25`-divisor age approximation. Every method returns a safe default on
/// missing input and never throws. It exists to support generic reference-range/eligibility
/// matching, never the demographics write path.
/// @req:PRD-SUB-001
/// </summary>
public interface IDemographicsNormalizationService
{
    /// <summary>
    /// Normalizes a raw gender/sex string into a CDISC SEX code ("M"/"F"/"U"). When
    /// <paramref name="preserveCustom"/> is <see langword="true"/>, an unmapped, non-empty input is
    /// returned trimmed and upper-cased instead of collapsing to "U". Never throws.
    /// </summary>
    string NormalizeGender(string? gender, bool preserveCustom = false);

    /// <summary>
    /// Computes the decimal age between <paramref name="birthDate"/> and
    /// <paramref name="observationDate"/> as <c>(observationDate.DayNumber - birthDate.DayNumber) /
    /// 365.25</c> — a fixed average-year-length approximation, not calendar-accurate year math.
    /// Returns <see langword="null"/> when either date is absent. Never throws.
    /// </summary>
    double? CalculateAge(DateOnly? birthDate, DateOnly? observationDate);
}
