using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

using Cadence.Ddf;
using Cadence.Kernel;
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
/// Pilot slice CAD-3266 ("Rebuild the same synthetic protocol and compare outputs") DDF pipeline rebuild
/// determinism verification against the unmodified synthetic USDM 4.0.0 fixture
/// <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> (<c>SCOPE1</c>).
/// Scope: mechanics only, not device evidence.
/// Builds the fixture twice from clean state through <see cref="UsdmDesignImporter"/>,
/// <see cref="ProtocolDesignImporterService"/>, and <see cref="ProtocolFormCompiler"/>, compares the semantic
/// schedule, compiled forms/fields, import notes, and edit-check/validation outputs, and separates expected
/// unstable surrogate IDs from genuine semantic drift.
/// </summary>
public sealed class UsdmRebuildDeterminismTests
{
    /// <summary>Expected SHA-256 hex digest of the unmodified <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> fixture.</summary>
    public const string ExpectedFixtureSha256 = "718965c91a369a56b5165766ea1272d57679f1b75d861ba8f98f7952a800714d"; // pragma: allowlist secret

    private static readonly CodeSystemVersionId StableSdtmVersionId =
        CodeSystemVersionId.FromGuid(Guid.Parse("01960000-0000-7000-8000-000000003266"));

    /// <summary>
    /// Verifies that <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> is unchanged and matches its pinned SHA-256
    /// before executing clean-state rebuild determinism comparisons.
    /// </summary>
    [Fact(DisplayName = "Fixture_CdiscUsdm4Full1_MatchesPinnedSha256_ForRebuildDeterminism")]
    public async Task FixtureCdiscUsdm4Full1MatchesPinnedSha256ForRebuildDeterminism()
    {
        var bytes = await File.ReadAllBytesAsync(
            UsdmSamples.PathOf($"{UsdmSamples.CdiscExample}.json"),
            TestContext.Current.CancellationToken);

        Convert.ToHexStringLower(SHA256.HashData(bytes)).Should().Be(ExpectedFixtureSha256);
    }

