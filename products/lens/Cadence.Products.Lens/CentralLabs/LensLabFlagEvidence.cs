using System;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Persistence;

namespace Cadence.Products.Lens.CentralLabs;

internal sealed class LensLabFlagEvidence : ILensRecord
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

    internal static LensLabClassification Classify(decimal value, LensReferenceRangeRequest range) => value switch
    {
        _ when value <= range.CriticalLow => LensLabClassification.CriticalLow,
        _ when value >= range.CriticalHigh => LensLabClassification.CriticalHigh,
        _ when value < range.Low => LensLabClassification.Low,
        _ when value > range.High => LensLabClassification.High,
        _ => LensLabClassification.Normal,
    };
}
