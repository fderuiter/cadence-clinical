using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;

using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;
using Cadence.Testing;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Pilot slice CAD-3264 ("Verify form and field mappings for one device-study visit") mechanics-only fixture
/// expectations for Screening (<c>E1</c> / <c>Encounter_1</c> / <c>ScheduledActivityInstance_1</c>) in the unmodified
/// synthetic USDM 4.0.0 fixture <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> (<c>SCOPE1</c>).
/// Scope: mechanics only, not device evidence.
/// Compares <see cref="UsdmDesignImporter"/> (<see cref="CollectionSpec"/> / <see cref="CollectionItem"/>) and
/// <see cref="ProtocolFormCompiler"/> (<see cref="DDFStudyIR"/>, OpenRosa XForms XML, CDISC ODM XML) outputs against
/// structured <c>E1</c> fixture expectations and explicitly asserts every unmapped or unsupported input.
/// </summary>
public sealed class UsdmFormFieldMappingExpectationsTests
{
    /// <summary>Expected SHA-256 hex digest of the unmodified <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> fixture.</summary>
    public const string ExpectedFixtureSha256 = "718965c91a369a56b5165766ea1272d57679f1b75d861ba8f98f7952a800714d"; // pragma: allowlist secret

    private static readonly CodeSystemVersionId SeededSdtmVersionId =
        CodeSystemVersionId.FromGuid(Guid.Parse("01960000-0000-7000-8000-000000003264"));

    private static readonly ProtocolFormCodelist SexCodelist = new(
        SeededSdtmVersionId,
        "C66731",
        KnownCodeSystems.SdtmCt,
        "2024-09-27",
        [
            new ProtocolFormCodelistOption("C16576", "Female", "F"),
            new ProtocolFormCodelistOption("C17998", "Unknown", "U"),
            new ProtocolFormCodelistOption("C20197", "Male", "M"),
            new ProtocolFormCodelistOption("C45908", "Intersex", "INTERSEX"),
        ]);

    private static readonly ExpectedE1FormSpec[] ExpectedE1Forms =
    [
        new("Activity_1", "Demographics", 4),
        new("Activity_2", "Procedures", 0),
        new("Activity_3", "Optional Weight", 1),
    ];

