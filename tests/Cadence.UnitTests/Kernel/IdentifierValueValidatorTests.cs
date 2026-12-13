using Cadence.Kernel.Identity;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Pure deterministic validation tests for <see cref="IdentifierValueValidator"/> (<c>WORK-FEAT-740</c>).
/// </summary>
public sealed class IdentifierValueValidatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void Validate_RejectsNullEmptyOrWhitespaceOnlyValues(string? raw)
    {
        var spec = new IdentifierTypeValidationSpec("MRN", null, CheckDigitAlgorithm.None);
        var result = IdentifierValueValidator.Validate(raw, spec);

        result.IsValid.Should().BeFalse();
        result.NormalizedValue.Should().BeNull();
    }

    [Fact]
    public void Validate_EnforcesConfiguredRegexPattern()
    {
        var spec = new IdentifierTypeValidationSpec("MRN", @"^MRN-[0-9]{6}$", CheckDigitAlgorithm.None);

        IdentifierValueValidator.Validate("  MRN-123456 ", spec).IsValid.Should().BeTrue();
        IdentifierValueValidator.Validate("MRN-123456", spec).NormalizedValue.Should().Be("MRN-123456");
        IdentifierValueValidator.Validate("MRN-12345", spec).IsValid.Should().BeFalse();
        IdentifierValueValidator.Validate("ABC-123456", spec).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_LuhnAlgorithm_AcceptsValidAndRejectsInvalidCheckDigit()
    {
        var spec = new IdentifierTypeValidationSpec("MRN", @"^[0-9]{11}$", CheckDigitAlgorithm.Luhn);

        IdentifierValueValidator.Validate("79927398713", spec).IsValid.Should().BeTrue();
        IdentifierValueValidator.Validate("79927398714", spec).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_Mod10Algorithm_AcceptsValidAndRejectsInvalidCheckDigit()
    {
        var spec = new IdentifierTypeValidationSpec("EAN", @"^[0-9]{8}$", CheckDigitAlgorithm.Mod10);

        // 7*3 + 3*1 + 5*3 + 1*1 + 3*3 + 5*1 + 3*3 + 7*1 = 21+3+15+1+9+5+9+7 = 70 (mod 10 == 0)
        IdentifierValueValidator.Validate("73513537", spec).IsValid.Should().BeTrue();
        IdentifierValueValidator.Validate("73513538", spec).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_VerhoeffAlgorithm_AcceptsValidAndRejectsInvalidCheckDigit()
    {
        // Classic Verhoeff check-digit vector: 236 -> check digit 3 -> 2363
        var spec4 = new IdentifierTypeValidationSpec("VERH", @"^[0-9]{4}$", CheckDigitAlgorithm.Verhoeff);
        IdentifierValueValidator.Validate("2363", spec4).IsValid.Should().BeTrue();
        IdentifierValueValidator.Validate("2364", spec4).IsValid.Should().BeFalse();

        // Single-digit transposition must be detected by Verhoeff
        IdentifierValueValidator.Validate("2633", spec4).IsValid.Should().BeFalse();
    }

    [Fact]
    public void IsValidRegexPattern_RejectsInvalidSyntaxAndAcceptsValidPatterns()
    {
        IdentifierValueValidator.IsValidRegexPattern(null).Should().BeTrue();
        IdentifierValueValidator.IsValidRegexPattern("^[A-Z0-9-]+$").Should().BeTrue();
        IdentifierValueValidator.IsValidRegexPattern("[unclosed(").Should().BeFalse();
    }
}
