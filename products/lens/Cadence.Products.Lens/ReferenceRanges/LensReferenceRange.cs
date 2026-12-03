using System;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Persistence;

namespace Cadence.Products.Lens.ReferenceRanges;

internal sealed class LensReferenceRange : ILensRecord
{
    public Guid Id { get; set; }

    public ClinicalTenantId TenantId { get; set; }

    public ClinicalStudyId StudyKey { get; set; }

    public ClinicalSiteId? SiteKey { get; set; }

    public string PayloadJson { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public string CreatedBy { get; set; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; }

    public bool IsActive { get; set; } = true;

    internal static bool IsValid(LensReferenceRangeRequest range) =>
        !string.IsNullOrWhiteSpace(range.TestCode)
        && !string.IsNullOrWhiteSpace(range.Unit)
        && (range.Source is null || string.Equals(range.Source, range.SiteKey is null ? "CENTRAL" : "LOCAL", StringComparison.OrdinalIgnoreCase))
        && (range.Low.HasValue || range.High.HasValue)
        && !(range.Low > range.High)
        && !(range.CriticalLow > range.Low)
        && !(range.CriticalHigh < range.High)
        && !(range.CriticalLow >= range.CriticalHigh)
        && !(range.MinimumAgeYears < 0)
        && !(range.MaximumAgeYears < 0)
        && !(range.MinimumAgeYears > range.MaximumAgeYears);

    internal static bool AppliesTo(LensReferenceRangeRequest range, LensLabFlagRequest observation) =>
        range.StudyKey == observation.StudyKey
        && (range.SiteKey is null || range.SiteKey == observation.SiteKey)
        && string.Equals(range.TestCode.Trim(), observation.TestCode.Trim(), StringComparison.OrdinalIgnoreCase)
        && string.Equals(range.Unit.Trim(), observation.Unit.Trim(), StringComparison.Ordinal)
        && (string.IsNullOrWhiteSpace(range.Sex)
            || string.Equals(range.Sex.Trim(), "ALL", StringComparison.OrdinalIgnoreCase)
            || string.Equals(range.Sex.Trim(), observation.Sex?.Trim(), StringComparison.OrdinalIgnoreCase))
        && (!range.MinimumAgeYears.HasValue || observation.AgeYears >= range.MinimumAgeYears)
        && (!range.MaximumAgeYears.HasValue || observation.AgeYears <= range.MaximumAgeYears);
}
