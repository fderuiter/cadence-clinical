using System;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Lens.CentralLabs;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Imaging;
using Cadence.Products.Lens.ReferenceRanges;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Lens;

public sealed class LensEvidenceTests
{
    [Theory]
    [InlineData(69, LensLabClassification.CriticalLow)]
    [InlineData(70, LensLabClassification.CriticalLow)]
    [InlineData(79, LensLabClassification.Low)]
    [InlineData(80, LensLabClassification.Normal)]
    [InlineData(120, LensLabClassification.Normal)]
    [InlineData(121, LensLabClassification.High)]
    [InlineData(150, LensLabClassification.CriticalHigh)]
    [KernelRule("K-LIN-3")]
    public void LabFlagRespectsInclusiveReferenceAndCriticalThresholds(int value, LensLabClassification expected)
    {
        LensReferenceRangeRequest range = CreateRange();
        LensLabFlagEvidence.Classify(value, range).Should().Be(expected);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void LabRangeChecksStudySiteUnitsAndDemographics()
    {
        ClinicalSiteId site = ClinicalSiteId.New();
        LensReferenceRangeRequest range = CreateRange() with { SiteKey = site, MinimumAgeYears = 18m, Sex = "F" };
        var request = new LensLabFlagRequest(range.StudyKey, site, ClinicalParticipantId.New(), Guid.NewGuid(),
            Guid.NewGuid(), "GLU", "mg/dL", 100m, "Flag result", "F", 18);
        LensReferenceRange.AppliesTo(range, request).Should().BeTrue();
        LensReferenceRange.AppliesTo(range, request with { SiteKey = ClinicalSiteId.New() }).Should().BeFalse();
        LensReferenceRange.AppliesTo(range, request with { Unit = "mmol/L" }).Should().BeFalse();
        LensReferenceRange.AppliesTo(range, request with { AgeYears = null }).Should().BeFalse();
        LensReferenceRange.AppliesTo(range, request with { Sex = "M" }).Should().BeFalse();
    }

    [Fact]
    [KernelRule("K-LIN-3")]
    public void ImagingReviewUsesTheExistingStrictlyGreaterThanTwentyPercentThreshold()
    {
        Guid id = Guid.NewGuid();
        var evidence = new LensImagingEvidence(
            new string('A', 64),
            new LensImagingReader("reader-one", 100m, "PR", false),
            new LensImagingReader("reader-two", 80m, "PR", false));

        LensImagingReviewEvidence.Review(id, evidence).Should().Be(new LensImagingReview(id, false, 20m));
        LensImagingReviewEvidence.Review(id, evidence with { ReaderTwo = evidence.ReaderTwo with { SumLongestDiametersMm = 79m } })
            .Should().Be(new LensImagingReview(id, true, 21m));
        LensImagingReviewEvidence.Review(id, evidence with { ReaderTwo = evidence.ReaderTwo with { NewLesionsPresent = true } })
            .Should().Be(new LensImagingReview(id, true, 20m));
    }

    [Fact]
    [KernelRule("K-PROV-1")]
    public void ImagingReviewRejectsMissingDigestsAndDuplicateReaders()
    {
        Guid id = Guid.NewGuid();
        var evidence = new LensImagingEvidence(
            new string('A', 64),
            new LensImagingReader("reader-one", 100m, "PR", false),
            new LensImagingReader("reader-two", 70m, "PR", false));
        LensImagingReviewEvidence.Review(id, evidence with { ArtifactSha256 = "unverified" }).Should().BeNull();
        LensImagingReviewEvidence.Review(id, evidence with { ReaderTwo = evidence.ReaderTwo with { ReaderId = " READER-ONE " } })
            .Should().BeNull();
    }

    private static LensReferenceRangeRequest CreateRange() =>
        new(ClinicalStudyId.New(), null, "GLU", "mg/dL", 80m, 120m, 70m, 150m, "Validate range");
}
