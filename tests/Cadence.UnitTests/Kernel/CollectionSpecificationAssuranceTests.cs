using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Standards;
using Cadence.Standards.Blocks;

using FluentAssertions;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Unit tests for Kernel <see cref="CollectionSpecificationJson"/> and
/// <see cref="CollectionSpecificationInstantiator"/> assurance contracts
/// (<c>WORK-FEAT-726</c>, <c>WORK-FEAT-728</c>, <c>WORK-FEAT-729</c>, <c>WORK-FEAT-732</c>).
/// </summary>
public sealed class CollectionSpecificationAssuranceTests
{
    private const string SdtmCtUri = "https://library.cdisc.org/api/mdr/ct/packages/sdtmct";
    private const string SdtmCtVersion = "2024-09-27";
    private static readonly TenantId Tenant = TenantId.New();

    [Fact]
    public void Read_ValidAssuranceContract_RetainsVisibilityBoundsCalculationAndAnswerType()
    {
        var (definition, problems) = Read("""
            {
              "name": "Anthropometrics & Vitals",
              "items": [
                {
                  "id": "WEIGHT",
                  "concept": "C25208",
                  "unit": "kg",
                  "answerType": "Quantity",
                  "required": true,
                  "numericBounds": { "min": 20, "max": 300, "unit": "kg", "precision": 1 }
                },
                {
                  "id": "HEIGHT",
                  "concept": "C25347",
                  "unit": "m",
                  "answerType": "Quantity",
                  "required": true,
                  "numericBounds": { "min": 0.5, "max": 2.5 }
                },
                {
                  "id": "BMI",
                  "concept": "C16358",
                  "unit": "kg/m2",
                  "answerType": "Quantity",
                  "visibleWhen": {
                    "expression": "WEIGHT > 0 && HEIGHT > 0",
                    "controllingItemIds": ["WEIGHT", "HEIGHT"],
                    "description": "Display BMI when height and weight are captured"
                  },
                  "calculatedAnswer": {
                    "expression": "WEIGHT / (HEIGHT * HEIGHT)",
                    "dependencies": ["WEIGHT", "HEIGHT"]
                  }
                }
              ]
            }
            """);

        problems.Should().BeEmpty();
        definition.Should().NotBeNull();
        definition!.Items.Should().HaveCount(3);
        definition.Items[0].NumericBounds.Should().Be(new NumericAnswerBounds(20, 300, "kg", 1));
        definition.Items[0].AnswerType.Should().Be(ObservationValueKind.Quantity);
        definition.Items[2].VisibleWhen.Should().NotBeNull();
        definition.Items[2].VisibleWhen!.ControllingItemIds.Should().Equal("WEIGHT", "HEIGHT");
        definition.Items[2].CalculatedAnswer.Should().NotBeNull();
        definition.Items[2].CalculatedAnswer!.Dependencies.Should().Equal("WEIGHT", "HEIGHT");
    }

    [Fact]
    public void Read_UnresolvedVisibilityTargetOrBlankExpression_FailsClosedWithItemDiagnostic()
    {
        var (definition, problems) = Read("""
            {
              "name": "Visibility Check",
              "items": [
                {
                  "id": "FOLLOWUP",
                  "concept": "C25298",
                  "visibleWhen": {
                    "expression": "MISSING_ITEM == 'YES'",
                    "controllingItemIds": ["MISSING_ITEM"]
                  }
                }
              ]
            }
            """);

        definition.Should().BeNull();
        problems.Should().Contain(p => p.Contains("FOLLOWUP", StringComparison.Ordinal) && p.Contains("MISSING_ITEM", StringComparison.Ordinal));

        var (blankDef, blankProblems) = Read("""
            {
              "name": "Blank Visibility",
              "items": [
                { "id": "FOLLOWUP", "concept": "C25298", "visibleWhen": "   " }
              ]
            }
            """);

        blankDef.Should().BeNull();
        blankProblems.Should().Contain(p => p.Contains("visibleWhen", StringComparison.Ordinal));
    }

