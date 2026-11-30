using Cadence.Apps.Execution.Infrastructure.Security;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Execution.Security;

/// <summary>
/// Coverage for `MIG-SUBJ-016`'s <see cref="DemographicsNormalizationService"/>: the Rule 7
/// gender-mapping table and the fixed `/365.25`-divisor age approximation.
/// </summary>
public class DemographicsNormalizationServiceTests
{
    private static DemographicsNormalizationService CreateService() => new();

    public static TheoryData<string, string> GenderMappingTable => new()
    {
        { "M", "M" }, { "MALE", "M" }, { "BOY", "M" }, { "MAN", "M" },
        { "m", "M" }, { "  male  ", "M" },
        { "F", "F" }, { "FEMALE", "F" }, { "GIRL", "F" }, { "WOMAN", "F" },
        { "f", "F" }, { " Woman ", "F" },
        { "U", "U" }, { "UNKNOWN", "U" }, { "UNK", "U" },
        { "", "U" }, { "   ", "U" },
    };

    [Theory]
    [MemberData(nameof(GenderMappingTable))]
    public void NormalizeGender_GivenMappedInput_ReturnsExpectedCodeRegardlessOfPreserveCustom(string input, string expected)
    {
        var service = CreateService();

        service.NormalizeGender(input, preserveCustom: false).Should().Be(expected);
        service.NormalizeGender(input, preserveCustom: true).Should().Be(expected);
    }

    [Fact]
    public void NormalizeGender_GivenNullInput_ReturnsU()
    {
        var service = CreateService();

        service.NormalizeGender(null).Should().Be("U");
    }

    [Fact]
    public void NormalizeGender_GivenUnmappedInputWithPreserveCustomFalse_ReturnsU()
    {
        var service = CreateService();

        service.NormalizeGender("NB", preserveCustom: false).Should().Be("U");
    }

    [Fact]
    public void NormalizeGender_GivenUnmappedInputWithPreserveCustomTrue_ReturnsTrimmedUppercasedVerbatim()
    {
        var service = CreateService();

        service.NormalizeGender("NB", preserveCustom: true).Should().Be("NB");
        service.NormalizeGender("  nb  ", preserveCustom: true).Should().Be("NB");
    }

    [Fact]
    public void CalculateAge_GivenTwentyYearSpan_ReturnsExactComputedValueNotApproximation()
    {
        var service = CreateService();
        var birthDate = new DateOnly(2000, 1, 1);
        var observationDate = new DateOnly(2020, 1, 1);

        double? age = service.CalculateAge(birthDate, observationDate);

        age.Should().Be(20.0);
    }

    [Fact]
    public void CalculateAge_GivenOneDaySpan_ReturnsExactFixedDivisorValue()
    {
        var service = CreateService();
        var birthDate = new DateOnly(2020, 1, 1);
        var observationDate = new DateOnly(2020, 1, 2);

        double? age = service.CalculateAge(birthDate, observationDate);

        age.Should().Be(1 / 365.25);
    }

    [Fact]
    public void CalculateAge_GivenNullBirthDate_ReturnsNull()
    {
        var service = CreateService();

        service.CalculateAge(null, new DateOnly(2020, 1, 1)).Should().BeNull();
    }

    [Fact]
    public void CalculateAge_GivenNullObservationDate_ReturnsNull()
    {
        var service = CreateService();

        service.CalculateAge(new DateOnly(2000, 1, 1), null).Should().BeNull();
    }
}