    private static readonly ExpectedE1FieldMapping[] ExpectedE1Fields =
    [
        new(
            FormId: "Activity_1",
            FormName: "Demographics",
            ItemId: "Activity_1.BiomedicalConcept_1",
            BcId: "BiomedicalConcept_1",
            BcCode: "C69260",
            OdmOid: "IT.Activity_1.BiomedicalConcept_1",
            ElementName: "Activity_1_2eBiomedicalConcept_1",
            PrimaryPropertyId: "BiomedicalConceptProperty_1",
            SourceDatatype: "decimal",
            ExpectedKindWithoutTerminology: ObservationValueKind.Quantity,
            ExpectedKindWithTerminology: ObservationValueKind.Quantity,
            CompiledXFormType: "decimal",
            ExpectedUnit: null,
            ExpectedRequired: true,
            ExpectedCodelistGroup: null,
            ExpectedAllowedCodes: null,
            DirectCompilerLabel: "Demographics - Activity_1.BiomedicalConcept_1",
            ExpectedQualifierNote: "qualifier properties (Age Unit, Collection Date Time) are not carried; ADR-2473 keeps one item per Biomedical Concept."),
        new(
            FormId: "Activity_1",
            FormName: "Demographics",
            ItemId: "Activity_1.BiomedicalConcept_2",
            BcId: "BiomedicalConcept_2",
            BcCode: "C28421",
            OdmOid: "IT.Activity_1.BiomedicalConcept_2",
            ElementName: "Activity_1_2eBiomedicalConcept_2",
            PrimaryPropertyId: "BiomedicalConceptProperty_4",
            SourceDatatype: "string",
            ExpectedKindWithoutTerminology: ObservationValueKind.Text,
            ExpectedKindWithTerminology: ObservationValueKind.Coded,
            CompiledXFormType: "string",
            ExpectedUnit: null,
            ExpectedRequired: true,
            ExpectedCodelistGroup: "C66731",
            ExpectedAllowedCodes: ["C16576", "C20197"],
            DirectCompilerLabel: "Demographics - Activity_1.BiomedicalConcept_2",
            ExpectedQualifierNote: "qualifier properties (Collection Date Time) are not carried; ADR-2473 keeps one item per Biomedical Concept."),
        new(
            FormId: "Activity_1",
            FormName: "Demographics",
            ItemId: "Activity_1.BiomedicalConcept_3",
            BcId: "BiomedicalConcept_3",
            BcCode: "C17049",
            OdmOid: "IT.Activity_1.BiomedicalConcept_3",
            ElementName: "Activity_1_2eBiomedicalConcept_3",
            PrimaryPropertyId: "BiomedicalConceptProperty_6",
            SourceDatatype: "string",
            ExpectedKindWithoutTerminology: ObservationValueKind.Text,
            ExpectedKindWithTerminology: ObservationValueKind.Text,
            CompiledXFormType: "string",
            ExpectedUnit: null,
            ExpectedRequired: true,
            ExpectedCodelistGroup: null,
            ExpectedAllowedCodes: null,
            DirectCompilerLabel: "Demographics - Activity_1.BiomedicalConcept_3",
            ExpectedQualifierNote: "qualifier properties (Collection Date Time) are not carried; ADR-2473 keeps one item per Biomedical Concept."),
        new(
            FormId: "Activity_1",
            FormName: "Demographics",
            ItemId: "Activity_1.BiomedicalConcept_4",
            BcId: "BiomedicalConcept_4",
            BcCode: "C25208",
            OdmOid: "IT.Activity_1.BiomedicalConcept_4",
            ElementName: "Activity_1_2eBiomedicalConcept_4",
            PrimaryPropertyId: "BiomedicalConceptProperty_9",
            SourceDatatype: "float",
            ExpectedKindWithoutTerminology: ObservationValueKind.Quantity,
            ExpectedKindWithTerminology: ObservationValueKind.Quantity,
            CompiledXFormType: "decimal",
            ExpectedUnit: null,
            ExpectedRequired: true,
            ExpectedCodelistGroup: null,
            ExpectedAllowedCodes: null,
            DirectCompilerLabel: "Demographics - Activity_1.BiomedicalConcept_4",
            ExpectedQualifierNote: "qualifier properties (VSTESTCD, VSORRESU, VSDTC) are not carried; ADR-2473 keeps one item per Biomedical Concept."),
        new(
            FormId: "Activity_3",
            FormName: "Optional Weight",
            ItemId: "Activity_3.BiomedicalConcept_5",
            BcId: "BiomedicalConcept_5",
            BcCode: "C25208",
            OdmOid: "IT.Activity_3.BiomedicalConcept_5",
            ElementName: "Activity_3_2eBiomedicalConcept_5",
            PrimaryPropertyId: "BiomedicalConceptProperty_13",
            SourceDatatype: "float",
            ExpectedKindWithoutTerminology: ObservationValueKind.Quantity,
            ExpectedKindWithTerminology: ObservationValueKind.Quantity,
            CompiledXFormType: "decimal",
            ExpectedUnit: null,
            ExpectedRequired: true,
            ExpectedCodelistGroup: null,
            ExpectedAllowedCodes: null,
            DirectCompilerLabel: "Optional Weight - Activity_3.BiomedicalConcept_5",
            ExpectedQualifierNote: "qualifier properties (VSTESTCD, VSORRESU, VSDTC) are not carried; ADR-2473 keeps one item per Biomedical Concept."),
    ];

    /// <summary>
    /// Verifies that <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> is unchanged and matches its pinned SHA-256
    /// before asserting <c>E1</c> form and field mappings.
    /// </summary>
    [Fact(DisplayName = "Fixture_CdiscUsdm4Full1_MatchesPinnedSha256_ForE1Mappings")]
    public async Task FixtureCdiscUsdm4Full1MatchesPinnedSha256ForE1Mappings()
    {
        var bytes = await File.ReadAllBytesAsync(
            UsdmSamples.PathOf($"{UsdmSamples.CdiscExample}.json"),
            TestContext.Current.CancellationToken);

        Convert.ToHexStringLower(SHA256.HashData(bytes)).Should().Be(ExpectedFixtureSha256);
    }