    [Fact]
    public void Read_InvertedNumericBoundsOrNonNumericType_FailsClosedWithItemDiagnostic()
    {
        var (invertedDef, invertedProblems) = Read("""
            {
              "name": "Vitals",
              "items": [
                {
                  "id": "SYSBP",
                  "concept": "C25298",
                  "unit": "mm[Hg]",
                  "numericBounds": { "min": 180, "max": 90 }
                }
              ]
            }
            """);

        invertedDef.Should().BeNull();
        invertedProblems.Should().Contain(p =>
            p.Contains("SYSBP", StringComparison.Ordinal)
            && p.Contains("180", StringComparison.Ordinal)
            && p.Contains("90", StringComparison.Ordinal));

        var (nonNumericDef, nonNumericProblems) = Read("""
            {
              "name": "Coded Bounds",
              "items": [
                {
                  "id": "SEX",
                  "concept": "C28421",
                  "answerType": "Coded",
                  "numericBounds": { "min": 0, "max": 1 }
                }
              ]
            }
            """);

        nonNumericDef.Should().BeNull();
        nonNumericProblems.Should().Contain(p =>
            p.Contains("SEX", StringComparison.Ordinal)
            && p.Contains("Coded", StringComparison.Ordinal));
    }

    [Fact]
    public void Read_CalculatedAnswerUnresolvedDependencyAndMultiHopCycles_FailsClosedWithExactCyclePath()
    {
        var (unresolvedDef, unresolvedProblems) = Read("""
            {
              "name": "Unresolved Calc",
              "items": [
                {
                  "id": "BMI",
                  "concept": "C16358",
                  "calculatedAnswer": { "expression": "WEIGHT / (HEIGHT * HEIGHT)", "dependencies": ["WEIGHT", "HEIGHT"] }
                }
              ]
            }
            """);

        unresolvedDef.Should().BeNull();
        unresolvedProblems.Should().Contain(p => p.Contains("BMI", StringComparison.Ordinal) && p.Contains("WEIGHT", StringComparison.Ordinal));
        unresolvedProblems.Should().Contain(p => p.Contains("BMI", StringComparison.Ordinal) && p.Contains("HEIGHT", StringComparison.Ordinal));

        var (twoNodeDef, twoNodeProblems) = Read("""
            {
              "name": "Two Node Cycle",
              "items": [
                { "id": "A", "concept": "C1", "calculatedAnswer": { "expression": "B + 1", "dependencies": ["B"] } },
                { "id": "B", "concept": "C2", "calculatedAnswer": { "expression": "A + 1", "dependencies": ["A"] } }
              ]
            }
            """);

        twoNodeDef.Should().BeNull();
        twoNodeProblems.Should().Contain(p => p.Contains("A -> B -> A", StringComparison.Ordinal));

        var (threeNodeDef, threeNodeProblems) = Read("""
            {
              "name": "Three Node Cycle",
              "items": [
                { "id": "A", "concept": "C1", "calculatedAnswer": { "expression": "B + 1", "dependencies": ["B"] } },
                { "id": "B", "concept": "C2", "calculatedAnswer": { "expression": "C + 1", "dependencies": ["C"] } },
                { "id": "C", "concept": "C3", "calculatedAnswer": { "expression": "A + 1", "dependencies": ["A"] } }
              ]
            }
            """);

        threeNodeDef.Should().BeNull();
        threeNodeProblems.Should().Contain(p => p.Contains("A -> B -> C -> A", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InstantiateAsync_PersistsAnswerType_AndRejectsIncompatibleOrUnavailableTerminology()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IConceptRegistry registry = Substitute.For<IConceptRegistry>();
        ConceptVersionView numericConcept = NewConcept("C25298", ConceptKind.BiomedicalConcept, "Systolic Blood Pressure");
        ConceptVersionView qualifierConcept = NewConcept("C49488", ConceptKind.Qualifier, "Yes");
        CodeSystemVersionView ctVersion = new(
            CodeSystemVersionId.New(),
            CodeSystemId.New(),
            SdtmCtUri,
            SdtmCtVersion,
            new DateOnly(2024, 9, 27),
            LicenseClass.Open,
            "sha256-test",
            2);

        registry.FindBiomedicalConceptAsync(Tenant, "C25298", Arg.Any<CancellationToken>()).Returns(numericConcept);
        registry.FindBiomedicalConceptAsync(Tenant, "C49488", Arg.Any<CancellationToken>()).Returns(qualifierConcept);
        registry.FindCodeSystemVersionAsync(Tenant, SdtmCtUri, SdtmCtVersion, Arg.Any<CancellationToken>()).Returns(ctVersion);
        registry.GetGroupAsync(Tenant, ctVersion.Id, "C66742", Arg.Any<CancellationToken>())
            .Returns([new CodeSystemEntryView(ctVersion.Id, "C49488", "Yes", "C66742", "Y", null, [])]);

        // Valid compatible item persists AnswerType onto CollectionItem.ValueKind
        CollectionSpecificationDefinition validDef = Read("""
            {
              "name": "Vitals",
              "items": [
                { "id": "SYSBP", "concept": "C25298", "unit": "mm[Hg]", "answerType": "Quantity", "required": true }
              ]
            }
            """).Definition!;
        CollectionSpecInstantiation ok = await CollectionSpecificationInstantiator.InstantiateAsync(validDef, "VS", registry, Tenant, ct);
        ok.IsSuccess.Should().BeTrue();
        ok.Spec!.Items[0].ValueKind.Should().Be(ObservationValueKind.Quantity);

        // Incompatible binding: Quantity answer type bound to Qualifier concept + coded terminology
        CollectionSpecificationDefinition mismatchDef = Read("""
            {
              "name": "Mismatch",
              "items": [
                {
                  "id": "BAD_NUM",
                  "concept": "C49488",
                  "answerType": "Quantity",
                  "terminology": { "codeSystem": "https://library.cdisc.org/api/mdr/ct/packages/sdtmct", "version": "2024-09-27", "codelist": "C66742" }
                }
              ]
            }
            """).Definition!;
        CollectionSpecInstantiation mismatch = await CollectionSpecificationInstantiator.InstantiateAsync(mismatchDef, "VS_BAD", registry, Tenant, ct);
        mismatch.IsSuccess.Should().BeFalse();
        mismatch.Problems.Should().Contain(p => p.Contains("BAD_NUM", StringComparison.Ordinal) && p.Contains("Quantity", StringComparison.Ordinal));

        // Registry throws -> fail closed, never certify
        IConceptRegistry failingRegistry = Substitute.For<IConceptRegistry>();
        failingRegistry.FindBiomedicalConceptAsync(Tenant, "C25298", Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException("Concept Registry timed out"));
        CollectionSpecInstantiation failedLookup = await CollectionSpecificationInstantiator.InstantiateAsync(validDef, "VS_TIMEOUT", failingRegistry, Tenant, ct);
        failedLookup.IsSuccess.Should().BeFalse();
        failedLookup.Spec.Should().BeNull();
        failedLookup.Problems.Should().Contain(p => p.Contains("SYSBP", StringComparison.Ordinal) && p.Contains("certification blocked", StringComparison.OrdinalIgnoreCase));
    }

    private static (CollectionSpecificationDefinition? Definition, IReadOnlyList<string> Problems) Read(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        return CollectionSpecificationJson.Read(doc.RootElement);
    }

    private static ConceptVersionView NewConcept(string code, ConceptKind kind, string label) =>
        new(
            new ConceptRef(ConceptId.New(), 1),
            ConceptOrigin.CdiscBiomedicalConcept,
            code,
            kind,
            label,
            label,
            ConceptStatus.Active,
            1,
            ConceptMappingState.Mapped,
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
}