    /// <summary>
    /// Builds <c>cdisc_usdm4_full_1.json</c> twice from clean state (fresh importer, service, compiler, and resolver
    /// instances per run) and proves zero semantic or serialization drift across the compiled schedule, canonical USDM
    /// JSON, <see cref="DDFStudyIR"/> JSON, OpenRosa XForms XML, CDISC ODM XML, import notes, and edit-check outputs.
    /// Also explicitly asserts the current <c>SCOPE1</c> edit-check absence gap (device checks <c>EC01–EC07</c> remain
    /// gated on <c>CAD-3265</c>).
    /// </summary>
    [Fact(DisplayName = "CleanStateDoubleRebuild_DdfPipeline_ProducesIdenticalScheduleFormsNotesAndZeroEditCheckDrift")]
    [KernelRule("K-TIME-7")]
    [KernelRule("K-PROT-3")]
    public async Task CleanStateDoubleRebuildDdfPipelineProducesIdenticalScheduleFormsNotesAndZeroEditCheckDrift()
    {
        var ct = TestContext.Current.CancellationToken;
        var rawJson = UsdmSamples.CdiscExampleJson();

        var run1 = await ExecuteCleanDdfBuildAsync(rawJson, StableSdtmVersionId, conceptSeedPrefix: "00000000-0000-7000-8000", ct);
        var run2 = await ExecuteCleanDdfBuildAsync(rawJson, StableSdtmVersionId, conceptSeedPrefix: "00000000-0000-7000-8000", ct);

        // 1. Semantic schedule comparison: epochs, visits, timing windows, assessment links, and ordering.
        AssertSemanticScheduleParity(run1.DirectDesign, run2.DirectDesign);
        AssertSemanticScheduleParity(run1.ServiceDesign, run2.ServiceDesign);

        // 2. Compiled forms and fields: byte-for-byte identity with zero normalization required.
        run2.DirectCanonicalUsdmJson.Should().Be(run1.DirectCanonicalUsdmJson);
        run2.DirectImportNotesJson.Should().Be(run1.DirectImportNotesJson);
        run2.DirectCompiledForm.FormId.Should().Be(run1.DirectCompiledForm.FormId);
        run2.DirectCompiledForm.FormHash.Should().Be(run1.DirectCompiledForm.FormHash);
        run2.DirectCompiledForm.DdfIrJson.Should().Be(run1.DirectCompiledForm.DdfIrJson);
        run2.DirectCompiledForm.OpenRosaXml.Should().Be(run1.DirectCompiledForm.OpenRosaXml);
        run2.DirectCompiledForm.OdmXml.Should().Be(run1.DirectCompiledForm.OdmXml);

        run2.ServiceCanonicalUsdmJson.Should().Be(run1.ServiceCanonicalUsdmJson);
        run2.ServiceImportNotesJson.Should().Be(run1.ServiceImportNotesJson);
        run2.ServiceCompiledForm.FormId.Should().Be(run1.ServiceCompiledForm.FormId);
        run2.ServiceCompiledForm.FormHash.Should().Be(run1.ServiceCompiledForm.FormHash);
        run2.ServiceCompiledForm.DdfIrJson.Should().Be(run1.ServiceCompiledForm.DdfIrJson);
        run2.ServiceCompiledForm.OpenRosaXml.Should().Be(run1.ServiceCompiledForm.OpenRosaXml);
        run2.ServiceCompiledForm.OdmXml.Should().Be(run1.ServiceCompiledForm.OdmXml);

        // 3. Edit-check / validation outputs: assert parity and document SCOPE1 edit-check absence gap.
        AssertEditCheckParityAndDocumentScope1Gap(run1.ServiceRulePack, run1.ServiceCompiledForm, run1.ServiceImportNotesJson);
        AssertEditCheckParityAndDocumentScope1Gap(run2.ServiceRulePack, run2.ServiceCompiledForm, run2.ServiceImportNotesJson);
    }

