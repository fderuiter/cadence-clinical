using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using FluentAssertions;

using Xunit;

namespace Cadence.Architecture.Tests;

public sealed partial class AdrGovernanceTests
{
    private const string AdrDirectory = "docs/adr";
    private static readonly StringComparer Ordinal = StringComparer.Ordinal;
    private static readonly JsonSerializerOptions RegistryJson = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<Corpus> Current = new(LoadCorpus);

    internal static HashSet<string> RegisteredAdrIds() =>
        Current.Value.Documents
            .Select(document => document.Record.Id)
            .ToHashSet(Ordinal);

    private static readonly string[] Domains =
        ["kernel", "platform", "security", "standards", "operations", "compliance", "frontend", "tooling"];

    private static readonly string[] Products =
        ["Core", "Workspace", "Blueprint", "Folio", "Atlas", "Beacon", "Assure", "Allocate", "Vigil", "Lens"];

    private static readonly string[] Statuses = ["Accepted", "Amended", "Proposed", "Superseded", "Deprecated"];

    private static readonly string[] Impacts =
        ["21 CFR Part 11", "ICH E6(R3)", "USDM/DDF", "Blinding/RLS", "Data Integrity", "None"];

    private static readonly string[] RequiredFields =
    [
        "ID", "Date", "Last-Revised", "Status", "Category", "Scope", "GxP-Impact",
        "Supersedes", "Superseded-By", "Amends", "Related-ADRs", "Enforced-By",
    ];

    [Fact]
    public void AdrIdsAreUniqueAndNamesMatchNativePlacement()
    {
        var documents = Current.Value.Documents;
        var violations = new List<string>();
        violations.AddRange(documents.GroupBy(document => document.Record.Id, Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => $"Duplicate ID {group.Key}: {string.Join(", ", group.Select(item => item.Record.Path))}"));

        foreach (var document in documents)
        {
            var adr = document.Record;
            if (document.HeadingId != adr.Id || adr.Title.Length == 0)
            {
                violations.Add($"{adr.Path}: heading must contain the canonical ID and a title.");
            }

            var filename = Path.GetFileName(adr.Path);
            var match = DatedFilename().Match(filename);
            if (!match.Success || !TryDate(match.Groups["date"].Value, out var filenameDate))
            {
                violations.Add($"{adr.Path}: expected an ISO-dated ADR filename.");
                continue;
            }

            var segments = adr.Path.Split('/');
            if (segments.Length == 3)
            {
                if (adr.Category != "legacy" || !LegacyId().IsMatch(adr.Id))
                {
                    violations.Add($"{adr.Path}: frozen flat ADRs use a numeric ID and category legacy.");
                }

                continue;
            }

            if (segments.Length != 4 || !Domains.Contains(segments[2], Ordinal))
            {
                violations.Add($"{adr.Path}: expected an approved ADR domain directory.");
                continue;
            }

            string domain = segments[2];
            string compactDate = filenameDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            string slug = match.Groups["slug"].Value;
            if (adr.Category != domain || !DomainSlug().IsMatch(slug) ||
                adr.Id != $"ADR-{domain.ToUpperInvariant()}-{compactDate}-{slug}")
            {
                violations.Add($"{adr.Path}: category, ID, date and slug must agree with the domain path.");
            }
        }

        documents.Should().NotBeEmpty();
        violations.Should().BeEmpty();
    }

    [Fact]
    public void AdrMetadataUsesInstitutionalVocabularyAndValidEnforcementReferences()
    {
        var corpus = Current.Value;
        var violations = new List<string>();
        foreach (var document in corpus.Documents)
        {
            var adr = document.Record;
            foreach (string field in RequiredFields)
            {
                if (!document.FieldCounts.TryGetValue(field, out int count) || count != 1)
                {
                    violations.Add($"{adr.Path}: expected exactly one {field} field.");
                }
            }

            if (!TryDate(adr.Date, out var date) || !TryDate(adr.LastRevised, out var revised) ||
                revised < date || !Path.GetFileName(adr.Path).StartsWith(adr.Date + "-", StringComparison.Ordinal))
            {
                violations.Add($"{adr.Path}: use the original ISO date and a revision on or after that date.");
            }

            if (!Statuses.Contains(adr.Status, Ordinal))
            {
                violations.Add($"{adr.Path}: invalid lifecycle status '{adr.Status}'.");
            }

            CheckVocabulary(adr, adr.Scope, [.. Products, "Cross-Cutting"], "Cross-Cutting", "scope", violations);
            CheckVocabulary(adr, adr.GxpImpact, Impacts, "None", "GxP impact", violations);

            if (IsActive(adr) && adr.EnforcedBy.Length == 0)
            {
                violations.Add($"{adr.Path}: active records require an enforcement reference.");
            }

            foreach (string gate in adr.EnforcedBy)
            {
                if (gate != "Process" && !ScheduledGate().IsMatch(gate) && !IsConcreteGate(corpus.Root, gate))
                {
                    violations.Add($"{adr.Path}: enforcement reference '{gate}' is not a repository path, schedule, or Process.");
                }
            }
        }

        violations.Should().BeEmpty();
    }

