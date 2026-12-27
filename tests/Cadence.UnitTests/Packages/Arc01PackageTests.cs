using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Validation;
using Cadence.Rules.Evaluation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Offline checks for the synthetic ARC-01 device-study package in <c>tests/fixtures/usdm/arc01</c> (CAD-3260 pilot
/// fixture, CAD-3265 edit-check input). They pin the package bytes, import both USDM wrappers with
/// <see cref="UsdmDesignImporter"/> and compare the design with <c>fields.csv</c> and <c>cases.json</c>, and run
/// <c>arc01-edit-checks.rulepack.json</c> through <see cref="DotNetRuleEvaluator"/> against the package's edit vectors.
/// They prove the fixture is internally consistent with Cadence's importer and rule language; they are not a backed
/// run, Folio evidence or pilot acceptance.
/// </summary>
public sealed class Arc01PackageTests
{
    /// <summary>Expected SHA-256 of <c>SHA256SUMS</c>, so the manifest and the files cannot change together unnoticed.</summary>
    private const string ExpectedManifestSha256 = "27a14f7d3b33b34f9601cbd33f4d3cbd08591dfcfc80b0500084437f8018fe22"; // pragma: allowlist secret

    private static readonly string[] FormCodes = ["SCR", "USE", "OBS", "DEF", "AE", "END"];

    private static readonly (string Id, int Day, int Window1, int Window2)[] ExpectedVisits =
    [
        ("SI_E1", -7, 3, 3),
        ("SI_E2", 1, 0, 0),
        ("SI_E3", 7, 1, 1),
        ("SI_E4", 30, 3, 2),
        ("SI_E5", 90, 7, 7),
    ];

    /// <summary>Every file listed in <c>SHA256SUMS</c> matches its digest, and the manifest itself is pinned.</summary>
    [Fact(DisplayName = "Arc01Package_FilesMatchPinnedSha256Sums")]
    public async Task FilesMatchPinnedSha256Sums()
    {
        var manifestBytes = await File.ReadAllBytesAsync(PathOf("SHA256SUMS"), TestContext.Current.CancellationToken);
        Convert.ToHexStringLower(SHA256.HashData(manifestBytes)).Should().Be(ExpectedManifestSha256);

        var entries = Encoding.UTF8.GetString(manifestBytes)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => line.Split("  ", 2))
            .ToList();
        entries.Should().HaveCount(9);
        foreach (var entry in entries)
        {
            var bytes = await File.ReadAllBytesAsync(PathOf(entry[1]), TestContext.Current.CancellationToken);
            Convert.ToHexStringLower(SHA256.HashData(bytes)).Should().Be(entry[0], because: entry[1]);
        }
    }

    /// <summary>
    /// Both wrappers import with no problems: one design with the six forms and five visits of <c>cases.json</c>, the
    /// items, required flags and versions of <c>fields.csv</c>, and explicit notes for the uncarried medical device
    /// (CAD-3268) and the timeline's entry condition and exits (CAD-3357).
    /// </summary>
    /// <param name="version">The protocol version of the wrapper.</param>
    [Theory(DisplayName = "Arc01Package_WrapperImportsAsFieldsCsvDescribes")]
    [InlineData(1)]
    [InlineData(2)]
    public async Task WrapperImportsAsFieldsCsvDescribes(int version)
    {
        var result = await ImportAsync(version);

        result.Problems.Should().BeEmpty();
        result.UnmappedConcepts.Should().BeEmpty();
        var design = result.Design!;
        design.CollectionSpecs.Select(static s => s.Id).Should().Equal(FormCodes);
        design.PlannedActivities.Select(static a => a.Id).Should().Equal(ExpectedVisits.Select(static v => v.Id));
        foreach (var (activity, expected) in design.PlannedActivities.Zip(ExpectedVisits))
        {
            var window = version == 1 ? expected.Window1 : expected.Window2;
            activity.Timing.Should().Be(new ActivityTiming(expected.Day, window, window), because: expected.Id);
        }

        var fields = ReadFields().Where(f => f.Since <= version).ToList();
        fields.Should().HaveCount(version == 1 ? 24 : 25);
        var items = design.CollectionSpecs.SelectMany(static s => s.Items).ToList();
        items.Select(static i => i.Id).Should().Equal(fields.Select(static f => f.Item));
        foreach (var field in fields)
        {
            items.Single(i => i.Id == field.Item).Required.Should().Be(field.Required, because: field.Item);
        }

        items.Single(static i => i.Id == "OBS.BC_SIGNAL").ValueKind.Should().Be(ObservationValueKind.Quantity);
        items.Where(static i => i.Format is ItemValueFormat.WholeNumber).Select(static i => i.Id).Should().Equal("OBS.BC_SIGNAL");
        items.Where(static i => i.Format is ItemValueFormat.Date).Select(static i => i.Id).Should().Equal(
            "SCR.BC_SCR_DT", "USE.BC_USE_DT", "OBS.BC_OBS_DT", "AE.BC_AE_DATE", "END.BC_END_DT");
        result.Notes.Should().Contain(static n => n.Source == "medicalDevices");
        result.Notes.Where(static n => n.Source == "TL").Select(static n => n.Message).Should().Equal(
            "entryCondition 'Synthetic screening begins' is not carried by the protocol design.",
            "timeline exits (1) are not carried by the protocol design.");
        result.Notes.Should().NotContain(static n => n.Source == "encounters" || n.Source == "elements", because: "ARC-01 has no transition rules");
    }

    /// <summary>
    /// The rule pack reads with no problems and holds EC01–EC07 as Collection rules whose datasets are ARC-01 forms and
    /// whose variables are items of the design that has them (QUALITY exists only from version 2).
    /// </summary>
    [Fact(DisplayName = "Arc01Package_RulePackReadsAndNamesOnlyDesignItems")]
    public async Task RulePackReadsAndNamesOnlyDesignItems()
    {
        var pack = ReadPack();
        pack.Rules.Select(static r => r.Id).Should().Equal("EC01", "EC02", "EC03", "EC04", "EC05", "EC06", "EC07");

        var v2Items = (await ImportAsync(2)).Design!.CollectionSpecs.SelectMany(static s => s.Items).Select(static i => i.Id).ToHashSet();
        foreach (var rule in pack.Rules)
        {
            rule.Applicability.Stage.Should().Be(ValidationStage.Collection);
            FormCodes.Should().Contain(rule.Applicability.Dataset);
            v2Items.Should().Contain(rule.Applicability.Variable!);
            v2Items.Should().Contain(RuleExpressionJson.Variables(rule.Condition), because: rule.Id);
        }
    }

    /// <summary>
    /// Each edit vector in <c>cases.json</c>, applied to the package's clean P-01 record, fires exactly the rules it
    /// expects. Each form is a separate instance on one enrollment, and each record is built by
    /// <c>CollectionValidationService.BuildRuleRecord</c>,
    /// as Folio evaluates edit checks, so EC07 reads SCR across forms.
    /// </summary>
    [Fact(DisplayName = "Arc01Package_EditVectorsFireExpectedRules")]
    public async Task EditVectorsFireExpectedRules()
    {
        var itemOf = ReadFields().ToDictionary(static f => f.Field, static f => f.Item, StringComparer.Ordinal);
        using var cases = JsonDocument.Parse(await File.ReadAllTextAsync(PathOf("cases.json"), TestContext.Current.CancellationToken));
        var edits = cases.RootElement.GetProperty("edits").EnumerateArray().ToList();
        edits.Should().HaveCount(17);
        foreach (var edit in edits)
        {
            var field = edit[0].GetString()!;
            var version = edit[2].GetInt32();
            var expected = edit[3].EnumerateArray().Select(static e => e.GetString()!).ToList();
            var values = CleanValues(version);
            values[itemOf[field]] = edit[1].ValueKind switch
            {
                JsonValueKind.Number => new QuantityValue(edit[1].GetDecimal(), "1"),
                JsonValueKind.String => new TextValue(edit[1].GetString()!),
                JsonValueKind.True => new BooleanValue(true),
                JsonValueKind.False => new BooleanValue(false),
                _ => null,
            };

            var fired = await FireAsync(version, values);
            fired.Should().Equal(expected, because: $"{field}={edit[1]} at v{version}");
        }
    }

    /// <summary>
    /// EC07 reads the newest SCR form on the enrollment: a newer screening with consent N fires it even though an
    /// older screening says Y, and a newer Y/Y screening clears it.
    /// </summary>
    [Fact(DisplayName = "Arc01Package_Ec07ReadsNewestScreeningForm")]
    public async Task Ec07ReadsNewestScreeningForm()
    {
        var consentYes = CleanValues(1);
        var consentNo = new Dictionary<string, ObservationValue?>(consentYes, StringComparer.Ordinal) { ["SCR.BC_CONSENT"] = new TextValue("N") };

        (await FireAsync(1, consentNo, olderScreening: consentYes)).Should().Equal("EC07");
        (await FireAsync(1, consentYes, olderScreening: consentNo)).Should().BeEmpty();
    }

    /// <summary>
    /// EC06 compares the unit with the one assigned at the site code typed on the USE form. A wrong site code with the
    /// participant's own unit fires it. A wrong site code typed together with the other site's unit does not: the rule
    /// can't see the enrollment's actual site. That is a known limit of this synthetic rule (package README).
    /// </summary>
    [Fact(DisplayName = "Arc01Package_Ec06UsesTypedSiteCode")]
    public async Task Ec06UsesTypedSiteCode()
    {
        var wrongSite = CleanValues(1);
        wrongSite["USE.BC_SITE_CODE"] = new TextValue("WEST");
        (await FireAsync(1, wrongSite)).Should().Equal("EC06");

        var wrongSiteAndUnit = CleanValues(1);
        wrongSiteAndUnit["USE.BC_SITE_CODE"] = new TextValue("WEST");
        wrongSiteAndUnit["USE.BC_SERIAL"] = new TextValue("SIM-202");
        wrongSiteAndUnit["USE.BC_LOT"] = new TextValue("SIM-L2");
        (await FireAsync(1, wrongSiteAndUnit)).Should().BeEmpty();
    }

    private static async Task<List<string>> FireAsync(
        int version,
        Dictionary<string, ObservationValue?> values,
        Dictionary<string, ObservationValue?>? olderScreening = null)
    {
        var design = (await ImportAsync(version)).Design!;
        var enrollment = EnrollmentId.New();
        var study = StudyId.New();
        var protocolVersion = ProtocolVersionId.New();
        var openedAt = new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);

        CollectionRuleInput FormFor(CollectionSpec spec, Dictionary<string, ObservationValue?> source, DateTimeOffset at) =>
            new(
                CollectionInstanceId.New(),
                enrollment,
                study,
                protocolVersion,
                spec.Id,
                at,
                spec.Items,
                [.. spec.Items
                    .Where(i => source.TryGetValue(i.Id, out var v) && v is not null)
                    .Select(i => new CollectionRuleValue(i.Id, ObservationId.New(), source[i.Id]!))]);

        var forms = design.CollectionSpecs.Select((spec, i) => FormFor(spec, values, openedAt.AddMinutes(i))).ToList();
        if (olderScreening is not null)
        {
            var screening = design.CollectionSpecs.Single(static s => s.Id == "SCR");
            forms.Insert(0, FormFor(screening, olderScreening, openedAt.AddDays(-14)));
        }

        var pack = ReadPack();
        var context = new RuleEvaluationContext(ValidationStage.Collection, new DateOnly(2027, 1, 30));
        var records = forms.Select(f => CollectionValidationService.BuildRuleRecord(f, forms, draftOverlay: null)).ToList();
        return [.. new DotNetRuleEvaluator().Evaluate(pack, context, records).Select(static v => v.RuleId).Distinct().Order(StringComparer.Ordinal)];
    }

    private static Dictionary<string, ObservationValue?> CleanValues(int version)
    {
        var values = new Dictionary<string, ObservationValue?>(StringComparer.Ordinal)
        {
            ["SCR.BC_CONSENT"] = new TextValue("Y"),
            ["SCR.BC_ELIG"] = new TextValue("Y"),
            ["SCR.BC_SCR_DT"] = new TextValue("2026-12-25"),
            ["USE.BC_USE_DT"] = new TextValue("2027-01-01"),
            ["USE.BC_MODEL"] = new TextValue("SIM-ARC-P1"),
            ["USE.BC_SERIAL"] = new TextValue("SIM-101"),
            ["USE.BC_LOT"] = new TextValue("SIM-L1"),
            ["USE.BC_APPLIED"] = new TextValue("Y"),
            ["USE.BC_SITE_CODE"] = new TextValue("EAST"),
            ["OBS.BC_OBS_DT"] = new TextValue("2027-01-30"),
            ["OBS.BC_SIGNAL"] = new QuantityValue(82m, "1"),
            ["OBS.BC_MODE"] = new TextValue("AUTO"),
            ["DEF.BC_DEF_YN"] = new TextValue("N"),
            ["AE.BC_AE_YN"] = new TextValue("N"),
            ["END.BC_END_DT"] = new TextValue("2027-03-31"),
            ["END.BC_STATUS"] = new TextValue("COMPLETE"),
            ["END.BC_RETURNED"] = new TextValue("Y"),
        };
        if (version == 2)
        {
            values["OBS.BC_QUALITY"] = new TextValue("ACCEPT");
        }

        return values;
    }

    private static RulePack ReadPack()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(PathOf("arc01-edit-checks.rulepack.json")));
        var (pack, problems) = RulePackJson.Read(json.RootElement);
        problems.Should().BeEmpty();
        return pack!;
    }

    private static List<FieldRow> ReadFields() =>
        [.. File.ReadAllLines(PathOf("fields.csv"))
            .Skip(1)
            .Where(static line => line.Length > 0)
            .Select(static line => line.Split(','))
            .Select(static c => new FieldRow(c[1], bool.Parse(c[4]), int.Parse(c[6], System.Globalization.CultureInfo.InvariantCulture), c[8]))];

    private static Task<UsdmImportResult> ImportAsync(int version) =>
        UsdmDesignImporter.ImportAsync(
            File.ReadAllText(PathOf($"ARC-01-v{version}.json")),
            (code, _) => Task.FromResult<ConceptRef?>(ConceptFor(code)),
            cancellationToken: TestContext.Current.CancellationToken);

    private static ConceptRef ConceptFor(string code)
    {
        var hex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code)))[..12];
        return new(new ConceptId(Guid.Parse($"00000000-0000-7000-8000-{hex}")), 1);
    }

    private static string PathOf(string fileName) => UsdmSamples.PathOf(Path.Combine("arc01", fileName));

    private sealed record FieldRow(string Field, bool Required, int Since, string Item);
}
