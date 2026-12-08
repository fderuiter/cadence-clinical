using System;
using System.Collections.Generic;

namespace Cadence.Products.Beacon.Security;

/// <summary>
/// Demographics normalization helpers for CDISC sex/gender mapping and exact fixed-divisor age calculation.
/// @req:PRD-SUB-001
/// </summary>
public sealed class DemographicsNormalizationService
{
    private const double DaysPerTropicalYear = 365.25;

    private static readonly IReadOnlyDictionary<string, string> GenderMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["M"] = "M",
            ["MALE"] = "M",
            ["BOY"] = "M",
            ["MAN"] = "M",
            ["F"] = "F",
            ["FEMALE"] = "F",
            ["GIRL"] = "F",
            ["WOMAN"] = "F",
            ["U"] = "U",
            ["UNKNOWN"] = "U",
            ["UNK"] = "U",
        };

#pragma warning disable S2325 // Preserves DI instance service contract for callers and qualification tests.
    public string NormalizeGender(string? raw, bool preserveCustom = false)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "U";
        }

        string trimmed = raw.Trim();
        if (GenderMap.TryGetValue(trimmed, out string? mapped))
        {
            return mapped;
        }

        return preserveCustom ? trimmed.ToUpperInvariant() : "U";
    }

    public double? CalculateAge(DateOnly? birthDate, DateOnly? observationDate)
    {
        if (birthDate is null || observationDate is null)
        {
            return null;
        }

        int days = observationDate.Value.DayNumber - birthDate.Value.DayNumber;
        return days / DaysPerTropicalYear;
    }
#pragma warning restore S2325
}