    [Fact]
    public void SupersessionIsReciprocalAndAcyclicAndGraphReferencesResolve()
    {
        var violations = new List<string>();
        var graph = Current.Value.Documents.GroupBy(document => document.Record.Id, Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Record, Ordinal);

        foreach (var adr in graph.Values)
        {
            foreach (var links in new[] { adr.Supersedes, adr.SupersededBy, adr.Amends, adr.RelatedAdrs })
            {
                if (links.Length != links.Distinct(Ordinal).Count())
                {
                    violations.Add($"{adr.Id}: repeated IDs in a graph field.");
                }

                foreach (string id in links.Where(id => id == adr.Id || !graph.ContainsKey(id)))
                {
                    violations.Add($"{adr.Id}: dangling or self-referential graph link to '{id}'.");
                }
            }

            if ((adr.Status == "Superseded") != (adr.SupersededBy.Length > 0))
            {
                violations.Add($"{adr.Id}: only Superseded records specify a successor, and they require one.");
            }

            foreach (string oldId in adr.Supersedes)
            {
                if (graph.TryGetValue(oldId, out var predecessor) &&
                    (predecessor.Status != "Superseded" || !predecessor.SupersededBy.Contains(adr.Id, Ordinal)))
                {
                    violations.Add($"{adr.Id} -> {oldId}: missing reciprocal Superseded-By or incorrect status.");
                }
            }

            foreach (string newId in adr.SupersededBy)
            {
                if (!graph.TryGetValue(newId, out var successor))
                {
                    continue;
                }

                if (!successor.Supersedes.Contains(adr.Id, Ordinal))
                {
                    violations.Add($"{adr.Id} -> {newId}: missing reciprocal Supersedes.");
                }

                if (!IsActive(successor) && successor.Status != "Superseded")
                {
                    violations.Add($"{adr.Id} -> {newId}: a supersession chain must end at an Accepted or Amended decision.");
                }
            }
        }

        CheckForCycles(graph, violations);
        violations.Should().BeEmpty();
    }