    /// <summary>
    /// Compares <c>E1</c> (Screening) <see cref="CollectionSpec"/> and <see cref="CollectionItem"/> mappings produced by
    /// <see cref="UsdmDesignImporter"/> — both without and with a terminology resolver — against the structured source
    /// fixture expectations for identifiers, types, units, required flags, and codelist/terminology bindings.
    /// </summary>
    [Fact(DisplayName = "E1_Screening_CollectionItems_MatchSourceFixtureExpectations")]
    [KernelRule("K-PROT-3")]
    public async Task E1ScreeningCollectionItemsMatchSourceFixtureExpectations()
    {
        var withoutTerm = await ImportFixtureAsync(resolveTerminology: null);
        withoutTerm.IsSuccess.Should().BeTrue(string.Join("; ", withoutTerm.Problems));

        var withTerm = await ImportFixtureAsync(resolveTerminology: ResolveSexCodelistAsync);
        withTerm.IsSuccess.Should().BeTrue(string.Join("; ", withTerm.Problems));

        var e1Visit = withTerm.Design!.PlannedActivities.Single(a => a.Id == "ScheduledActivityInstance_1");
        e1Visit.Name.Should().Be("E1");
        e1Visit.CollectionSpecIds.Should().Equal("Activity_1", "Activity_2", "Activity_3");

        var specsWithout = withoutTerm.Design!.CollectionSpecs.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var specsWith = withTerm.Design!.CollectionSpecs.ToDictionary(s => s.Id, StringComparer.Ordinal);

        foreach (var expectedForm in ExpectedE1Forms)
        {
            specsWith.Should().ContainKey(expectedForm.FormId);
            specsWith[expectedForm.FormId].Name.Should().Be(expectedForm.FormName);
            specsWith[expectedForm.FormId].Items.Should().HaveCount(expectedForm.ItemCount);
        }

        foreach (var expected in ExpectedE1Fields)
        {
            var itemWithout = specsWithout[expected.FormId].Items.Single(i => i.Id == expected.ItemId);
            itemWithout.Concept.Should().Be(ConceptFor(expected.BcCode));
            itemWithout.ValueKind.Should().Be(expected.ExpectedKindWithoutTerminology);
            itemWithout.ExpectedKind.Should().Be(expected.ExpectedKindWithoutTerminology);
            itemWithout.Unit.Should().Be(expected.ExpectedUnit);
            itemWithout.Required.Should().Be(expected.ExpectedRequired);
            itemWithout.Terminology.Should().BeNull();
            itemWithout.Purpose.Should().BeNull("USDM does not carry K-PROT-3 collection purpose");
            itemWithout.Prompt.Should().BeNull("UsdmDesignImporter leaves Prompt null; ProtocolDesignImporterService enriches it");

            var itemWith = specsWith[expected.FormId].Items.Single(i => i.Id == expected.ItemId);
            itemWith.Concept.Should().Be(ConceptFor(expected.BcCode));
            itemWith.ValueKind.Should().Be(expected.ExpectedKindWithTerminology);
            itemWith.ExpectedKind.Should().Be(expected.ExpectedKindWithTerminology);
            itemWith.Unit.Should().Be(expected.ExpectedUnit);
            itemWith.Required.Should().Be(expected.ExpectedRequired);
            itemWith.Purpose.Should().BeNull();

            if (expected.ExpectedCodelistGroup is not null)
            {
                itemWith.Terminology.Should().NotBeNull();
                itemWith.Terminology!.CodeSystemVersionId.Should().Be(SeededSdtmVersionId);
                itemWith.Terminology.Codelist.Should().Be(expected.ExpectedCodelistGroup);
                itemWith.Terminology.AllowedCodes.Should().Equal(expected.ExpectedAllowedCodes);
            }
            else
            {
                itemWith.Terminology.Should().BeNull();
            }

            withTerm.Notes.Should().Contain(new UsdmImportNote(expected.ItemId, expected.ExpectedQualifierNote));
        }

        // Without a terminology resolver, Sex responseCodes are explicitly reported as unbound.
        withoutTerm.Notes.Should().Contain(new UsdmImportNote(
            "Activity_1.BiomedicalConcept_2",
            "responseCodes (2) on 'Sex' were not bound to a code-system version because no terminology resolver was supplied."));
    }

