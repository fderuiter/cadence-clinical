using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol.Design;
using Cadence.Products.Blueprint.Compiler;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Testing;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Blueprint.UnitTests;

/// <summary>
/// Pilot slice CAD-3264 ("Verify form and field mappings for one device-study visit") Blueprint compilation pipeline
/// verification for Screening (<c>E1</c> / <c>Encounter_1</c> / <c>ScheduledActivityInstance_1</c>) against the
/// unmodified synthetic USDM 4.0.0 fixture <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> (<c>SCOPE1</c>).
/// Scope: mechanics only, not device evidence.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BlueprintFormFieldMappingExpectationsTests
{
    /// <summary>Expected SHA-256 hex digest of the unmodified <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> fixture.</summary>
    public const string ExpectedFixtureSha256 = "718965c91a369a56b5165766ea1272d57679f1b75d861ba8f98f7952a800714d"; // pragma: allowlist secret

    private static readonly ExpectedBlueprintE1Field[] ExpectedE1Fields =
    [
        new(
            SpecId: "Activity_1",
            ItemId: "Activity_1.BiomedicalConcept_1",
            OdmOid: "IT.Activity_1.BiomedicalConcept_1",
            ElementName: "Activity_1_2eBiomedicalConcept_1",
            EnrichedPrompt: "Subject Age",
            ValueKind: ObservationValueKind.Quantity,
            CompiledType: "decimal",
            Unit: null,
            Required: true,
            CodelistGroup: null,
            AllowedCodes: null),
        new(
            SpecId: "Activity_1",
            ItemId: "Activity_1.BiomedicalConcept_2",
            OdmOid: "IT.Activity_1.BiomedicalConcept_2",
            ElementName: "Activity_1_2eBiomedicalConcept_2",
            EnrichedPrompt: "Sex",
            ValueKind: ObservationValueKind.Coded,
            CompiledType: "string",
            Unit: null,
            Required: true,
            CodelistGroup: "C66731",
            AllowedCodes: ["C16576", "C20197"]),
        new(
            SpecId: "Activity_1",
            ItemId: "Activity_1.BiomedicalConcept_3",
            OdmOid: "IT.Activity_1.BiomedicalConcept_3",
            ElementName: "Activity_1_2eBiomedicalConcept_3",
            EnrichedPrompt: "Race",
            ValueKind: ObservationValueKind.Text,
            CompiledType: "string",
            Unit: null,
            Required: true,
            CodelistGroup: null,
            AllowedCodes: null),
        new(
            SpecId: "Activity_1",
            ItemId: "Activity_1.BiomedicalConcept_4",
            OdmOid: "IT.Activity_1.BiomedicalConcept_4",
            ElementName: "Activity_1_2eBiomedicalConcept_4",
            EnrichedPrompt: "Weight",
            ValueKind: ObservationValueKind.Quantity,
            CompiledType: "decimal",
            Unit: null,
            Required: true,
            CodelistGroup: null,
            AllowedCodes: null),
        new(
            SpecId: "Activity_3",
            ItemId: "Activity_3.BiomedicalConcept_5",
            OdmOid: "IT.Activity_3.BiomedicalConcept_5",
            ElementName: "Activity_3_2eBiomedicalConcept_5",
            EnrichedPrompt: "Weight",
            ValueKind: ObservationValueKind.Quantity,
            CompiledType: "decimal",
            Unit: null,
            Required: true,
            CodelistGroup: null,
            AllowedCodes: null),
    ];

    /// <summary>
    /// Compiles <c>cdisc_usdm4_full_1.json</c> through <see cref="BlueprintCompilerService.CompileProtocolAsync"/> with
    /// seeded CDISC SDTM CT <c>2024-09-27</c> (<c>C66731</c> Sex) and verifies persisted canonical <see cref="ProtocolDesign"/>,
    /// <see cref="DDFStudyIR"/> JSON, OpenRosa XForms XML, CDISC ODM XML, and <c>ImportNotes</c> for Screening (<c>E1</c>).
    /// </summary>
    [Fact]
    [KernelRule("K-PROT-3")]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task CompileProtocol_CdiscUsdm4Full1_PersistsExpectedE1FormFieldMappingsAndGapNotes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new SeededSdtmConceptRegistry();
        var (compiler, db) = CreateSut(registry);
        await using var dbScope = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
        CodeSystemId systemId = CodeSystemId.New();
        CodeSystemVersionId versionId = CodeSystemVersionId.New();

        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(systemId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open),
            new CodeSystemVersionView(
                versionId,
                systemId,
                KnownCodeSystems.SdtmCt,
                "2024-09-27",
                new DateOnly(2024, 9, 27),
                LicenseClass.Open,
                "sha256:sdtm-2024-09-27",
                4),
            [
                new CodeSystemEntryView(versionId, "C16576", "Female", "C66731", "F", null, []),
                new CodeSystemEntryView(versionId, "C17998", "Unknown", "C66731", "U", null, []),
                new CodeSystemEntryView(versionId, "C20197", "Male", "C66731", "M", null, []),
                new CodeSystemEntryView(versionId, "C45908", "Intersex", "C66731", "INTERSEX", null, []),
            ]);

        string fixturePath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..", "tests", "fixtures", "usdm", "cdisc_usdm4_full_1.json"));
        byte[] fixtureBytes = await File.ReadAllBytesAsync(fixturePath, ct);
        Convert.ToHexStringLower(SHA256.HashData(fixtureBytes)).Should().Be(ExpectedFixtureSha256);
        string rawFixtureJson = await File.ReadAllTextAsync(fixturePath, ct);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(
                tenant,
                study,
                "v1.0-cad-3264",
                rawFixtureJson,
                [],
                [],
                "CAD-3264 E1 form and field mapping verification",
                "usdm_json",
                "cdisc_usdm4_full_1.json"),
            ct);

        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        ProtocolDesign design = ProtocolDesignDocument.Read(record.CanonicalUsdmJson).Design!;

        // 1. Canonical ProtocolDesign E1 forms & fields.
        var e1 = design.PlannedActivities.Single(a => a.Id == "ScheduledActivityInstance_1");
        e1.Name.Should().Be("E1");
        e1.CollectionSpecIds.Should().Equal("Activity_1", "Activity_2", "Activity_3");

        var specsById = design.CollectionSpecs.ToDictionary(s => s.Id, StringComparer.Ordinal);
        specsById["Activity_1"].Items.Should().HaveCount(4);
        specsById["Activity_2"].Items.Should().BeEmpty("Activity_2 definedProcedures do not materialize CollectionItems");
        specsById["Activity_3"].Items.Should().HaveCount(1);

        // 2. Persisted compiled DDF-IR JSON, OpenRosa XForms XML, and CDISC ODM XML.
        record.DdfIrJson.Should().NotBeNullOrWhiteSpace();
        record.OpenRosaXml.Should().NotBeNullOrWhiteSpace();
        record.OdmXml.Should().NotBeNullOrWhiteSpace();

        using var irDoc = JsonDocument.Parse(record.DdfIrJson!);
        var irItemsByOid = irDoc.RootElement.GetProperty("items")
            .EnumerateArray()
            .ToDictionary(i => i.GetProperty("id").GetString()!, StringComparer.Ordinal);
        irItemsByOid.Should().HaveCount(7, "E1 has 5 items and E5's Activity_4 has 2");
        irDoc.RootElement.GetProperty("forms").EnumerateArray().Select(f => f.GetProperty("id").GetString())
            .Should().Equal("FORM.Activity_1", "FORM.Activity_3", "FORM.Activity_4");

        var xformsDoc = XDocument.Parse(record.OpenRosaXml!);
        XNamespace xf = "http://www.w3.org/2002/xforms";
        var bindsByNodeset = xformsDoc.Descendants(xf + "bind")
            .ToDictionary(b => b.Attribute("nodeset")!.Value, StringComparer.Ordinal);
        var controlsByRef = xformsDoc.Descendants(xf + "input").Concat(xformsDoc.Descendants(xf + "select1"))
            .ToDictionary(i => i.Attribute("ref")!.Value, StringComparer.Ordinal);

        var odmDoc = XDocument.Parse(record.OdmXml!);
        XNamespace odm = "http://www.cdisc.org/ns/odm/v1.3";
        var itemDefsByOid = odmDoc.Descendants(odm + "ItemDef")
            .ToDictionary(d => d.Attribute("OID")!.Value, StringComparer.Ordinal);

        foreach (var expected in ExpectedE1Fields)
        {
            var item = specsById[expected.SpecId].Items.Single(i => i.Id == expected.ItemId);
            item.Prompt.Should().Be(expected.EnrichedPrompt);
            item.ValueKind.Should().Be(expected.ValueKind);
            item.Unit.Should().Be(expected.Unit);
            item.Required.Should().Be(expected.Required);
            item.Purpose.Should().BeNull();

            if (expected.CodelistGroup is not null)
            {
                item.Terminology.Should().NotBeNull();
                item.Terminology!.CodeSystemVersionId.Should().Be(versionId);
                item.Terminology.Codelist.Should().Be(expected.CodelistGroup);
                item.Terminology.AllowedCodes.Should().Equal(expected.AllowedCodes);
            }
            else
            {
                item.Terminology.Should().BeNull();
            }

            irItemsByOid.Should().ContainKey(expected.OdmOid);
            var irItem = irItemsByOid[expected.OdmOid];
            irItem.GetProperty("name").GetString().Should().Be(expected.ElementName);
            irItem.GetProperty("type").GetString().Should().Be(expected.CompiledType);
            irItem.GetProperty("localizations")[0].GetProperty("label").GetString().Should().Be(expected.EnrichedPrompt);
            irItem.GetProperty("localizations")[0].TryGetProperty("hint", out _).Should().BeFalse();

            var nodeset = $"/data/{expected.SpecId}/{expected.ElementName}";
            bindsByNodeset[nodeset].Attribute("type")!.Value.Should().Be(expected.CompiledType);
            bindsByNodeset[nodeset].Attribute("required")!.Value.Should().Be("true()");
            controlsByRef[nodeset].Element(xf + "label")!.Value.Should().Be(expected.EnrichedPrompt);

            itemDefsByOid[expected.OdmOid].Attribute("Name")!.Value.Should().Be(expected.ElementName);
            itemDefsByOid[expected.OdmOid].Attribute("DataType")!.Value.Should().Be(expected.CompiledType);
        }

        // 3. Persisted ImportNotes verify pinned CDISC CT mapping and reported gaps.
        compiled.ImportNotes.Should().NotBeNull();
        compiled.ImportNotes!.Should().Contain(
        [
            "Activity_1.BiomedicalConcept_1: qualifier properties (Age Unit, Collection Date Time) are not carried; ADR-2473 keeps one item per Biomedical Concept.",
            "Activity_1.BiomedicalConcept_2: Resolved CDISC CT codelist 'C66731' (Sex) for BC property 'Sex' (C28421) via pinned mapping DM.SEX -> C66731 (CDISC SDTMIG v3.4 / CDASHIG v2.3).",
            "Activity_1.BiomedicalConcept_2: qualifier properties (Collection Date Time) are not carried; ADR-2473 keeps one item per Biomedical Concept.",
            "Activity_1.BiomedicalConcept_3: qualifier properties (Collection Date Time) are not carried; ADR-2473 keeps one item per Biomedical Concept.",
            "Activity_1.BiomedicalConcept_4: qualifier properties (VSTESTCD, VSORRESU, VSDTC) are not carried; ADR-2473 keeps one item per Biomedical Concept.",
            "Activity_3.BiomedicalConcept_5: qualifier properties (VSTESTCD, VSORRESU, VSDTC) are not carried; ADR-2473 keeps one item per Biomedical Concept.",
            "activities: USDM does not say why data is collected; items have no purpose until an author adds one (K-PROT-3).",
            "conditions: conditions and conditional collection rules are not carried by the protocol design.",
        ]);

        compiled.ImportNotes!.Where(n => n.StartsWith("Activity_2:", StringComparison.Ordinal)).Should().Equal(
            "Activity_2: definedProcedures (2: Stress procedure, 6MWT) are not carried by the protocol design; only Biomedical Concepts become items.",
            "Activity_2: form 'Procedures' has no items, so it is not in the compiled forms.");

        // 4. Sex is a choice of the two allowed codes, bound to C66731 at the pinned release (CAD-3358).
        var sex = xformsDoc.Descendants(xf + "select1").Should().ContainSingle().Which;
        sex.Attribute("ref")!.Value.Should().Be("/data/Activity_1/Activity_1_2eBiomedicalConcept_2");
        sex.Elements(xf + "item").Select(i => (i.Element(xf + "value")!.Value, i.Element(xf + "label")!.Value))
            .Should().Equal(("C16576", "Female"), ("C20197", "Male"));
        var codelist = irDoc.RootElement.GetProperty("codelists").EnumerateArray().Should().ContainSingle().Which;
        codelist.GetProperty("codelist").GetString().Should().Be("C66731");
        codelist.GetProperty("systemUri").GetString().Should().Be(KnownCodeSystems.SdtmCt);
        codelist.GetProperty("version").GetString().Should().Be("2024-09-27");
        odmDoc.Descendants(odm + "CodeList").Should().ContainSingle()
            .Which.Elements(odm + "CodeListItem").Select(i => i.Attribute("CodedValue")!.Value).Should().Equal("C16576", "C20197");
    }

    /// <summary>
    /// Compiles the ARC-01 device study through the same entry point: its six forms, required flags, choices, dates and
    /// one whole number reach every compiled output, from terminology that this compile staged (CAD-3358).
    /// </summary>
    [Fact]
    [KernelRule("K-PROT-3")]
    [KernelRule("K-TRUTH-1")]
    public async Task CompileProtocol_Arc01V2_KeepsFormsRequiredFlagsChoicesDatesAndWholeNumber()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, db) = CreateSut(new SeededSdtmConceptRegistry());
        await using var dbScope = db;
        ClinicalTenantId tenant = ClinicalTenantId.New();
        string fixturePath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..", "tests", "fixtures", "usdm", "arc01", "ARC-01-v2.json"));

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(
                tenant, ClinicalStudyId.New(), "v2", await File.ReadAllTextAsync(fixturePath, ct), [], [], "CAD-3358 ARC-01 compile", "usdm_json", "ARC-01-v2.json"),
            ct);

        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        XNamespace xf = "http://www.w3.org/2002/xforms";
        XNamespace odm = "http://www.cdisc.org/ns/odm/v1.3";
        var xforms = XDocument.Parse(record.OpenRosaXml!);
        var odmDoc = XDocument.Parse(record.OdmXml!);
        string[] forms = ["SCR", "USE", "OBS", "DEF", "AE", "END"];

        xforms.Descendants(xf + "group").Select(g => g.Attribute("ref")!.Value).Should().Equal(forms.Select(f => $"/data/{f}"));
        odmDoc.Descendants(odm + "FormDef").Select(f => f.Attribute("OID")!.Value).Should().Equal(forms.Select(f => $"FORM.{f}"));

        var binds = xforms.Descendants(xf + "bind").ToList();
        binds.Should().HaveCount(25);
        binds.Count(b => b.Attribute("required")?.Value == "true()").Should().Be(18);
        odmDoc.Descendants(odm + "ItemRef").Count(r => r.Attribute("Mandatory")!.Value == "Yes").Should().Be(18);
        binds.Count(b => b.Attribute("type")!.Value == "date").Should().Be(5);
        binds.Should().NotContain(b => b.Attribute("type")!.Value == "dateTime");
        binds.Should().ContainSingle(b => b.Attribute("type")!.Value == "integer")
            .Which.Attribute("nodeset")!.Value.Should().Be("/data/OBS/OBS_2eBC_SIGNAL");
        odmDoc.Descendants(odm + "ItemDef").Single(i => i.Attribute("OID")!.Value == "IT.OBS.BC_SIGNAL")
            .Attribute("DataType")!.Value.Should().Be("integer");

        xforms.Descendants(xf + "select1").Should().HaveCount(14);
        odmDoc.Descendants(odm + "CodeList").Should().HaveCount(14);
        xforms.Descendants(xf + "select1").Single(s => s.Attribute("ref")!.Value == "/data/OBS/OBS_2eBC_MODE")
            .Elements(xf + "item").Select(i => i.Element(xf + "value")!.Value).Should().Equal("AUTO", "MANUAL");
        compiled.ImportNotes.Should().NotContain(n => n.Contains("compiled form", StringComparison.Ordinal), "nothing of ARC-01's forms is left out");

        ProtocolDesign design = ProtocolDesignDocument.Read(record.CanonicalUsdmJson).Design!;
        design.CollectionSpecs.SelectMany(s => s.Items).Single(i => i.Id == "OBS.BC_SIGNAL").Format.Should().Be(ItemValueFormat.WholeNumber);
    }

    private static (BlueprintCompilerService Compiler, BlueprintDbContext Db) CreateSut(IConceptRegistry conceptRegistry)
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        DbContextOptions<BlueprintDbContext> dbOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseInMemoryDatabase($"blueprint-form-field-expectations-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new BlueprintDbContext(dbOptions);

        IGxPMerkleAuditService<BlueprintDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BlueprintDbContext>>();
        var compiler = new BlueprintCompilerService(
            db,
            clock,
            audit,
            AlwaysWritableClinicalLock.Instance,
            new ProtocolDesignImporterService(),
            new ProtocolFormCompiler(),
            conceptRegistry);
        return (compiler, db);
    }

    private static GxPCallerContext DesignerCaller(ClinicalTenantId tenantKey) =>
        new(
            "designer-cad-3264",
            tenantKey,
            new HashSet<string>(["sponsor_designer"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    private sealed record ExpectedBlueprintE1Field(
        string SpecId,
        string ItemId,
        string OdmOid,
        string ElementName,
        string EnrichedPrompt,
        ObservationValueKind ValueKind,
        string CompiledType,
        string? Unit,
        bool Required,
        string? CodelistGroup,
        string[]? AllowedCodes);

    private sealed class SeededSdtmConceptRegistry : IConceptRegistry
    {
        private readonly List<(TenantId Tenant, CodeSystemView System)> _systems = [];
        private readonly List<(TenantId Tenant, CodeSystemVersionView Version, IReadOnlyList<CodeSystemEntryView> Entries)> _versions = [];

        public void SeedVersion(
            TenantId tenant,
            CodeSystemView system,
            CodeSystemVersionView version,
            IReadOnlyList<CodeSystemEntryView> entries)
        {
            _systems.Add((tenant, system));
            _versions.Add((tenant, version, entries));
        }

        public Task<ConceptVersionView?> ResolveAsync(TenantId tenant, ConceptRef concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<ConceptVersionView?> GetCurrentAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<ConceptVersionView?> FindBiomedicalConceptAsync(TenantId tenant, string cdiscConceptCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<CodeSystemView?> FindCodeSystemAsync(TenantId tenant, string codeSystemUri, CancellationToken cancellationToken = default) =>
            Task.FromResult(_systems
                .Where(s => s.Tenant == tenant && string.Equals(s.System.Uri, codeSystemUri, StringComparison.Ordinal))
                .Select(static s => s.System)
                .FirstOrDefault());

        public Task<CodeSystemVersionView?> GetCodeSystemVersionAsync(TenantId tenant, CodeSystemVersionId versionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_versions
                .Where(v => v.Tenant == tenant && v.Version.Id == versionId)
                .Select(static v => v.Version)
                .FirstOrDefault());

        public Task<CodeSystemVersionView?> FindCodeSystemVersionAsync(TenantId tenant, string codeSystemUri, string version, CancellationToken cancellationToken = default) =>
            Task.FromResult(_versions
                .Where(v => v.Tenant == tenant
                    && string.Equals(v.Version.CodeSystemUri, codeSystemUri, StringComparison.Ordinal)
                    && string.Equals(v.Version.Version, version, StringComparison.Ordinal))
                .Select(static v => v.Version)
                .FirstOrDefault());

        public Task<IReadOnlyList<CodeSystemEntryView>> LookupAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default)
        {
            var match = _versions.FirstOrDefault(v => v.Tenant == tenant && v.Version.Id == coding.CodeSystemVersionId);
            return Task.FromResult<IReadOnlyList<CodeSystemEntryView>>(
                match.Entries is null
                    ? []
                    : match.Entries.Where(e => string.Equals(e.Code, coding.Code, StringComparison.Ordinal)).ToList());
        }

        public Task<IReadOnlyList<CodeSystemEntryView>> GetGroupAsync(TenantId tenant, CodeSystemVersionId version, string groupCode, CancellationToken cancellationToken = default)
        {
            var match = _versions.FirstOrDefault(v => v.Tenant == tenant && v.Version.Id == version);
            return Task.FromResult<IReadOnlyList<CodeSystemEntryView>>(
                match.Entries is null
                    ? []
                    : match.Entries.Where(e => string.Equals(e.GroupCode, groupCode, StringComparison.Ordinal)).ToList());
        }

        public Task<IReadOnlyList<ConceptMappingView>> ResolveCodingAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConceptMappingView>>([]);

        public Task<IReadOnlyList<ConceptMappingView>> GetMappingsAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConceptMappingView>>([]);
    }
}
