using System;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Lens.Persistence;

namespace Cadence.Products.Lens.ReferenceRanges.Import;

internal sealed class LensLabImportJob : ILensRecord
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
}