    /// <summary>
    /// Compiles the imported <c>SCOPE1</c> <see cref="ProtocolDesign"/> through <see cref="ProtocolFormCompiler"/> and
    /// verifies every <c>E1</c> field's generated <see cref="DDFStudyIR"/>, OpenRosa XForms XML, and CDISC ODM XML
    /// identifiers, data types and labels, and that the compiled forms keep each form, every required flag and the
    /// Sex choices (CAD-3358). The multi-unit hint is still dropped.
    /// </summary>
    [Fact(DisplayName = "E1_Screening_ProtocolFormCompiler_MatchesExpectedIdsTypesAndKeepsFormsRequiredFlagsAndChoices")]
    public async Task E1ScreeningProtocolFormCompilerMatchesExpectedIdsTypesAndKeepsFormsRequiredFlagsAndChoices()
    {
        var imported = await ImportFixtureAsync(resolveTerminology: ResolveSexCodelistAsync);
        imported.IsSuccess.Should().BeTrue(string.Join("; ", imported.Problems));

        IProtocolFormCompiler compiler = new ProtocolFormCompiler();
        var compiled = compiler.Compile(imported.Design!, "SCOPE1", "1", [SexCodelist]);
        compiled.Should().NotBeNull();
        compiled!.FormId.Should().Be("SCOPE1");

        using var irDoc = JsonDocument.Parse(compiled.DdfIrJson);
        var irItems = irDoc.RootElement.GetProperty("items").EnumerateArray().ToList();

        irItems.Should().HaveCount(7, "E1 has 5 items and E5's Activity_4 has 2");
        irItems.Select(i => i.GetProperty("id").GetString()).Should().ContainInOrder(
            "IT.Activity_1.BiomedicalConcept_1",
            "IT.Activity_1.BiomedicalConcept_2",
            "IT.Activity_1.BiomedicalConcept_3",
            "IT.Activity_1.BiomedicalConcept_4",
            "IT.Activity_3.BiomedicalConcept_5",
            "IT.Activity_4.BiomedicalConcept_6",
            "IT.Activity_4.BiomedicalConcept_7");

        irDoc.RootElement.GetProperty("forms").EnumerateArray()
            .Select(f => (f.GetProperty("id").GetString(), f.GetProperty("title").GetString(), f.GetProperty("itemIds").GetArrayLength()))
            .Should().Equal(("FORM.Activity_1", "Demographics", 4), ("FORM.Activity_3", "Optional Weight", 1), ("FORM.Activity_4", "Optional", 2));

        var xformsDoc = XDocument.Parse(compiled.OpenRosaXml);
        XNamespace xf = "http://www.w3.org/2002/xforms";
        var bindsByNodeset = xformsDoc.Descendants(xf + "bind")
            .ToDictionary(b => b.Attribute("nodeset")!.Value, StringComparer.Ordinal);
        var controlsByRef = xformsDoc.Descendants(xf + "input").Concat(xformsDoc.Descendants(xf + "select1"))
            .ToDictionary(i => i.Attribute("ref")!.Value, StringComparer.Ordinal);

        var odmDoc = XDocument.Parse(compiled.OdmXml);
        XNamespace odm = "http://www.cdisc.org/ns/odm/v1.3";
        var itemDefsByOid = odmDoc.Descendants(odm + "ItemDef")
            .ToDictionary(d => d.Attribute("OID")!.Value, StringComparer.Ordinal);

        foreach (var expected in ExpectedE1Fields)
        {
            var irItem = irItems.Single(i => i.GetProperty("id").GetString() == expected.OdmOid);
            irItem.GetProperty("name").GetString().Should().Be(expected.ElementName);
            irItem.GetProperty("type").GetString().Should().Be(expected.CompiledXFormType);
            var loc = irItem.GetProperty("localizations")[0];
            loc.GetProperty("label").GetString().Should().Be(expected.DirectCompilerLabel);
            loc.TryGetProperty("hint", out _).Should().BeFalse("E1 items have Unit == null so no unit hint is emitted");

            var nodeset = $"/data/{expected.FormId}/{expected.ElementName}";
            bindsByNodeset.Should().ContainKey(nodeset);
            bindsByNodeset[nodeset].Attribute("type")!.Value.Should().Be(expected.CompiledXFormType);
            bindsByNodeset[nodeset].Attribute("required")!.Value.Should().Be("true()", "every E1 item is required");

            controlsByRef.Should().ContainKey(nodeset);
            controlsByRef[nodeset].Element(xf + "label")!.Value.Should().Be(expected.DirectCompilerLabel);
            controlsByRef[nodeset].Element(xf + "hint").Should().BeNull();
            odmDoc.Descendants(odm + "ItemGroupDef").Single(g => g.Attribute("OID")!.Value == $"IG.{expected.FormId}")
                .Elements(odm + "ItemRef").Single(r => r.Attribute("ItemOID")!.Value == expected.OdmOid)
                .Attribute("Mandatory")!.Value.Should().Be("Yes");

            itemDefsByOid.Should().ContainKey(expected.OdmOid);
            itemDefsByOid[expected.OdmOid].Attribute("Name")!.Value.Should().Be(expected.ElementName);
            itemDefsByOid[expected.OdmOid].Attribute("DataType")!.Value.Should().Be(expected.CompiledXFormType);
        }

        // Sex offers the two codes the protocol allows, with their labels, bound to C66731 at the pinned release.
        var sex = xformsDoc.Descendants(xf + "select1").Should().ContainSingle().Which;
        sex.Attribute("ref")!.Value.Should().Be("/data/Activity_1/Activity_1_2eBiomedicalConcept_2");
        sex.Elements(xf + "item").Select(i => (i.Element(xf + "value")!.Value, i.Element(xf + "label")!.Value))
            .Should().Equal(("C16576", "Female"), ("C20197", "Male"));
        var sexList = odmDoc.Descendants(odm + "CodeList").Should().ContainSingle().Which;
        sexList.Elements(odm + "CodeListItem").Select(i => i.Attribute("CodedValue")!.Value).Should().Equal("C16576", "C20197");
        sexList.Elements(odm + "Alias").Select(a => (a.Attribute("Context")!.Value, a.Attribute("Name")!.Value)).Should().Equal(
            ("Cadence.Codelist", "C66731"),
            ("Cadence.CodeSystem", KnownCodeSystems.SdtmCt),
            ("Cadence.CodeSystemVersion", "2024-09-27"));
        itemDefsByOid["IT.Activity_1.BiomedicalConcept_2"].Element(odm + "CodeListRef")!.Attribute("CodeListOID")!.Value
            .Should().Be(sexList.Attribute("OID")!.Value);

        // The one form with nothing to collect is reported.
        compiled.Notes.Should().Equal(new ProtocolImportNote("Activity_2", "form 'Procedures' has no items, so it is not in the compiled forms."));
    }

