using System.Collections.Generic;

using Cadence.Products.Lens.Contracts;

namespace Cadence.Products.Lens.ReferenceRanges;

/// <summary>
/// Service abstraction for UCUM unit canonicalization and mathematical conversion.
/// @req:PRD-SYS-042
/// @req:SRS-EDC-001
/// </summary>
public interface IUcumNormalizationService
{
    string NormalizeUnitName(string unit);

    double ConvertUnit(double value, string fromUnit, string toUnit);

    (double? NormalizedValue, string? NormalizedUnit) GetNormalizedRepresentation(double? value, string? unit);

    string? MapLoincCode(string testCode);

    string GetTargetSiUnit(string testCode, string currentUnit);

    (double ConvertedValue, double Factor) ConvertLabUnit(double value, string fromUnit, string toUnit, string? testCode = null);

    IReadOnlyList<LoincCatalogItemResponse> GetLoincCatalog();
}
