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
    private static readonly string LedgerDirectory = Path.Combine(Root, "docs", "parity", "ledger");
    private static readonly string LegacyMonolithicLedgerPath = Path.Combine(Root, "docs", "parity", "parity-ledger.json");
    private static readonly string AmbDispositionDirectory = Path.Combine(Root, "docs", "parity", "amb-disposition");
    private static readonly string LegacyMonolithicAmbDispositionPath = Path.Combine(Root, "docs", "parity", "amb-disposition-register.json");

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

    private static readonly IReadOnlyDictionary<string, string> PrefixByProduct =
        Scopes.ToDictionary(pair => pair.Value.Product, pair => pair.Key, StringComparer.Ordinal);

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
    public void ParityLedgerIsShardedByDomainWithoutMonolithicFile()
    {
        Assert.False(
            File.Exists(LegacyMonolithicLedgerPath),
            "Monolithic docs/parity/parity-ledger.json is retired; edit per-domain shards under docs/parity/ledger/<product>.json instead.");
        Assert.False(
            File.Exists(LegacyMonolithicAmbDispositionPath),
            "Monolithic docs/parity/amb-disposition-register.json is retired; edit per-domain shards under docs/parity/amb-disposition/<product>.json instead.");

        using var ledger = ShardedParityLedger.Load(LedgerDirectory, "parity ledger");
        Assert.Equal(814, ledger.Rows.Count);

        using var ambiguities = ShardedParityLedger.Load(AmbDispositionDirectory, "AMB disposition");
        Assert.Equal(215, ambiguities.Rows.Count);
    }

    [Fact]
    public void EveryCanonicalRequirementHasExactlyOneWellFormedLedgerRow()
    {
        using var ledger = ShardedParityLedger.Load(LedgerDirectory);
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
            ledger.Rows.Select(row => Text(row, "id")).Order(StringComparer.Ordinal));

        foreach (JsonElement row in ledger.Rows)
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
        using var ledger = ShardedParityLedger.Load(LedgerDirectory);
        using var protection = Open("docs/parity/protection-ledger.json");
        var protectedIds = protection.RootElement.EnumerateArray().ToDictionary(row => Text(row, "id"), StringComparer.Ordinal);

        foreach (JsonElement row in ledger.Rows)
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

        var adrIds = AdrGovernanceTests.RegisteredAdrIds();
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
        using var ledger = ShardedParityLedger.Load(LedgerDirectory, "parity ledger");
        using var ambiguities = ShardedParityLedger.Load(AmbDispositionDirectory, "AMB disposition");
        var adrIds = AdrGovernanceTests.RegisteredAdrIds();

        foreach (JsonElement row in ledger.Rows)
        {
            string[] refs = Strings(row, "adr_refs");
            if (Text(row, "parity_status") == "Divergent")
            {
                Assert.True(refs.Length > 0, Text(row, "id"));
            }

            Assert.All(refs, id => Assert.Contains(id, adrIds));
        }

        IReadOnlyList<JsonElement> decisions = ambiguities.Rows;
        Assert.Equal(215, decisions.Count);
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

        using var ledger = ShardedParityLedger.Load(LedgerDirectory);
        foreach (JsonElement row in ledger.Rows.Where(row =>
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

        // Derived markdown views are regenerated post-merge on main (.github/workflows/repo-sync.yml)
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

    [Fact]
    public void ShardLoader_RejectsDuplicateIdsAcrossShards()
    {
        string tempDir = CreateTempShardFixture();
        try
        {
            string duplicateRow = """
                [
                  { "id": "CORE-FEAT-701", "product": "core" },
                  { "id": "CORE-FEAT-701", "product": "core" }
                ]
                """;
            File.WriteAllText(Path.Combine(tempDir, "core.json"), duplicateRow);

            var ex = Assert.Throws<InvalidOperationException>(() => ShardedParityLedger.Load(tempDir));
            Assert.Contains("CORE-FEAT-701", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ShardLoader_RejectsRowPlacedInWrongDomainShard()
    {
        string tempDir = CreateTempShardFixture();
        try
        {
            string wrongShardRow = """
                [
                  { "id": "CORE-FEAT-701", "product": "core" }
                ]
                """;
            File.WriteAllText(Path.Combine(tempDir, "folio.json"), wrongShardRow);

            var ex = Assert.Throws<InvalidOperationException>(() => ShardedParityLedger.Load(tempDir));
            Assert.Contains("folio.json", ex.Message, StringComparison.Ordinal);
            Assert.Contains("CORE-FEAT-701", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ShardLoader_RejectsMissingOrUnexpectedShardFiles()
    {
        string tempDir = CreateTempShardFixture();
        try
        {
            File.Delete(Path.Combine(tempDir, "lens.json"));
            File.WriteAllText(Path.Combine(tempDir, "unknown.json"), "[]\n");

            var ex = Assert.Throws<InvalidOperationException>(() => ShardedParityLedger.Load(tempDir));
            Assert.Contains("lens.json", ex.Message, StringComparison.Ordinal);
            Assert.Contains("unknown.json", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ShardLoader_RejectsUnsortedRowsInShard()
    {
        string tempDir = CreateTempShardFixture();
        try
        {
            string unsortedRows = """
                [
                  { "id": "CORE-FEAT-702", "product": "core" },
                  { "id": "CORE-FEAT-701", "product": "core" }
                ]
                """;
            File.WriteAllText(Path.Combine(tempDir, "core.json"), unsortedRows);

            var ex = Assert.Throws<InvalidOperationException>(() => ShardedParityLedger.Load(tempDir));
            Assert.Contains("core.json", ex.Message, StringComparison.Ordinal);
            Assert.Contains("not strictly sorted", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AmbDispositionShardLoader_RejectsDuplicateIdsAcrossShards()
    {
        string tempDir = CreateTempShardFixture();
        try
        {
            string duplicateRows = """
                [
                  { "id": "CORE-AMB-701", "product": "core", "kind": "AMB" },
                  { "id": "CORE-AMB-701", "product": "core", "kind": "AMB" }
                ]
                """;
            File.WriteAllText(Path.Combine(tempDir, "core.json"), duplicateRows);

            var ex = Assert.Throws<InvalidOperationException>(() => ShardedParityLedger.Load(tempDir, "AMB disposition"));
            Assert.Contains("CORE-AMB-701", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AmbDispositionShardLoader_RejectsRowPlacedInWrongDomainShard()
    {
        string tempDir = CreateTempShardFixture();
        try
        {
            string wrongShardRow = """
                [
                  { "id": "CORE-AMB-701", "product": "core", "kind": "AMB" }
                ]
                """;
            File.WriteAllText(Path.Combine(tempDir, "atlas.json"), wrongShardRow);

            var ex = Assert.Throws<InvalidOperationException>(() => ShardedParityLedger.Load(tempDir, "AMB disposition"));
            Assert.Contains("atlas.json", ex.Message, StringComparison.Ordinal);
            Assert.Contains("CORE-AMB-701", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AmbDispositionShardLoader_RejectsMissingOrUnexpectedShardFiles()
    {
        string tempDir = CreateTempShardFixture();
        try
        {
            File.Delete(Path.Combine(tempDir, "vigil.json"));
            File.WriteAllText(Path.Combine(tempDir, "stray.json"), "[]\n");

            var ex = Assert.Throws<InvalidOperationException>(() => ShardedParityLedger.Load(tempDir, "AMB disposition"));
            Assert.Contains("vigil.json", ex.Message, StringComparison.Ordinal);
            Assert.Contains("stray.json", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AmbDispositionShardLoader_RejectsUnsortedRowsInShard()
    {
        string tempDir = CreateTempShardFixture();
        try
        {
            string unsortedRows = """
                [
                  { "id": "ALLO-AMB-705", "product": "allocate", "kind": "AMB" },
                  { "id": "ALLO-ADR-701", "product": "allocate", "kind": "ADR" }
                ]
                """;
            File.WriteAllText(Path.Combine(tempDir, "allocate.json"), unsortedRows);

            var ex = Assert.Throws<InvalidOperationException>(() => ShardedParityLedger.Load(tempDir, "AMB disposition"));
            Assert.Contains("allocate.json", ex.Message, StringComparison.Ordinal);
            Assert.Contains("not strictly sorted", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string CreateTempShardFixture()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-parity-shards-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        foreach (string product in PrefixByProduct.Keys)
        {
            File.WriteAllText(Path.Combine(tempDir, $"{product}.json"), "[]\n");
        }

        return tempDir;
    }

    private sealed class ShardedParityLedger : IDisposable
    {
        private readonly List<JsonDocument> _documents;

        private ShardedParityLedger(List<JsonDocument> documents, IReadOnlyList<JsonElement> rows)
        {
            _documents = documents;
            Rows = rows;
        }

        public IReadOnlyList<JsonElement> Rows { get; }

        public static ShardedParityLedger Load(string ledgerDirectory, string label = "parity ledger")
        {
            if (!Directory.Exists(ledgerDirectory))
            {
                throw new InvalidOperationException($"Missing sharded {label} directory: {ledgerDirectory}");
            }

            string[] subdirs = Directory.GetDirectories(ledgerDirectory);
            if (subdirs.Length > 0)
            {
                throw new InvalidOperationException(
                    $"Unexpected subdirectories in {label} directory: {string.Join(", ", subdirs.Select(Path.GetFileName))}");
            }

            string[] actualFiles = Directory.GetFiles(ledgerDirectory)
                .Select(Path.GetFileName)
                .Where(name => name is not null)
                .Cast<string>()
                .Order(StringComparer.Ordinal)
                .ToArray();
            string[] expectedFiles = PrefixByProduct.Keys
                .Select(product => $"{product}.json")
                .Order(StringComparer.Ordinal)
                .ToArray();

            string[] missing = expectedFiles.Except(actualFiles, StringComparer.Ordinal).ToArray();
            string[] unexpected = actualFiles.Except(expectedFiles, StringComparer.Ordinal).ToArray();
            if (missing.Length > 0 || unexpected.Length > 0)
            {
                throw new InvalidOperationException(
                    $"Invalid {label} shard set. missing=[{string.Join(", ", missing)}]; unexpected=[{string.Join(", ", unexpected)}]");
            }

            var documents = new List<JsonDocument>(expectedFiles.Length);
            var rows = new List<(string Id, JsonElement Row)>();
            var seenIds = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                foreach (string fileName in expectedFiles)
                {
                    string product = Path.GetFileNameWithoutExtension(fileName);
                    string expectedPrefix = PrefixByProduct[product];
                    string fullPath = Path.Combine(ledgerDirectory, fileName);
                    JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(fullPath));
                    documents.Add(document);

                    if (document.RootElement.ValueKind != JsonValueKind.Array)
                    {
                        throw new InvalidOperationException($"Expected JSON array in {fileName}.");
                    }

                    string? previousId = null;
                    foreach (JsonElement row in document.RootElement.EnumerateArray())
                    {
                        string id = Text(row, "id");
                        string rowProduct = Text(row, "product");
                        if (!string.Equals(rowProduct, product, StringComparison.Ordinal))
                        {
                            throw new InvalidOperationException(
                                $"Wrong shard placement for {id} in {fileName}: expected product '{product}', found '{rowProduct}'.");
                        }

                        string prefix = id.Split('-')[0];
                        if (!string.Equals(prefix, expectedPrefix, StringComparison.Ordinal))
                        {
                            throw new InvalidOperationException(
                                $"Wrong shard placement for {id} in {fileName}: expected ID prefix '{expectedPrefix}', found '{prefix}'.");
                        }

                        if (!seenIds.TryAdd(id, fileName))
                        {
                            throw new InvalidOperationException(
                                $"Duplicate requirement ID '{id}' found in {seenIds[id]} and {fileName}.");
                        }

                        if (previousId is not null && StringComparer.Ordinal.Compare(previousId, id) >= 0)
                        {
                            throw new InvalidOperationException(
                                $"Shard {fileName} is not strictly sorted by ID: '{previousId}' precedes '{id}'.");
                        }

                        previousId = id;
                        rows.Add((id, row));
                    }
                }

                return new ShardedParityLedger(
                    documents,
                    rows.OrderBy(entry => entry.Id, StringComparer.Ordinal).Select(entry => entry.Row).ToArray());
            }
            catch
            {
                foreach (JsonDocument document in documents)
                {
                    document.Dispose();
                }

                throw;
            }
        }

        public void Dispose()
        {
            foreach (JsonDocument document in _documents)
            {
                document.Dispose();
            }
        }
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

    private static JsonDocument Open(string path) => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, path)));

    private static string Text(JsonElement row, string key) => row.GetProperty(key).GetString() ?? throw new JsonException(key);

    private static string[] Strings(JsonElement row, string key) =>
        row.GetProperty(key).EnumerateArray().Select(item => item.GetString() ?? throw new JsonException(key)).ToArray();

    [GeneratedRegex(@"^\| ([A-Z]+-NFR-[0-9]+)(?: |\|)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NfrRow();
}
