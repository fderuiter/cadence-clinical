using System;
using System.Linq;
using System.Text;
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
using Cadence.Kernel.Trust;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public sealed class ProtocolFormCompilerTests
{
    private static readonly ConceptRef DummyConcept = new(
        ConceptId.FromGuid(Guid.Parse("01960000-0000-7000-8000-000000000001")),
        1);

    [Fact(DisplayName = "Compile_ReturnsNull_WhenCollectionSpecsEmptyOrItemless")]
    public void CompileReturnsNullWhenCollectionSpecsEmptyOrItemless()
    {
        var compiler = new ProtocolFormCompiler();
        var emptySpecs = new ProtocolDesign { Title = "Empty Design" };
        compiler.Compile(emptySpecs, "STUDY-101", "1").Should().BeNull();

        var itemlessSpecs = new ProtocolDesign
        {
            Title = "Itemless Design",
            CollectionSpecs = [new CollectionSpec("F_EMPTY", "Empty Form", [])],
        };
        compiler.Compile(itemlessSpecs, "STUDY-101", "1").Should().BeNull();
    }

    [Fact(DisplayName = "Compile_ProducesValidOpenRosaOdmDdfIrAndCanonicalHash_FromCollectionSpecs")]
    public void CompileProducesValidOpenRosaOdmDdfIrAndCanonicalHashFromCollectionSpecs()
    {
        var csVersion = CodeSystemVersionId.FromGuid(Guid.Parse("01960000-0000-7000-8000-000000000002"));
        var design = new ProtocolDesign
        {
            Title = "Vital Signs & Notes Protocol",
            CollectionSpecs =
            [
                new CollectionSpec(
                    "ACT_VS",
                    "Vital Signs",
                    [
                        new CollectionItem(
                            "ACT_VS.BC_SBP",
                            DummyConcept,
                            Unit: "mm[Hg]",
                            Required: true,
                            ValueKind: ObservationValueKind.Quantity,
                            Prompt: "Systolic Blood Pressure"),
                        new CollectionItem(
                            "ACT_VS.BC_POS",
                            DummyConcept,
                            Terminology: new TerminologyBinding(csVersion, "VSPOS"),
                            Required: true,
                            ValueKind: ObservationValueKind.Coded,
                            Prompt: "Body Position"),
                        new CollectionItem(
                            "ACT_VS.BC_FAST",
                            DummyConcept,
                            Required: false,
                            ValueKind: ObservationValueKind.Boolean,
                            Prompt: "Fasting"),
                        new CollectionItem(
                            "ACT_VS.BC_DTC",
                            DummyConcept,
                            Required: false,
                            ValueKind: ObservationValueKind.DateTime,
                            Prompt: "Collection Date/Time"),
                    ]),
            ],
        };

        IProtocolFormCompiler compiler = new ProtocolFormCompiler();
        var compiled = compiler.Compile(design, "STUDY-101", "2");

        compiled.Should().NotBeNull();
        compiled!.FormId.Should().Be("STUDY-101");
        compiled.FormHash.Should().Be(ContentHash.OfCanonical(compiled.OpenRosaXml));
        ContentHash.IsWellFormed(compiled.FormHash).Should().BeTrue();

        var openRosaDoc = XDocument.Parse(compiled.OpenRosaXml);
        openRosaDoc.Root.Should().NotBeNull();
        compiled.OpenRosaXml.Should().Contain("Systolic Blood Pressure").And.Contain("Unit: mm[Hg]");

        var odmDoc = XDocument.Parse(compiled.OdmXml);
        odmDoc.Root!.Name.LocalName.Should().Be("ODM");
        compiled.OdmXml.Should().Contain("IT.ACT_VS.BC_SBP");

        using var irDoc = JsonDocument.Parse(compiled.DdfIrJson);
        irDoc.RootElement.GetProperty("studyId").GetString().Should().Be("STUDY-101");
        irDoc.RootElement.GetProperty("version").GetString().Should().Be("2");
        irDoc.RootElement.GetProperty("items").GetArrayLength().Should().Be(4);
    }

    /// <summary>
    /// Each collection specification is a form of its own, and required flags, repeats, choices, dates and whole numbers
    /// reach the XForm, the ODM and the intermediate representation. Nothing is noted, because nothing is left out.
    /// </summary>
    [Fact(DisplayName = "Compile_KeepsFormsRequiredFlagsRepeatsChoicesDatesAndWholeNumbers")]
    public void CompileKeepsFormsRequiredFlagsRepeatsChoicesDatesAndWholeNumbers()
    {
        var compiled = new ProtocolFormCompiler().Compile(TwoFormDesign(new TerminologyBinding(CodeSystem, "C71148", ["SIT", "SUP"])), "S1", "1", [Positions])!;

        compiled.Notes.Should().BeEmpty();
        var form = XDocument.Parse(compiled.OpenRosaXml);
        var groups = form.Descendants(Xf + "group").ToList();
        groups.Select(g => (g.Attribute("ref")!.Value, g.Element(Xf + "label")!.Value)).Should().Equal(("/data/VS", "Vital <Signs> & Co"), ("/data/AE", "Adverse Events"));
        groups[0].Element(Xf + "repeat").Should().BeNull();
        groups[1].Element(Xf + "repeat")!.Attribute("nodeset")!.Value.Should().Be("/data/AE");
        groups[1].Element(Xf + "repeat")!.Elements(Xf + "input").Should().ContainSingle();
        form.Descendants(Xf + "bind").Select(b => (b.Attribute("nodeset")!.Value, b.Attribute("type")!.Value, b.Attribute("required")?.Value)).Should().Equal(
            ("/data/VS/VS_2eSCORE", "integer", "true()"),
            ("/data/VS/VS_2ePOS", "string", null),
            ("/data/VS/VS_2eTEMP", "decimal", null),
            ("/data/AE/AE_2eONSET", "date", "true()"));
        form.Descendants(Xf + "select1").Should().ContainSingle().Which
            .Elements(Xf + "item").Select(i => (i.Element(Xf + "value")!.Value, i.Element(Xf + "label")!.Value))
            .Should().Equal(("SIT", "Sitting"), ("SUP", "Supine"));

        var odm = XDocument.Parse(compiled.OdmXml);
        odm.Descendants(Odm + "FormDef").Select(f => (f.Attribute("OID")!.Value, f.Attribute("Repeating")!.Value)).Should().Equal(("FORM.VS", "No"), ("FORM.AE", "Yes"));
        odm.Descendants(Odm + "ItemRef").Select(r => (r.Attribute("ItemOID")!.Value, r.Attribute("Mandatory")!.Value)).Should().Equal(
            ("IT.VS.SCORE", "Yes"), ("IT.VS.POS", "No"), ("IT.VS.TEMP", "No"), ("IT.AE.ONSET", "Yes"));
        odm.Descendants(Odm + "ItemDef").Select(d => d.Attribute("DataType")!.Value).Should().Equal("integer", "string", "decimal", "date");

        using var ir = JsonDocument.Parse(compiled.DdfIrJson);
        ir.RootElement.GetProperty("forms")[1].GetProperty("repeating").GetBoolean().Should().BeTrue();
        ir.RootElement.GetProperty("items")[0].GetProperty("required").GetBoolean().Should().BeTrue();
        ir.RootElement.GetProperty("items")[1].GetProperty("codelistId").GetString().Should().Be("CL.C71148");
        ir.RootElement.TryGetProperty("notes", out _).Should().BeFalse();
        (compiled.OpenRosaXml + compiled.OdmXml + compiled.DdfIrJson).Should().NotContain(
            CodeSystem.Value.ToString(), "compiled forms name the code system and release, not this tenant's id for it");
    }

    /// <summary>The compiled ODM reads back as the same forms, required flags, repeats, choices and formats.</summary>
    [Fact(DisplayName = "Compile_OdmReadsBackAsTheSameForms")]
    public async Task CompileOdmReadsBackAsTheSameForms()
    {
        var design = TwoFormDesign(new TerminologyBinding(CodeSystem, "C71148", ["SIT", "SUP"]));
        var compiled = new ProtocolFormCompiler().Compile(design, "S1", "1", [Positions])!;
        ProtocolTerminologyCandidate? codelist = null;

        var result = await new ProtocolDesignImporterService().ImportAsync(
            new ProtocolDesignImportRequest(RawBytes: Encoding.UTF8.GetBytes(compiled.OdmXml), FileName: "compiled.xml"),
            (_, _) => ValueTask.FromResult(new ProtocolConceptResolution(DummyConcept, UsedFallbackSponsorConcept: false)),
            TestContext.Current.CancellationToken,
            (candidate, _) =>
            {
                codelist = candidate;
                return ValueTask.FromResult(new ProtocolTerminologyResolution(new TerminologyBinding(CodeSystem, "C71148")));
            });

        result.IsSuccess.Should().BeTrue(string.Join("; ", result.Problems));
        result.Design!.CollectionSpecs.Select(s => (s.Name, s.Repeating, s.Items.Count)).Should().Equal(("Vital <Signs> & Co", false, 3), ("Adverse Events", true, 1));
        result.Design.CollectionSpecs.SelectMany(s => s.Items).Select(i => (i.Prompt, i.Required, i.ExpectedKind, i.Format)).Should().Equal(
            design.CollectionSpecs.SelectMany(s => s.Items).Select(i => (i.Prompt, i.Required, i.ExpectedKind, i.Format)));
        codelist!.Entries.Select(e => (e.Code, e.Display)).Should().Equal(("SIT", "Sitting"), ("SUP", "Supine"));
    }

    /// <summary>
    /// What a form cannot show is noted on the item, once per item: a code with no label is listed by its code, and a
    /// binding whose codes are not listed takes text. The notes are kept in the intermediate representation too.
    /// </summary>
    [Fact(DisplayName = "Compile_NotesChoicesItCannotLabelOrList")]
    public void CompileNotesChoicesItCannotLabelOrList()
    {
        var compiler = new ProtocolFormCompiler();

        var unlabelled = compiler.Compile(TwoFormDesign(new TerminologyBinding(CodeSystem, "C71148", ["SIT", "ZZZ"])), "S1", "1", [Positions])!;
        unlabelled.Notes.Should().Equal(new ProtocolImportNote(
            "VS.POS",
            $"codes (ZZZ) are not in codelist 'C71148' of {KnownCodeSystems.SdtmCt} 2024-09-27; the compiled form offers them by code, and the protocol cannot be submitted for review until they are corrected."));
        XDocument.Parse(unlabelled.OpenRosaXml).Descendants(Xf + "item").Select(i => i.Element(Xf + "label")!.Value).Should().Equal("Sitting", "ZZZ");
        using (var ir = JsonDocument.Parse(unlabelled.DdfIrJson))
        {
            ir.RootElement.GetProperty("notes")[0].GetProperty("source").GetString().Should().Be("VS.POS");
        }

        var unregistered = compiler.Compile(TwoFormDesign(new TerminologyBinding(CodeSystem, "C71148", ["SIT"])), "S1", "1")!;
        unregistered.Notes.Should().Equal(new ProtocolImportNote(
            "VS.POS", "labels for codes (SIT) of codelist 'C71148' are not registered; the compiled form shows the codes."));

        var unknown = compiler.Compile(TwoFormDesign(new TerminologyBinding(CodeSystem, "C71148")), "S1", "1")!;
        unknown.Notes.Should().ContainSingle().Which.Message.Should().StartWith("choices come from codelist 'C71148' and are not listed; the compiled form takes text");
        XDocument.Parse(unknown.OpenRosaXml).Descendants(Xf + "select1").Should().BeEmpty();

        var wholeRelease = compiler.Compile(
            TwoFormDesign(new TerminologyBinding(CodeSystem)), "S1", "1", [new ProtocolFormCodelist(CodeSystem, null, "https://www.meddra.org", "27.1", [])])!;
        wholeRelease.Notes.Should().ContainSingle().Which.Message.Should().StartWith("choices come from the whole release 27.1 of https://www.meddra.org");
        XDocument.Parse(wholeRelease.OdmXml).Descendants(Odm + "ExternalCodeList").Should().ContainSingle()
            .Which.Attribute("Version")!.Value.Should().Be("27.1");
    }

    /// <summary>Items that restrict one codelist to different codes get a codelist each; items with the same binding share one.</summary>
    [Fact(DisplayName = "Compile_SeparatesDifferentSubsetsOfOneCodelist")]
    public void CompileSeparatesDifferentSubsetsOfOneCodelist()
    {
        CollectionItem Item(string id, params string[] codes) => new(id, DummyConcept, Terminology: new TerminologyBinding(CodeSystem, "C71148", codes));
        var design = new ProtocolDesign
        {
            Title = "Subsets",
            CollectionSpecs = [new CollectionSpec("F", "Form", [Item("A", "SIT"), Item("B", "SIT", "SUP"), Item("C", "SIT")])],
        };

        var odm = XDocument.Parse(new ProtocolFormCompiler().Compile(design, "S1", "1", [Positions])!.OdmXml);

        odm.Descendants(Odm + "CodeListRef").Select(r => r.Attribute("CodeListOID")!.Value).Should().Equal("CL.C71148", "CL.C71148_2", "CL.C71148");
        odm.Descendants(Odm + "CodeList").Select(l => (l.Attribute("OID")!.Value, l.Elements(Odm + "CodeListItem").Count())).Should().Equal(("CL.C71148", 1), ("CL.C71148_2", 2));
    }

    /// <summary>Ids that differ only in characters an OID cannot hold still get an OID each, for the form, its group and its items.</summary>
    [Fact(DisplayName = "Compile_KeepsOidsUniqueWhenIdsSanitizeAlike")]
    public void CompileKeepsOidsUniqueWhenIdsSanitizeAlike()
    {
        var design = new ProtocolDesign
        {
            Title = "Alike",
            CollectionSpecs =
            [
                new CollectionSpec("F A", "First", [new CollectionItem("I 1", DummyConcept)]),
                new CollectionSpec("F_A", "Second", [new CollectionItem("I_1", DummyConcept)]),
            ],
        };

        var compiled = new ProtocolFormCompiler().Compile(design, "S1", "1")!;

        var odm = XDocument.Parse(compiled.OdmXml);
        string[] Oids(string element) => [.. odm.Descendants(Odm + element).Select(e => e.Attribute("OID")!.Value)];
        Oids("FormDef").Should().Equal("FORM.F_A", "FORM.F_A_2");
        Oids("ItemGroupDef").Should().Equal("IG.F_A", "IG.F_A_2");
        Oids("ItemDef").Should().Equal("IT.I_1", "IT.I_1_2");
        odm.Descendants(Odm + "ItemGroupRef").Select(r => r.Attribute("ItemGroupOID")!.Value).Should().Equal("IG.F_A", "IG.F_A_2");
        odm.Descendants(Odm + "ItemRef").Select(r => r.Attribute("ItemOID")!.Value).Should().Equal("IT.I_1", "IT.I_1_2");
    }

    private static readonly XNamespace Xf = "http://www.w3.org/2002/xforms";
    private static readonly XNamespace Odm = "http://www.cdisc.org/ns/odm/v1.3";
    private static readonly CodeSystemVersionId CodeSystem = CodeSystemVersionId.FromGuid(Guid.Parse("01960000-0000-7000-8000-000000000002"));

    private static readonly ProtocolFormCodelist Positions = new(
        CodeSystem,
        "C71148",
        KnownCodeSystems.SdtmCt,
        "2024-09-27",
        [
            new ProtocolFormCodelistOption("SUP", "Supine", "SUPINE"),
            new ProtocolFormCodelistOption("SIT", "Sitting", "SITTING"),
            new ProtocolFormCodelistOption("STA", "Standing", "STANDING"),
        ]);

    private static ProtocolDesign TwoFormDesign(TerminologyBinding position) => new()
    {
        Title = "Two forms",
        CollectionSpecs =
        [
            new CollectionSpec(
                "VS",
                "Vital <Signs> & Co",
                [
                    new CollectionItem("VS.SCORE", DummyConcept, Required: true, ValueKind: ObservationValueKind.Quantity, Prompt: "Score", Format: ItemValueFormat.WholeNumber),
                    new CollectionItem("VS.POS", DummyConcept, Terminology: position, Prompt: "Position"),
                    new CollectionItem("VS.TEMP", DummyConcept, ValueKind: ObservationValueKind.Quantity, Prompt: "Temperature"),
                ]),
            new CollectionSpec(
                "AE",
                "Adverse Events",
                [new CollectionItem("AE.ONSET", DummyConcept, Required: true, ValueKind: ObservationValueKind.DateTime, Prompt: "Onset", Format: ItemValueFormat.Date)],
                Repeating: true),
        ],
    };
}