    [Fact]
    public async Task RegistryAndDecisionIndexExactlyMatchTheCorpus()
    {
        var corpus = Current.Value;
        var records = corpus.Documents.Select(document => document.Record).OrderBy(adr => adr.Id, Ordinal).ToArray();
        var active = records.Where(IsActive).ToArray();
        int concrete = active.Count(adr => adr.EnforcedBy.Any(gate => IsConcreteGate(corpus.Root, gate)));
        int scheduled = active.Count(adr => !adr.EnforcedBy.Any(gate => IsConcreteGate(corpus.Root, gate)) &&
            adr.EnforcedBy.Any(gate => ScheduledGate().IsMatch(gate)));
        int process = active.Length - concrete - scheduled;
        decimal percent = active.Length == 0 ? 0m : Math.Round(100m * concrete / active.Length, 2, MidpointRounding.AwayFromZero);
        var expectedRegistry = JsonSerializer.SerializeToNode(new
        {
            summary = new
            {
                total = records.Length,
                active = active.Length,
                byStatus = Statuses.ToDictionary(status => status, status => records.Count(adr => adr.Status == status), Ordinal),
                activeWithConcreteEnforcement = concrete,
                activeWithScheduledEnforcement = scheduled,
                activeWithProcessEnforcement = process,
                enforcementCoveragePercent = percent,
            },
            adrs = records,
        }, RegistryJson);
        var registryPath = FullPath(corpus.Root, $"{AdrDirectory}/adr-registry.json");
        var readmePath = FullPath(corpus.Root, $"{AdrDirectory}/README.md");
        File.Exists(registryPath).Should().BeTrue("the derived ADR registry file must exist");
        File.Exists(readmePath).Should().BeTrue("the derived ADR README file must exist");
        var actualRegistry = JsonNode.Parse(await File.ReadAllTextAsync(registryPath, TestContext.Current.CancellationToken));
        actualRegistry.Should().NotBeNull("the derived ADR registry must be valid JSON");

        // Derived ADR registry and README are regenerated post-merge on main
        // (.github/workflows/repo-sync.yml) to avoid merge collisions across parallel
        // feature PRs. Validate that the ADR corpus renders cleanly via --dry-run by default,
        // and enforce byte-for-byte freshness when CADENCE_ENFORCE_ADR_REGISTER_FRESHNESS
        // is enabled (matching CADENCE_ENFORCE_PARITY_VIEW_FRESHNESS).
        string? enforceFreshness = Environment.GetEnvironmentVariable("CADENCE_ENFORCE_ADR_REGISTER_FRESHNESS");
        bool strictFreshness = string.Equals(enforceFreshness, "1", StringComparison.Ordinal) ||
                               string.Equals(enforceFreshness, "true", StringComparison.OrdinalIgnoreCase);
        if (!strictFreshness)
        {
            var start = new ProcessStartInfo("node")
            {
                WorkingDirectory = corpus.Root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add("scripts/generate-adr-register.mjs");
            start.ArgumentList.Add("--dry-run");
            using Process dryRunProcess = Process.Start(start) ?? throw new InvalidOperationException("Could not start Node.js.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var output = dryRunProcess.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = dryRunProcess.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await dryRunProcess.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                dryRunProcess.Kill(entireProcessTree: true);
                throw;
            }

            dryRunProcess.ExitCode.Should().Be(0, (await output) + (await errors));
            return;
        }

        JsonNode.DeepEquals(expectedRegistry, actualRegistry).Should().BeTrue(
            "the registry must match every on-disk ADR and its summary; run node scripts/generate-adr-register.mjs");

        var lines = await File.ReadAllLinesAsync(readmePath, TestContext.Current.CancellationToken);
        (string Title, IEnumerable<AdrRecord> Records)[] sections =
        [
            ("Active — Accepted & Amended", active),
            ("Proposed", records.Where(adr => adr.Status == "Proposed")),
            ("Superseded", records.Where(adr => adr.Status == "Superseded")),
            ("Deprecated", records.Where(adr => adr.Status == "Deprecated")),
        ];
        foreach (var (title, members) in sections)
        {
            var actualRows = Section(lines, title).Where(line => line.StartsWith("| [ADR-", StringComparison.Ordinal));
            var expectedRows = members.Select(DecisionRow);
            actualRows.Should().Equal(expectedRows, "the index must contain each ADR once in the correct status section");
        }

        lines.Count(line => line.StartsWith("| [ADR-", StringComparison.Ordinal)).Should().Be(records.Length);
        var matrix = Section(lines, "Product-scope lookup").Where(line => line.StartsWith('|')).Skip(2);
        var expectedMatrix = Products.Select(product => ScopeRow(product, product, active))
            .Append(ScopeRow("Cross-Cutting (all products)", "Cross-Cutting", active));
        matrix.Should().Equal(expectedMatrix);

        var scorecard = Section(lines, "Architecture enforcement coverage").Where(line => line.StartsWith('|')).Skip(2);
        string[] expectedScorecard =
        [
            $"| Total | {records.Length} |",
            $"| Active | {active.Length} |",
            $"| Active with a concrete repository test, linter or CI gate | {concrete} |",
            $"| Active with a scheduled gate and no concrete gate | {scheduled} |",
            $"| Active with process enforcement only | {process} |",
            $"| Architecture enforcement coverage | {percent.ToString("0.##", CultureInfo.InvariantCulture)}% |",
        ];
        scorecard.Should().Equal(expectedScorecard);
    }

    [Fact]
    public void AdrMarkdownHasNoBrokenRelativeLinks()
    {
        var corpus = Current.Value;
        var violations = new List<string>();
        var paths = new RepositoryPaths(corpus.Root);
        foreach (string path in corpus.MarkdownPaths)
        {
            string fullPath = FullPath(corpus.Root, path);
            string directory = Path.GetDirectoryName(fullPath)!;
            string prose = string.Join('\n', MarkdownOutsideFences(File.ReadLines(fullPath)).Select(line => InlineCode().Replace(line, "")));
            foreach (Match match in MarkdownLink().Matches(prose))
            {
                string target = match.Groups["destination"].Value.Trim('<', '>');
                if (target.StartsWith('#') || target.StartsWith('/') || Uri.TryCreate(target, UriKind.Absolute, out _))
                {
                    continue;
                }

                int suffix = target.IndexOfAny(['#', '?']);
                string resource = Uri.UnescapeDataString(suffix < 0 ? target : target[..suffix])
                    .Replace(@"\(", "(", StringComparison.Ordinal).Replace(@"\)", ")", StringComparison.Ordinal);
                string resolved = Path.GetFullPath(resource, directory);
                if (!paths.Exists(resolved) || (resource.EndsWith('/') && !Directory.Exists(resolved)))
                {
                    violations.Add($"{path}: broken relative link to '{target}'.");
                }
            }
        }

        violations.Should().BeEmpty();
    }

    [Fact]
    public void ActiveAdrsUseCurrentBrandNamesOutsideHistoricalAnnotations()
    {
        var violations = new List<string>();
        foreach (var document in Current.Value.Documents.Where(document => IsActive(document.Record)))
        {
            bool historicalSection = false;
            foreach (string line in document.Lines)
            {
                if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    historicalSection = HistoricalSection().IsMatch(line);
                }

                if (historicalSection)
                {
                    continue;
                }

                foreach (Match brand in RetiredBrand().Matches(line))
                {
                    if (!HistoricalNamePrefix().IsMatch(line[..brand.Index]))
                    {
                        violations.Add($"{document.Record.Path}: use the current product name or annotate the historical use of '{brand.Value}'.");
                    }
                }
            }
        }

        violations.Should().BeEmpty();
    }

