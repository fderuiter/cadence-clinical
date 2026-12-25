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
    private const string ExpectedManifestSha256 = "5d4040a6e9a427fafd2ad49e32a203b726a90e3abdb84c989abad9d7435311ab"; // pragma: allowlist secret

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
    /// items, required flags and versions of <c>fields.csv</c>, and an explicit note for the uncarried medical device
    /// (CAD-3268).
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
        result.Notes.Should().Contain(static n => n.Source == "medicalDevices");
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
    /// expects. Records are built per form with every item visible, as the collection evaluator exposes sibling forms
    /// on an enrollment under their item IDs.
    /// </summary>
    [Fact(DisplayName = "Arc01Package_EditVectorsFireExpectedRules")]
    public void EditVectorsFireExpectedRules()
    {
        var pack = ReadPack();
        var evaluator = new DotNetRuleEvaluator();
        var context = new RuleEvaluationContext(ValidationStage.Collection, new DateOnly(2027, 1, 30));
        var itemOf = ReadFields().ToDictionary(static f => f.Field, static f => f.Item, StringComparer.Ordinal);

        using var cases = JsonDocument.Parse(File.ReadAllText(PathOf("cases.json")));
        var edits = cases.RootElement.GetProperty("edits").EnumerateArray().ToList();
        edits.Should().HaveCount(17);
        foreach (var edit in edits)
        {
            var field = edit[0].GetString()!;
            var version = edit[2].GetInt32();
            var expected = edit[3].EnumerateArray().Select(static e => e.GetString()!).ToList();
            var values = CleanRecord(version);
            values[itemOf[field]] = edit[1].ValueKind switch
            {
                JsonValueKind.Number => RuleValue.FromNumber(edit[1].GetDecimal()),
                JsonValueKind.String => RuleValue.FromText(edit[1].GetString()),
                JsonValueKind.True => RuleValue.FromBoolean(true),
                JsonValueKind.False => RuleValue.FromBoolean(false),
                _ => RuleValue.Null,
            };

            var records = FormCodes.Select(form => new RuleRecord(form, form, values));
            var fired = evaluator.Evaluate(pack, context, records).Select(static v => v.RuleId).Distinct().Order(StringComparer.Ordinal);
            fired.Should().Equal(expected, because: $"{field}={edit[1]} at v{version}");
        }
    }

    private static Dictionary<string, RuleValue> CleanRecord(int version)
    {
        var values = new Dictionary<string, RuleValue>(StringComparer.Ordinal)
        {
            ["SCR.BC_CONSENT"] = RuleValue.FromText("Y"),
            ["SCR.BC_ELIG"] = RuleValue.FromText("Y"),
            ["SCR.BC_SCR_DT"] = RuleValue.FromText("2026-12-25"),
            ["USE.BC_USE_DT"] = RuleValue.FromText("2027-01-01"),
            ["USE.BC_MODEL"] = RuleValue.FromText("SIM-ARC-P1"),
            ["USE.BC_SERIAL"] = RuleValue.FromText("SIM-101"),
            ["USE.BC_LOT"] = RuleValue.FromText("SIM-L1"),
            ["USE.BC_APPLIED"] = RuleValue.FromText("Y"),
            ["USE.BC_SITE_CODE"] = RuleValue.FromText("EAST"),
            ["OBS.BC_OBS_DT"] = RuleValue.FromText("2027-01-30"),
            ["OBS.BC_SIGNAL"] = RuleValue.FromNumber(82m),
            ["OBS.BC_MODE"] = RuleValue.FromText("AUTO"),
            ["DEF.BC_DEF_YN"] = RuleValue.FromText("N"),
            ["AE.BC_AE_YN"] = RuleValue.FromText("N"),
            ["END.BC_END_DT"] = RuleValue.FromText("2027-03-31"),
            ["END.BC_STATUS"] = RuleValue.FromText("COMPLETE"),
            ["END.BC_RETURNED"] = RuleValue.FromText("Y"),
        };
        if (version == 2)
        {
            values["OBS.BC_QUALITY"] = RuleValue.FromText("ACCEPT");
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