    /// <summary>
    /// Builds <c>cdisc_usdm4_full_1.json</c> twice from clean state with distinct environment-scoped surrogate IDs
    /// (distinct <see cref="CodeSystemVersionId"/> and <see cref="ConceptId"/> mappings) and proves that only those
    /// explicitly cataloged surrogate IDs differ in raw <c>CanonicalUsdmJson</c>, while the semantic schedule,
    /// <c>DdfIrJson</c>, <c>OpenRosaXml</c>, <c>OdmXml</c>, <c>FormHash</c>, and <c>ImportNotesJson</c> remain
    /// byte-for-byte identical without any masking.
    /// </summary>
    [Fact(DisplayName = "CleanStateDoubleRebuild_DdfPipeline_WithDistinctSurrogateIds_OnlyExpectedUnstableIdsChange")]
    [KernelRule("K-PROT-3")]
    public async Task CleanStateDoubleRebuildDdfPipelineWithDistinctSurrogateIdsOnlyExpectedUnstableIdsChange()
    {
        var ct = TestContext.Current.CancellationToken;
        var rawJson = UsdmSamples.CdiscExampleJson();

        var version1 = CodeSystemVersionId.New();
        var version2 = CodeSystemVersionId.New();
        version2.Should().NotBe(version1);

        var run1 = await ExecuteCleanDdfBuildAsync(rawJson, version1, conceptSeedPrefix: "11111111-1111-7000-8000", ct);
        var run2 = await ExecuteCleanDdfBuildAsync(rawJson, version2, conceptSeedPrefix: "22222222-2222-7000-8000", ct);

        // Expected unstable fields: raw CanonicalUsdmJson differs because surrogate ConceptId and CodeSystemVersionId differ.
        run2.DirectCanonicalUsdmJson.Should().NotBe(run1.DirectCanonicalUsdmJson);
        run2.ServiceCanonicalUsdmJson.Should().NotBe(run1.ServiceCanonicalUsdmJson);

        // Exact-value normalization of ONLY the cataloged surrogate IDs proves zero genuine drift in CanonicalUsdmJson.
        NormalizeExactSurrogates(run2.DirectCanonicalUsdmJson, run2.DirectDesign, version2)
            .Should().Be(NormalizeExactSurrogates(run1.DirectCanonicalUsdmJson, run1.DirectDesign, version1));
        NormalizeExactSurrogates(run2.ServiceCanonicalUsdmJson, run2.ServiceDesign, version2)
            .Should().Be(NormalizeExactSurrogates(run1.ServiceCanonicalUsdmJson, run1.ServiceDesign, version1));

        // Semantic schedule, compiled forms, XML/JSON artifacts, and import notes require ZERO normalization.
        AssertSemanticScheduleParity(run1.DirectDesign, run2.DirectDesign);
        AssertSemanticScheduleParity(run1.ServiceDesign, run2.ServiceDesign);

        run2.DirectImportNotesJson.Should().Be(run1.DirectImportNotesJson);
        run2.DirectCompiledForm.FormHash.Should().Be(run1.DirectCompiledForm.FormHash);
        run2.DirectCompiledForm.DdfIrJson.Should().Be(run1.DirectCompiledForm.DdfIrJson);
        run2.DirectCompiledForm.OpenRosaXml.Should().Be(run1.DirectCompiledForm.OpenRosaXml);
        run2.DirectCompiledForm.OdmXml.Should().Be(run1.DirectCompiledForm.OdmXml);

        run2.ServiceImportNotesJson.Should().Be(run1.ServiceImportNotesJson);
        run2.ServiceCompiledForm.FormHash.Should().Be(run1.ServiceCompiledForm.FormHash);
        run2.ServiceCompiledForm.DdfIrJson.Should().Be(run1.ServiceCompiledForm.DdfIrJson);
        run2.ServiceCompiledForm.OpenRosaXml.Should().Be(run1.ServiceCompiledForm.OpenRosaXml);
        run2.ServiceCompiledForm.OdmXml.Should().Be(run1.ServiceCompiledForm.OdmXml);
    }

    private static async Task<DdfRebuildSnapshot> ExecuteCleanDdfBuildAsync(
        string rawJson,
        CodeSystemVersionId sdtmVersionId,
        string conceptSeedPrefix,
        CancellationToken ct)
    {
        var directImport = await UsdmDesignImporter.ImportAsync(
            rawJson,
            (code, _) => Task.FromResult<ConceptRef?>(ConceptFor(conceptSeedPrefix, code)),
            cancellationToken: ct,
            resolveTerminology: (candidate, _) => ResolveSexCodelistAsync(candidate, sdtmVersionId));
        directImport.IsSuccess.Should().BeTrue(string.Join("; ", directImport.Problems));

        var directCompiler = new ProtocolFormCompiler();
        var directForm = directCompiler.Compile(directImport.Design!, "SCOPE1", "1");
        directForm.Should().NotBeNull();

        var serviceImporter = new ProtocolDesignImporterService();
        var serviceImport = await serviceImporter.ImportAsync(
            new ProtocolDesignImportRequest(
                RawBytes: Encoding.UTF8.GetBytes(rawJson),
                FileName: "cdisc_usdm4_full_1.json",
                Format: ProtocolImportFormat.UsdmJson,
                FallbackTitle: "SCOPE1"),
            resolveConcept: (candidate, _) =>
            {
                var code = candidate.BiomedicalConceptCode ?? candidate.StableKey;
                return ValueTask.FromResult(new ProtocolConceptResolution(
                    ConceptFor(conceptSeedPrefix, code),
                    UsedFallbackSponsorConcept: false));
            },
            cancellationToken: ct,
            resolveTerminology: (candidate, _) => ResolveSexCodelistAsync(candidate, sdtmVersionId));
        serviceImport.IsSuccess.Should().BeTrue(string.Join("; ", serviceImport.Problems));

        var serviceCompiler = new ProtocolFormCompiler();
        var serviceForm = serviceCompiler.Compile(serviceImport.Design!, "SCOPE1", "1");
        serviceForm.Should().NotBeNull();

        return new DdfRebuildSnapshot(
            DirectDesign: directImport.Design!,
            DirectCanonicalUsdmJson: ProtocolDesignDocument.Write(directImport.Design!),
            DirectImportNotesJson: JsonSerializer.Serialize(directImport.Notes),
            DirectCompiledForm: directForm!,
            ServiceDesign: serviceImport.Design!,
            ServiceCanonicalUsdmJson: ProtocolDesignDocument.Write(serviceImport.Design!),
            ServiceImportNotesJson: JsonSerializer.Serialize(serviceImport.Notes),
            ServiceCompiledForm: serviceForm!,
            ServiceRulePack: serviceImport.RulePack);
    }

