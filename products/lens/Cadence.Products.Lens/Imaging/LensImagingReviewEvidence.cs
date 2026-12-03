using System;
using System.Linq;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Persistence;

namespace Cadence.Products.Lens.Imaging;

internal sealed class LensImagingReviewEvidence : ILensRecord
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

    internal static LensImagingReview? Review(Guid id, LensImagingEvidence evidence)
    {
        LensImagingReader readerOne = evidence.ReaderOne;
        LensImagingReader readerTwo = evidence.ReaderTwo;
        if (string.IsNullOrWhiteSpace(readerOne.ReaderId)
            || string.IsNullOrWhiteSpace(readerTwo.ReaderId)
            || string.Equals(readerOne.ReaderId.Trim(), readerTwo.ReaderId.Trim(), StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(readerOne.OverallResponse)
            || string.IsNullOrWhiteSpace(readerTwo.OverallResponse)
            || readerOne.SumLongestDiametersMm < 0
            || readerTwo.SumLongestDiametersMm < 0
            || evidence.ArtifactSha256 is not { Length: 64 }
            || !evidence.ArtifactSha256.All(char.IsAsciiHexDigit))
        {
            return null;
        }

        decimal maxDiameter = Math.Max(readerOne.SumLongestDiametersMm, readerTwo.SumLongestDiametersMm);
        decimal progress = maxDiameter == 0
            ? 0
            : Math.Abs(readerOne.SumLongestDiametersMm - readerTwo.SumLongestDiametersMm) / maxDiameter * 100;
        bool discordant = progress > 20
            || !string.Equals(readerOne.OverallResponse.Trim(), readerTwo.OverallResponse.Trim(), StringComparison.OrdinalIgnoreCase)
            || readerOne.NewLesionsPresent != readerTwo.NewLesionsPresent;

        return new LensImagingReview(id, discordant, progress);
    }
}
