using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

using Xunit;

namespace Cadence.Architecture.Tests;

public sealed partial class ParityLedgerGovernanceTests
{
    private static readonly string Root = ArchitectureInputs.RepositoryRoot();
    private static readonly string Specs = Path.Combine(Root, CleanRoomBaselineIntegrityTests.BaselinePath, "02-cadence-specs");
    private static readonly string Master = Path.Combine(Root, CleanRoomBaselineIntegrityTests.BaselinePath, "03-master-spec");

    private static readonly IReadOnlyDictionary<string, (string Product, string Tier)> Scopes =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["PLAT"] = ("platform", "foundation"),
            ["CORE"] = ("core", "foundation"),
            ["WORK"] = ("workspace", "foundation"),
            ["BLUE"] = ("blueprint", "tier-1"),
            ["FOLI"] = ("folio", "tier-1"),
            ["ATLA"] = ("atlas", "tier-1"),
            ["BEAC"] = ("beacon", "tier-1"),
            ["ASSU"] = ("assure", "tier-2"),
            ["ALLO"] = ("allocate", "tier-3"),
            ["VIGI"] = ("vigil", "tier-3"),
            ["LENS"] = ("lens", "tier-3"),
        };

    /// <summary>
    /// Single toggle controlling the Tier 3 (Allocate, Vigil, Lens) UI freeze.
    /// Flip to <see langword="false"/> only after Tier 1 achieves external pilot readiness.
    /// </summary>
    public static bool Tier3UiFreezeActive => true;

    private static readonly string[] ExpectedGeneratedViews =
    [
        "docs/parity/README.md",
        "docs/parity/protection-ledger.md",
        "docs/parity/01-foundation-parity-rtm.md",
        "docs/parity/02-tier1-tier2-parity-rtm.md",
        "docs/parity/03-tier3-backend-parity-rtm.md",
    ];

    private static readonly string[] ParityStatuses =
        ["Unassessed", "Implemented", "Exceeds-Benchmark", "Partial", "Missing", "Divergent", "Cadence-Unique"];
    private static readonly string[] Dispositions =
        ["Unassessed", "Verified-Complete", "Triaged-OutOfScope", "Triaged-Defer-PostV1", "Triaged-IntentionalDiverge",
         "Triaged-Accept", "Planned-ADR", "In-Progress", "Verified-CI", "Closed-RTM"];

    [Fact]
    public void EveryCanonicalRequirementHasExactlyOneWellFormedLedgerRow()
    {
        using var ledger = Open("docs/parity/parity-ledger.json");
        using var catalog = Open(Path.Combine(Master, "02-master-feature-catalog.json"));
        string[] features = catalog.RootElement.GetProperty("features").EnumerateArray()
            .Select(row => Text(row, "feature_id")).ToArray();
        string[] nfrs = Directory.EnumerateFiles(Specs, "05-nfr-and-compliance.md", SearchOption.AllDirectories)
            .SelectMany(path => NfrRow().Matches(File.ReadAllText(path)).Select(match => match.Groups[1].Value))
            .ToArray();

        Assert.Equal(649, features.Length);
        Assert.Equal(165, nfrs.Length);
        string[] expected = [.. features, .. nfrs];
        Assert.Equal(814, expected.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            ledger.RootElement.EnumerateArray().Select(row => Text(row, "id")).Order(StringComparer.Ordinal));

        foreach (JsonElement row in ledger.RootElement.EnumerateArray())
        {
            string id = Text(row, "id");
            (string product, string tier) = Scopes[id.Split('-')[0]];
            Assert.Equal(id.Split('-')[1], Text(row, "kind"));
            Assert.Equal(product, Text(row, "product"));
            Assert.Equal(tier, Text(row, "tier"));
            Assert.False(string.IsNullOrWhiteSpace(Text(row, "title")), id);
            AssertEvidenceFile(Text(row, "spec_path"));
            Assert.Contains(Text(row, "csa_risk"), new[] { "High", "Medium", "Low" });
            Assert.Contains(Text(row, "surface"), new[] { "backend", "ui", "fullstack", "ops" });
            Assert.Contains(Text(row, "parity_status"), ParityStatuses);
            Assert.Contains(Text(row, "disposition"), Dispositions);

            int total = row.GetProperty("assertions_total").GetInt32();
            Assert.InRange(row.GetProperty("assertions_passed").GetInt32(), 0, total);
            string? priority = row.GetProperty("priority").GetString();
            JsonElement score = row.GetProperty("priority_score");
            if (priority is null)
            {
                Assert.Equal(JsonValueKind.Null, score.ValueKind);
            }
            else
            {
                Assert.Contains(priority, new[] { "P0", "P1", "P2", "P3" });
                Assert.InRange(score.GetInt32(), 4, 27);
            }

            if (row.GetProperty("critical_failure").GetBoolean())
            {
                Assert.Contains(Text(row, "parity_status"), new[] { "Partial", "Divergent" });
            }
        }
    }

    [Fact]
    public void PositiveClaimsAndPreservedCapabilitiesHaveRepositoryEvidence()
    {
        using var ledger = Open("docs/parity/parity-ledger.json");
        using var protection = Open("docs/parity/protection-ledger.json");
        var protectedIds = protection.RootElement.EnumerateArray().ToDictionary(row => Text(row, "id"), StringComparer.Ordinal);

        foreach (JsonElement row in ledger.RootElement.EnumerateArray())
        {
            string status = Text(row, "parity_status");
            if (status is "Implemented" or "Exceeds-Benchmark")
            {
                Assert.False(row.GetProperty("critical_failure").GetBoolean(), Text(row, "id"));
                int total = row.GetProperty("assertions_total").GetInt32();
                Assert.True(total > 0, Text(row, "id"));
                Assert.Equal(total, row.GetProperty("assertions_passed").GetInt32());
                AssertEvidence(row);
            }

            if (status is "Exceeds-Benchmark" or "Cadence-Unique")
            {
                JsonElement preserved = protectedIds[Text(row, "id")];
                Assert.Equal(status, Text(preserved, "classification"));
                Assert.Equal(Text(row, "product"), Text(preserved, "product"));
            }
        }

        using var registry = Open("docs/adr/adr-registry.json");
        var adrIds = AdrIds(registry);
        foreach (JsonElement row in protectedIds.Values)
        {
            Assert.Contains(Text(row, "classification"), new[] { "Exceeds-Benchmark", "Cadence-Unique" });
            Assert.Contains(Text(row, "product"), Scopes.Values.Select(scope => scope.Product));
            Assert.False(string.IsNullOrWhiteSpace(Text(row, "invariant_summary")));
            Assert.False(string.IsNullOrWhiteSpace(Text(row, "regression_guard")));
            AssertEvidence(row);
            Assert.All(Strings(row, "adr_refs"), id => Assert.Contains(id, adrIds));
        }
    }

    [Fact]
    public void DivergencesAndResolvedAmbiguitiesCiteRegisteredAdrs()
    {
        using var ledger = Open("docs/parity/parity-ledger.json");
        using var ambiguities = Open("docs/parity/amb-disposition-register.json");
        using var registry = Open("docs/adr/adr-registry.json");
        var adrIds = AdrIds(registry);

        foreach (JsonElement row in ledger.RootElement.EnumerateArray())
        {
            string[] refs = Strings(row, "adr_refs");
            if (Text(row, "parity_status") == "Divergent")
            {
                Assert.True(refs.Length > 0, Text(row, "id"));
            }

            Assert.All(refs, id => Assert.Contains(id, adrIds));
        }

        JsonElement[] decisions = ambiguities.RootElement.EnumerateArray().ToArray();
        Assert.Equal(215, decisions.Length);
        Assert.Equal(215, decisions.Select(row => Text(row, "id")).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(205, decisions.Count(row => Text(row, "kind") == "AMB"));
        Assert.Equal(10, decisions.Count(row => Text(row, "kind") == "ADR"));
        foreach (JsonElement row in decisions)
        {
            string id = Text(row, "id");
            Assert.Equal(id.Split('-')[1], Text(row, "kind"));
            Assert.Equal(Scopes[id.Split('-')[0]].Product, Text(row, "product"));
            Assert.Contains(Text(row, "status"), new[] { "Unassessed", "Resolved-By-Existing-ADR", "Needs-New-ADR", "Deferred" });
            string[] refs = Strings(row, "linked_adr_ids");
            if (Text(row, "status") == "Resolved-By-Existing-ADR")
            {
                Assert.True(refs.Length > 0, id);
            }

            Assert.All(refs, adr => Assert.Contains(adr, adrIds));
        }
    }

    [Fact]
    public void TierThreeUiRemainsFrozen()
    {
        if (!Tier3UiFreezeActive)
        {
            return;
        }

        using var ledger = Open("docs/parity/parity-ledger.json");
        foreach (JsonElement row in ledger.RootElement.EnumerateArray().Where(row =>
                     Text(row, "product") is "allocate" or "vigil" or "lens"))
        {
            Assert.False(row.GetProperty("ui_allowed").GetBoolean(), Text(row, "id"));
            if (Text(row, "surface") == "ui")
            {
                Assert.Contains(Text(row, "disposition"), new[] { "Unassessed", "Triaged-Defer-PostV1", "Triaged-OutOfScope" });
            }
        }
    }

    [Fact]
    public async Task GeneratedViewsAreCurrent()
    {
        foreach (string viewPath in ExpectedGeneratedViews)
        {
            Assert.True(File.Exists(Path.Combine(Root, viewPath)), $"Missing generated parity view: {viewPath}");
        }

        // Derived markdown views are regenerated post-merge on main (.github/workflows/sync-parity-views.yml)
        // to avoid merge collisions across parallel feature PRs. Validate that the JSON ledgers render cleanly
        // by default, and enforce byte-for-byte on-disk freshness when CADENCE_ENFORCE_PARITY_VIEW_FRESHNESS is enabled.
        string? enforceFreshness = Environment.GetEnvironmentVariable("CADENCE_ENFORCE_PARITY_VIEW_FRESHNESS");
        bool strictFreshness = string.Equals(enforceFreshness, "1", StringComparison.Ordinal) ||
                               string.Equals(enforceFreshness, "true", StringComparison.OrdinalIgnoreCase);

        var start = new ProcessStartInfo("node")
        {
            WorkingDirectory = Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("scripts/generate-parity-views.mjs");
        start.ArgumentList.Add(strictFreshness ? "--check" : "--dry-run");
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Node.js.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var errors = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        Assert.True(process.ExitCode == 0, (await output) + (await errors));
    }

    private static void AssertEvidence(JsonElement row)
    {
        foreach (string field in new[] { "code_evidence", "test_evidence" })
        {
            string[] paths = Strings(row, field);
            Assert.True(paths.Length > 0, $"{Text(row, "id")}: {field} is empty.");
            Assert.All(paths, AssertEvidenceFile);
        }
    }

    private static void AssertEvidenceFile(string relative)
    {
        Assert.False(relative.Contains('\\') || relative.Contains(':') || Path.IsPathRooted(relative), relative);
        string current = Root;
        foreach (string segment in relative.Split('/'))
        {
            Assert.False(segment is "" or "." or "..", relative);
            current = Path.Combine(current, segment);
            Assert.True(Path.Exists(current), $"Missing repository evidence: {relative}");
            Assert.False(File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint), $"Linked repository evidence: {relative}");
        }

        Assert.True(File.Exists(current), $"Evidence must reference a file: {relative}");
    }

    private static HashSet<string> AdrIds(JsonDocument registry) =>
        registry.RootElement.GetProperty("adrs").EnumerateArray()
            .Select(row => Text(row, "id")).Where(id => id.StartsWith("ADR-", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

    private static JsonDocument Open(string path) => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, path)));

    private static string Text(JsonElement row, string key) => row.GetProperty(key).GetString() ?? throw new JsonException(key);

    private static string[] Strings(JsonElement row, string key) =>
        row.GetProperty(key).EnumerateArray().Select(item => item.GetString() ?? throw new JsonException(key)).ToArray();

    [GeneratedRegex(@"^\| ([A-Z]+-NFR-[0-9]+)(?: |\|)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NfrRow();
}