    /// <summary>
    /// Verifies every unmapped or unsupported <c>E1</c> input directly against both the unmodified source fixture JSON
    /// and the <see cref="UsdmImportResult.Notes"/> list (distinguishing reported warnings from silently omitted inputs).
    /// </summary>
    [Fact(DisplayName = "E1_Screening_UnmappedInputs_VerifiedAgainstFixtureJsonAndImportNotes")]
    public async Task E1ScreeningUnmappedInputsVerifiedAgainstFixtureJsonAndImportNotes()
    {
        var rawJson = UsdmSamples.CdiscExampleJson();
        var result = await ImportFixtureAsync(resolveTerminology: ResolveSexCodelistAsync, rawJson: rawJson);
        result.IsSuccess.Should().BeTrue(string.Join("; ", result.Problems));
        var design = result.Design!;

        using var doc = JsonDocument.Parse(rawJson);
        var version = doc.RootElement.GetProperty("study").GetProperty("versions")[0];
        var studyDesign = version.GetProperty("studyDesigns")[0];
        var bcsById = version.GetProperty("biomedicalConcepts")
            .EnumerateArray()
            .ToDictionary(b => b.GetProperty("id").GetString()!, StringComparer.Ordinal);

        // Gap 1 (Reported, CAD-3357): Activity_2 definedProcedures (Procedure_1 PR1, Procedure_2 PR2).
        var activity2 = studyDesign.GetProperty("activities")
            .EnumerateArray()
            .Single(a => a.GetProperty("id").GetString() == "Activity_2");
        activity2.GetProperty("definedProcedures")
            .EnumerateArray()
            .Select(p => p.GetProperty("id").GetString())
            .Should().Equal("Procedure_1", "Procedure_2");
        design.CollectionSpecs.Single(s => s.Id == "Activity_2").Items.Should().BeEmpty();
        result.Notes.Should().ContainSingle(n => n.Source == "Activity_2").Which.Message.Should().Be(
            "definedProcedures (2: Stress procedure, 6MWT) are not carried by the protocol design; only Biomedical Concepts become items.");

        // Gap 2 (Reported via qualifier note): Age Unit (C50400) on BC_1 has no responseCodes -> Unit is null.
        var ageUnitProp = bcsById["BiomedicalConcept_1"].GetProperty("properties")
            .EnumerateArray()
            .Single(p => p.GetProperty("id").GetString() == "BiomedicalConceptProperty_2");
        ageUnitProp.GetProperty("code").GetProperty("standardCode").GetProperty("code").GetString().Should().Be("C50400");
        ageUnitProp.GetProperty("responseCodes").GetArrayLength().Should().Be(0);
        design.CollectionSpecs.Single(s => s.Id == "Activity_1")
            .Items.Single(i => i.Id == "Activity_1.BiomedicalConcept_1")
            .Unit.Should().BeNull();
        result.Notes.Should().Contain(n =>
            n.Source == "Activity_1.BiomedicalConcept_1"
            && n.Message.Contains("Age Unit", StringComparison.Ordinal));

        // Gap 3 (Reported via qualifier note): Multi-unit VSORRESU (3 codes: Pound, Gram, Kilogram) on BC_4 & BC_5 -> Unit is null.
        foreach (var (specId, bcId, propId) in new[]
        {
            ("Activity_1", "BiomedicalConcept_4", "BiomedicalConceptProperty_10"),
            ("Activity_3", "BiomedicalConcept_5", "BiomedicalConceptProperty_14"),
        })
        {
            var unitProp = bcsById[bcId].GetProperty("properties")
                .EnumerateArray()
                .Single(p => p.GetProperty("id").GetString() == propId);
            unitProp.GetProperty("responseCodes")
                .EnumerateArray()
                .Select(r => r.GetProperty("code").GetProperty("code").GetString())
                .Should().Equal("C48531", "C48155", "C28252");

            var itemId = $"{specId}.{bcId}";
            design.CollectionSpecs.Single(s => s.Id == specId)
                .Items.Single(i => i.Id == itemId)
                .Unit.Should().BeNull("multi-unit VSORRESU cannot bind to a single fixed UCUM unit");
            result.Notes.Should().Contain(n =>
                n.Source == itemId
                && n.Message.Contains("VSORRESU", StringComparison.Ordinal));
        }

        // Gap 4 (Silently unbound): Race (BC_3, C17049) has responseCodes: [] in fixture -> Text without TerminologyBinding.
        var raceProp = bcsById["BiomedicalConcept_3"].GetProperty("properties")
            .EnumerateArray()
            .Single(p => p.GetProperty("id").GetString() == "BiomedicalConceptProperty_6");
        raceProp.GetProperty("responseCodes").GetArrayLength().Should().Be(0);
        var raceItem = design.CollectionSpecs.Single(s => s.Id == "Activity_1")
            .Items.Single(i => i.Id == "Activity_1.BiomedicalConcept_3");
        raceItem.ValueKind.Should().Be(ObservationValueKind.Text);
        raceItem.Terminology.Should().BeNull();
        result.Notes.Should().NotContain(
            n => n.Source == "Activity_1.BiomedicalConcept_3" && n.Message.Contains("codelist", StringComparison.OrdinalIgnoreCase),
            "known gap: Race has no responseCodes in fixture so no codelist binding or codelist note is emitted");

        // Gap 5 (Reported): Condition_1..3 target Procedure_1, Procedure_2, and Activity_3 (Optional Weight).
        var conditionTargets = version.GetProperty("conditions")
            .EnumerateArray()
            .Select(c => (
                Id: c.GetProperty("id").GetString(),
                AppliesTo: string.Join(",", c.GetProperty("appliesToIds").EnumerateArray().Select(a => a.GetString()))))
            .ToList();
        conditionTargets.Should().Equal(
            ("Condition_1", "Procedure_1"),
            ("Condition_2", "Procedure_2"),
            ("Condition_3", "Activity_3"));
        result.Notes.Should().Contain(new UsdmImportNote(
            "conditions",
            "conditions and conditional collection rules are not carried by the protocol design."));
        design.CollectionSpecs.Single(s => s.Id == "Activity_3")
            .Items.Single(i => i.Id == "Activity_3.BiomedicalConcept_5")
            .Required.Should().BeTrue("BiomedicalConceptProperty_13.isRequired is true even though Activity_3 is conditional via Condition_3");

        // Gap 6 (Reported): K-PROT-3 collection purpose is absent in USDM.
        result.Notes.Should().Contain(new UsdmImportNote(
            "activities",
            "USDM does not say why data is collected; items have no purpose until an author adds one (K-PROT-3)."));
    }