    [Fact]
    public void AllAdrShapedFilesAreRegisteredUnderTheAdrDirectory()
    {
        var corpus = Current.Value;
        var candidates = new List<string>();
        foreach (string file in MarkdownFiles(corpus.Root, includeAdrTree: false))
        {
            if (LooseAdrFilename().IsMatch(Path.GetFileName(file)) ||
                MarkdownOutsideFences(File.ReadLines(file).Take(40)).Any(line => LooseAdrHeading().IsMatch(line)))
            {
                candidates.Add(RelativePath(corpus.Root, file));
            }
        }

        candidates.Should().BeEmpty("ADR files must live under docs/adr and be included in the decision register");
    }

    private static Corpus LoadCorpus()
    {
        string root = ArchitectureInputs.RepositoryRoot();
        var markdown = MarkdownFiles(FullPath(root, AdrDirectory), includeAdrTree: true)
            .Select(file => RelativePath(root, file)).Order(Ordinal).ToArray();
        var documents = markdown.Where(path => !IsNavigation(path))
            .Select(path => LoadDocument(root, path)).ToArray();
        return new Corpus(root, markdown, documents);
    }

    private static Document LoadDocument(string root, string path)
    {
        string[] lines = File.ReadAllLines(FullPath(root, path));
        var heading = AdrHeading().Match(lines.FirstOrDefault() ?? "");
        var groups = lines.Skip(1).TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal))
            .Select(line => Metadata().Match(line)).Where(match => match.Success)
            .GroupBy(match => match.Groups["key"].Value, Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(match => match.Groups["value"].Value.Trim()).ToArray(), Ordinal);
        string Value(string field) => groups.TryGetValue(field, out var values) ? values[0] : "";
        string[] List(string field, bool noneIsEmpty = true)
        {
            var value = Value(field);
            return value.Length == 0 || (noneIsEmpty && value == "None")
                ? []
                : value.Split(',', StringSplitOptions.TrimEntries);
        }

        var record = new AdrRecord(
            Value("ID"), heading.Groups["title"].Value.Trim(), Value("Category"), path, Value("Date"),
            Value("Last-Revised"), Value("Status"), List("Scope"), List("GxP-Impact", noneIsEmpty: false),
            List("Supersedes"), List("Superseded-By"), List("Amends"), List("Related-ADRs"), List("Enforced-By"));

        return new Document(record, heading.Groups["id"].Value, groups.ToDictionary(pair => pair.Key, pair => pair.Value.Length, Ordinal), lines);
    }

    private static IEnumerable<string> MarkdownFiles(string directory, bool includeAdrTree)
    {
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (string file in Directory.EnumerateFiles(directory, "*", options))
        {
            if (Path.GetExtension(file).Equals(".md", StringComparison.OrdinalIgnoreCase))
            {
                yield return file;
            }
        }

        foreach (string child in Directory.EnumerateDirectories(directory, "*", options).Order(Ordinal))
        {
            if (SkipDirectory().IsMatch(Path.GetFileName(child)) ||
                (!includeAdrTree && child.EndsWith(Path.DirectorySeparatorChar + "docs" + Path.DirectorySeparatorChar + "adr", StringComparison.Ordinal)))
            {
                continue;
            }

            foreach (string file in MarkdownFiles(child, includeAdrTree))
            {
                yield return file;
            }
        }
    }

    private static bool IsNavigation(string path) =>
        path is "docs/adr/README.md" or "docs/adr/TEMPLATE.md" or "docs/adr/index.md" or "docs/adr/legacy-index.md" ||
        Domains.Any(domain => path == $"{AdrDirectory}/{domain}/index.md");

    private static bool TryDate(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static bool IsActive(AdrRecord record) => record.Status is "Accepted" or "Amended";

    private static bool IsConcreteGate(string root, string gate)
    {
        if (gate.Length == 0 || gate is "None" or "Process" || gate.StartsWith("Scheduled:", StringComparison.Ordinal) ||
            Path.IsPathRooted(gate) || gate.Contains('\\') || gate.Split('/').Any(part => part is "." or ".." or ""))
        {
            return false;
        }

        string file = FullPath(root, gate);
        return File.Exists(file) || Directory.Exists(file);
    }

    private static void CheckVocabulary(
        AdrRecord adr, string[] values, string[] vocabulary, string exclusive, string name, List<string> violations)
    {
        if (values.Length == 0 || values.Distinct(Ordinal).Count() != values.Length ||
            values.Any(value => !vocabulary.Contains(value, Ordinal)) ||
            (values.Contains(exclusive, Ordinal) && values.Length != 1))
        {
            violations.Add($"{adr.Path}: invalid {name} list '{string.Join(", ", values)}'.");
        }
    }

    private static void CheckForCycles(Dictionary<string, AdrRecord> graph, List<string> violations)
    {
        var visiting = new HashSet<string>(Ordinal);
        var visited = new HashSet<string>(Ordinal);
        foreach (string id in graph.Keys)
        {
            Visit(id);
        }

        void Visit(string id)
        {
            if (visited.Contains(id) || !graph.TryGetValue(id, out var adr))
            {
                return;
            }

            if (!visiting.Add(id))
            {
                violations.Add($"{id}: supersession graph contains a cycle.");
                return;
            }

            foreach (string next in adr.Supersedes)
            {
                Visit(next);
            }

            visiting.Remove(id);
            visited.Add(id);
        }
    }

    private static IEnumerable<string> MarkdownOutsideFences(IEnumerable<string> lines)
    {
        string? fence = null;
        foreach (string line in lines)
        {
            var match = Fence().Match(line);
            if (fence is null)
            {
                if (match.Success)
                {
                    fence = match.Groups["marker"].Value;
                }
                else
                {
                    yield return line;
                }
            }
            else if (match.Success && match.Groups["marker"].Value.StartsWith(fence, StringComparison.Ordinal) &&
                string.IsNullOrWhiteSpace(match.Groups["info"].Value))
            {
                fence = null;
            }
        }
    }

    private static IEnumerable<string> Section(string[] lines, string title)
    {
        var heading = $"## {title}";
        lines.Count(line => line == heading).Should().Be(1, "the decision index needs a single {0} section", title);
        return lines.SkipWhile(line => line != heading).Skip(1)
            .TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal));
    }

    private static string DecisionRow(AdrRecord adr)
    {
        string title = adr.Title.Replace("|", @"\|", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
        return $"| {AdrLink(adr)} | {title} | {adr.Status} | {string.Join(", ", adr.Scope)} |";
    }

    private static string ScopeRow(string name, string scope, AdrRecord[] active)
    {
        string links = string.Join(", ", active.Where(adr => adr.Scope.Contains(scope, Ordinal)).Select(AdrLink));
        return $"| {name} | {(links.Length == 0 ? "—" : links)} |";
    }

    private static string AdrLink(AdrRecord adr) => $"[{adr.Id}]({adr.Path[(AdrDirectory.Length + 1)..]})";
    private static string FullPath(string root, string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
    private static string RelativePath(string root, string fullPath) => Path.GetRelativePath(root, fullPath).Replace('\\', '/');

    private sealed record Corpus(string Root, string[] MarkdownPaths, Document[] Documents);
    private sealed record Document(AdrRecord Record, string HeadingId, Dictionary<string, int> FieldCounts, string[] Lines);

    private sealed record AdrRecord(
        string Id, string Title, string Category, string Path, string Date, string LastRevised, string Status,
        string[] Scope, string[] GxpImpact, string[] Supersedes, string[] SupersededBy, string[] Amends,
        string[] RelatedAdrs, string[] EnforcedBy);

    private sealed class RepositoryPaths(string root)
    {
        private readonly Dictionary<string, HashSet<string>> _entries = new(Ordinal);

        internal bool Exists(string fullPath)
        {
            string relative = Path.GetRelativePath(root, fullPath);
            if (relative == ".")
            {
                return true;
            }

            if (Path.IsPathRooted(relative) || relative is ".." ||
                relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                return false;
            }

            string parent = root;
            foreach (string name in relative.Split(Path.DirectorySeparatorChar))
            {
                if (!_entries.TryGetValue(parent, out var names))
                {
                    if (!Directory.Exists(parent))
                    {
                        return false;
                    }

                    names = Directory.EnumerateFileSystemEntries(parent)
                        .Select(Path.GetFileName).OfType<string>().ToHashSet(Ordinal);
                    _entries.Add(parent, names);
                }

                if (!names.Contains(name))
                {
                    return false;
                }

                parent = Path.Combine(parent, name);
            }

            return true;
        }
    }

    [GeneratedRegex(@"^# (?<id>ADR-[^:]+): (?<title>\S.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex AdrHeading();

    [GeneratedRegex(@"^- \*\*(?<key>[A-Za-z-]+):\*\* (?<value>\S.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Metadata();

    [GeneratedRegex(@"^(?<date>[0-9]{4}-[0-9]{2}-[0-9]{2})-(?<slug>.+)\.md$", RegexOptions.CultureInvariant)]
    private static partial Regex DatedFilename();

    [GeneratedRegex(@"^ADR-[0-9]{3,}$", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyId();

    [GeneratedRegex(@"^[a-z0-9-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex DomainSlug();

    [GeneratedRegex(@"^Scheduled: Phase [1-7]$", RegexOptions.CultureInvariant)]
    private static partial Regex ScheduledGate();

    [GeneratedRegex(@"^(?: {0,3}> ?)* {0,3}(?<marker>\x60{3,}|~{3,})(?<info>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Fence();

    [GeneratedRegex(@"(\x60+)(?!\x60).*?\1(?!\x60)", RegexOptions.CultureInvariant)]
    private static partial Regex InlineCode();

    [GeneratedRegex("""
        (?<!\\)\[[^\]\r\n]*\]\(\s*(?<destination><[^>\r\n]+>|(?:\\.|[^()\s\\]|\((?:\\.|[^()\s\\])*\))+)(?:[ \t]+(?:"[^"\r\n]*"|'[^'\r\n]*'|\([^)\r\n]*\)))?\s*\)|^ {0,3}\[[^\]\r\n]+\]:[ \t]*(?<destination><[^>\r\n]+>|[^\s]+)
        """, RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"\bCadence\s+(?:Capture|Orbit|Engage)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RetiredBrand();

    [GeneratedRegex(@"^##\s+(?:historical|archived|original decision)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HistoricalSection();

    [GeneratedRegex(@"(?:\bformerly(?:\s+(?:named|known\s+as|branded))?|\breplaces|^\s*(?:>\s*)?Historical(?:\s+name)?\s*:)[\s*_\x60""'(:]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HistoricalNamePrefix();

    [GeneratedRegex(@"^(?:\.(?:git|codex|cadence|vitepress|pnpm-store)|node_modules|bin|obj|dist|coverage|TestResults|CDISC|NCI)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SkipDirectory();

    [GeneratedRegex(@"^(?:adr[-_](?:[0-9]{3,}|[a-z]+-[0-9]{8}-)|[0-9]{4}-[0-9]{2}-[0-9]{2}[-_]adr[-_][a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LooseAdrFilename();

    [GeneratedRegex(@"^#\s+ADR-(?:[0-9]{3,}|[A-Za-z]+-[0-9]{8}-[A-Za-z0-9-]+)(?:\s|:|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LooseAdrHeading();
}
