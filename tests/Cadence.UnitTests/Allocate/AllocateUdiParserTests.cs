using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Devices;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Allocate;

public sealed class AllocateUdiParserTests
{
    [Fact]
    [GxPRequirement("PRD-DEV-001")]
    public void Parse_ValidGs1ParenthesizedBarcode_ExtractsAllComponents()
    {
        const string barcode = "(01)00850006789016(17)281231(10)LOT99A(21)SN123456";
        ParsedUdiResponse result = UdiParser.Parse(barcode);

        result.IsValid.Should().BeTrue();
        result.UdiCarrierFormat.Should().Be("GS1_128");
        result.UdiDi.Should().Be("00850006789016");
        result.LotNumber.Should().Be("LOT99A");
        result.SerialNumber.Should().Be("SN123456");
        result.ExpirationDate.Should().StartWith("2028-12-31");
        result.ValidationErrors.Should().BeEmpty();
    }

    [Fact]
    [GxPRequirement("PRD-DEV-001")]
    public void Parse_ValidGs1DataMatrixWithFnc1_ExtractsAllComponents()
    {
        const string barcode = "]d201008500067890161728060010LOTXYZ\u001D21SER987";
        ParsedUdiResponse result = UdiParser.Parse(barcode);

        result.IsValid.Should().BeTrue();
        result.UdiCarrierFormat.Should().Be("GS1_DATAMATRIX");
        result.UdiDi.Should().Be("00850006789016");
        result.LotNumber.Should().Be("LOTXYZ");
        result.SerialNumber.Should().Be("SER987");
        result.ExpirationDate.Should().StartWith("2028-06-30");
    }

    [Fact]
    [GxPRequirement("PRD-DEV-001")]
    public void Parse_InvalidGtinChecksum_ReturnsIsValidFalse()
    {
        const string badChecksum = "(01)00850006789019(10)LOT1";
        ParsedUdiResponse result = UdiParser.Parse(badChecksum);

        result.IsValid.Should().BeFalse();
        result.ValidationErrors.Should().Contain(e => e.Contains("Modulo 10"));
    }

    [Fact]
    [GxPRequirement("PRD-DEV-001")]
    public void Parse_ValidHibccBarcode_ValidatesMod43AndExtractsLot()
    {
        // Primary "+H12345678901" -> compute Mod43 check digit dynamically
        const string primaryBase = "+H12345678901";
        char check = ComputeHibccMod43(primaryBase);
        string hibcc = $"{primaryBase}{check}/$LOT42" + ComputeHibccMod43("+$LOT42");

        ParsedUdiResponse result = UdiParser.Parse(hibcc);
        result.IsValid.Should().BeTrue();
        result.UdiCarrierFormat.Should().Be("HIBCC_128");
        result.LotNumber.Should().Be("LOT42");
    }

    [Fact]
    [GxPRequirement("PRD-DEV-001")]
    public void Parse_InvalidHibccChecksum_ReturnsIsValidFalse()
    {
        ParsedUdiResponse result = UdiParser.Parse("+H12345678901!/$LOT42");
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    [GxPRequirement("PRD-DEV-001")]
    public void Parse_EmptyBarcode_ReturnsValidationError()
    {
        ParsedUdiResponse result = UdiParser.Parse("   ");
        result.IsValid.Should().BeFalse();
        result.ValidationErrors.Should().NotBeEmpty();
    }

    [Fact]
    [GxPRequirement("PRD-DEV-001")]
    public void Parse_SoftwareVersionAi8012_ExtractsVersion()
    {
        const string barcode = "(01)00850006789016(10)SWLOT(8012)v4.2.1";
        ParsedUdiResponse result = UdiParser.Parse(barcode);
        result.IsValid.Should().BeTrue();
        result.SoftwareVersion.Should().Be("v4.2.1");
    }

    [Fact]
    [GxPRequirement("PRD-DEV-001")]
    public void Parse_Raw14DigitValidGtin_DetectsGs1Format()
    {
        ParsedUdiResponse result = UdiParser.Parse("00850006789016");
        result.IsValid.Should().BeTrue();
        result.UdiCarrierFormat.Should().Be("GS1_128");
    }

    [Fact]
    [GxPRequirement("PRD-DEV-001")]
    public void Parse_RawFallbackIdentifier_PreservesRawUdi()
    {
        ParsedUdiResponse result = UdiParser.Parse("DEV-PROTO-77");
        result.IsValid.Should().BeTrue();
        result.UdiCarrierFormat.Should().Be("RAW_UDI");
        result.UdiDi.Should().Be("DEV-PROTO-77");
    }

    private static char ComputeHibccMod43(string payload)
    {
        const string charset = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";
        int sum = 0;
        foreach (char ch in payload)
        {
            sum += charset.IndexOf(char.ToUpperInvariant(ch));
        }

        return charset[sum % 43];
    }
}