    private static Task<UsdmImportResult> ImportFixtureAsync(
        ProtocolTerminologyResolver? resolveTerminology,
        string? rawJson = null) =>
        UsdmDesignImporter.ImportAsync(
            rawJson ?? UsdmSamples.CdiscExampleJson(),
            (code, _) => Task.FromResult<ConceptRef?>(ConceptFor(code)),
            cancellationToken: TestContext.Current.CancellationToken,
            resolveTerminology: resolveTerminology);

    private static ValueTask<ProtocolTerminologyResolution> ResolveSexCodelistAsync(
        ProtocolTerminologyCandidate candidate,
        System.Threading.CancellationToken _)
    {
        candidate.PropertyCode.Should().Be("C28421");
        string[] allowed = [.. candidate.Entries.Select(static e => e.Code).OrderBy(static c => c, StringComparer.Ordinal)];
        return ValueTask.FromResult(new ProtocolTerminologyResolution(
            new TerminologyBinding(SeededSdtmVersionId, "C66731", allowed),
            Note: "Resolved C28421 to C66731 subset for E1 verification."));
    }

    private static ConceptRef ConceptFor(string code) =>
        new(new ConceptId(Guid.Parse($"00000000-0000-7000-8000-{code[1..].PadLeft(12, '0')}")), 1);

    private sealed record ExpectedE1FormSpec(string FormId, string FormName, int ItemCount);

    private sealed record ExpectedE1FieldMapping(
        string FormId,
        string FormName,
        string ItemId,
        string BcId,
        string BcCode,
        string OdmOid,
        string ElementName,
        string PrimaryPropertyId,
        string SourceDatatype,
        ObservationValueKind ExpectedKindWithoutTerminology,
        ObservationValueKind ExpectedKindWithTerminology,
        string CompiledXFormType,
        string? ExpectedUnit,
        bool ExpectedRequired,
        string? ExpectedCodelistGroup,
        string[]? ExpectedAllowedCodes,
        string DirectCompilerLabel,
        string ExpectedQualifierNote);
}
