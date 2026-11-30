using Cadence.Apps.Execution.Application.Abstractions;

namespace Cadence.Apps.Execution.Infrastructure.Security;

/// <summary>
/// Rule 7 demographics normalization (`01_spec.md` §3): gender/sex mapping and the fixed
/// `/365.25`-divisor age approximation as an intentional non-throwing seam.
/// @req:PRD-SUB-001
/// </summary>
public sealed class DemographicsNormalizationService : IDemographicsNormalizationService
{
    public string NormalizeGender(string? gender, bool preserveCustom = false)
    {
        if (string.IsNullOrWhiteSpace(gender))
        {
            return "U";
        }

        string normalized = gender.Trim().ToUpperInvariant();

        return normalized switch
        {
            "M" or "MALE" or "BOY" or "MAN" => "M",
            "F" or "FEMALE" or "GIRL" or "WOMAN" => "F",
            "U" or "UNKNOWN" or "UNK" => "U",
            _ => preserveCustom ? normalized : "U",
        };
    }

    public double? CalculateAge(DateOnly? birthDate, DateOnly? observationDate)
    {
        if (birthDate is null || observationDate is null)
        {
            return null;
        }

        return (observationDate.Value.DayNumber - birthDate.Value.DayNumber) / 365.25;
    }
}