    private static void AssertSemanticScheduleParity(ProtocolDesign first, ProtocolDesign second)
    {
        second.Epochs.Should().Equal(first.Epochs);

        var plan1 = ExpectedSchedule.Plan(first);
        var plan2 = ExpectedSchedule.Plan(second);
        plan1.Should().HaveCount(6);
        plan2.Should().Equal(plan1);

        second.PlannedActivities.Should().HaveCount(first.PlannedActivities.Count);
        for (int i = 0; i < first.PlannedActivities.Count; i++)
        {
            var a1 = first.PlannedActivities[i];
            var a2 = second.PlannedActivities[i];
            a2.Id.Should().Be(a1.Id);
            a2.Name.Should().Be(a1.Name);
            a2.EpochId.Should().Be(a1.EpochId);
            a2.Timing.Should().Be(a1.Timing);
            a2.Locations.Should().Equal(a1.Locations);
            a2.CollectionSpecIds.Should().Equal(a1.CollectionSpecIds);
        }

        var matrix1 = ScheduleOfActivities.Compile(first);
        var matrix2 = ScheduleOfActivities.Compile(second);
        matrix2.Columns.Should().HaveCount(matrix1.Columns.Count);
        for (int i = 0; i < matrix1.Columns.Count; i++)
        {
            var c1 = matrix1.Columns[i];
            var c2 = matrix2.Columns[i];
            c2.ActivityId.Should().Be(c1.ActivityId);
            c2.Name.Should().Be(c1.Name);
            c2.EpochId.Should().Be(c1.EpochId);
            c2.StudyDay.Should().Be(c1.StudyDay);
            c2.WindowBefore.Should().Be(c1.WindowBefore);
            c2.WindowAfter.Should().Be(c1.WindowAfter);
            c2.Repeating.Should().Be(c1.Repeating);
            c2.Locations.Should().Equal(c1.Locations);
            c2.Footnotes.Should().Equal(c1.Footnotes);
        }

        matrix2.Footnotes.Should().Equal(matrix1.Footnotes);
        matrix2.Rows.Should().HaveCount(matrix1.Rows.Count);
        for (int i = 0; i < matrix1.Rows.Count; i++)
        {
            var r1 = matrix1.Rows[i];
            var r2 = matrix2.Rows[i];
            r2.CollectionSpecId.Should().Be(r1.CollectionSpecId);
            r2.Name.Should().Be(r1.Name);
            r2.Frequency.Should().Be(r1.Frequency);
            r2.Columns.Should().Equal(r1.Columns);
            r2.ItemIds.Should().Equal(r1.ItemIds);
        }
    }

