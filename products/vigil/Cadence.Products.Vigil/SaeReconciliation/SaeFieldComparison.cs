using System;
using System.Collections.Generic;
using System.Globalization;

using Cadence.Products.Folio.Contracts;
using Cadence.Products.Vigil.Contracts;

namespace Cadence.Products.Vigil.SaeReconciliation;

/// <summary>Compares SAE values from the public Folio form projection to the corresponding safety case.</summary>
public static class SaeFieldComparison
{
    /// <summary>Identity and revision of the SAE comparison algorithm recorded with its evidence.</summary>
    public const string Version = "sae-field-compare/v1";

    /// <summary>Returns only field identifiers for differences, leaving source values with their owning records.</summary>
    public static IReadOnlyList<SaeDiscrepancy> Compare(FolioFormSummary form, SafetyCaseSummary safetyCase)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(safetyCase);

        var discrepancies = new List<SaeDiscrepancy>();
        if (!form.Observations.TryGetValue("AE_TERM", out string? term)
            || !string.Equals(term?.Trim(), safetyCase.ReportedTerm, StringComparison.OrdinalIgnoreCase))
        {
            discrepancies.Add(new SaeDiscrepancy("AE_TERM"));
        }

        if (!form.Observations.TryGetValue("AE_ONSET_DATE", out string? onset)
            || !DateOnly.TryParseExact(onset, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            || date != safetyCase.OnsetDate)
        {
            discrepancies.Add(new SaeDiscrepancy("AE_ONSET_DATE"));
        }

        if (!form.Observations.TryGetValue("AE_SERIOUS", out string? serious)
            || !bool.TryParse(serious, out bool flag)
            || flag != safetyCase.IsSerious)
        {
            discrepancies.Add(new SaeDiscrepancy("AE_SERIOUS"));
        }

        return discrepancies;
    }
}