    private static void AssertEditCheckParityAndDocumentScope1Gap(
        ImportedRulePack? rulePack,
        CompiledProtocolForm compiledForm,
        string importNotesJson)
    {
        // Known gap: USDM import does not emit edit-check rules for SCOPE1 (RulePack is null; device checks EC01-EC07 wait for CAD-3265).
        rulePack.Should().BeNull(
            "known gap: UsdmDesignImporter/ProtocolDesignImporterService does not emit edit-check RulePacks for SCOPE1 USDM JSON");

        var xformsDoc = XDocument.Parse(compiledForm.OpenRosaXml);
        XNamespace xf = "http://www.w3.org/2002/xforms";
        XNamespace jr = "http://openrosa.org/javarosa";
        XNamespace or = "http://openrosa.org/xforms";
        var binds = xformsDoc.Descendants(xf + "bind").ToList();
        binds.Should().HaveCount(7);
        binds.Should().OnlyContain(b =>
            b.Attribute("relevant") == null
            && b.Attribute("constraint") == null
            && b.Attribute(jr + "constraintMsg") == null
            && b.Attribute(or + "severity") == null
            && b.Attribute(or + "code") == null,
            "known gap: SCOPE1 produces zero OpenRosa edit-check/relevancy bindings");

        var odmDoc = XDocument.Parse(compiledForm.OdmXml);
        XNamespace odm = "http://www.cdisc.org/ns/odm/v1.3";
        odmDoc.Descendants(odm + "Alias")
            .Where(a => a.Attribute("Context")?.Value is "relevant" or "constraint")
            .Should().BeEmpty("known gap: SCOPE1 produces zero ODM relevant/constraint Alias elements");

        importNotesJson.Should().Contain("conditions and conditional collection rules are not carried by the protocol design.");
    }

    private static string NormalizeExactSurrogates(
        string canonicalUsdmJson,
        ProtocolDesign design,
        CodeSystemVersionId versionId)
    {
        var normalized = canonicalUsdmJson.Replace(
            versionId.Value.ToString("D"),
            "<CODE_SYSTEM_VERSION_ID>",
            StringComparison.OrdinalIgnoreCase);

        var distinctConcepts = design.CollectionSpecs
            .SelectMany(static s => s.Items)
            .Select(static i => (ItemId: i.Id, ConceptGuid: i.Concept.ConceptId.Value.ToString("D")))
            .GroupBy(static x => x.ConceptGuid, StringComparer.OrdinalIgnoreCase)
            .OrderBy(static g => g.Min(x => x.ItemId), StringComparer.Ordinal)
            .ToList();

        for (int i = 0; i < distinctConcepts.Count; i++)
        {
            normalized = normalized.Replace(
                distinctConcepts[i].Key,
                $"<CONCEPT_ID_{i + 1}>",
                StringComparison.OrdinalIgnoreCase);
        }

        return normalized;
    }

    private static ValueTask<ProtocolTerminologyResolution> ResolveSexCodelistAsync(
        ProtocolTerminologyCandidate candidate,
        CodeSystemVersionId versionId)
    {
        candidate.PropertyCode.Should().Be("C28421");
        string[] allowed = [.. candidate.Entries.Select(static e => e.Code).OrderBy(static c => c, StringComparer.Ordinal)];
        return ValueTask.FromResult(new ProtocolTerminologyResolution(
            new TerminologyBinding(versionId, "C66731", allowed),
            Note: "Resolved C28421 to C66731 subset for CAD-3266 rebuild determinism verification."));
    }

    private static ConceptRef ConceptFor(string seedPrefix, string code)
    {
        var digits = code.Length > 1 && char.IsLetter(code[0]) ? code[1..] : code;
        var hex = new string([.. digits.Where(Uri.IsHexDigit)]).PadLeft(12, '0');
        if (hex.Length > 12)
        {
            hex = hex[^12..];
        }

        return new ConceptRef(new ConceptId(Guid.Parse($"{seedPrefix}-{hex}")), 1);
    }

    private sealed record DdfRebuildSnapshot(
        ProtocolDesign DirectDesign,
        string DirectCanonicalUsdmJson,
        string DirectImportNotesJson,
        CompiledProtocolForm DirectCompiledForm,
        ProtocolDesign ServiceDesign,
        string ServiceCanonicalUsdmJson,
        string ServiceImportNotesJson,
        CompiledProtocolForm ServiceCompiledForm,
        ImportedRulePack? ServiceRulePack);
}
