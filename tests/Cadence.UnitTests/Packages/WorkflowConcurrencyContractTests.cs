using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public sealed class WorkflowConcurrencyContractTests
{
    private const string SourceConcurrencyGroupExpression =
        "${{ github.workflow }}-${{ github.event.pull_request && github.event.pull_request.number || github.ref }}";

    private const string PullRequestOnlyCancelInProgressExpression =
        "${{ github.event_name == 'pull_request' }}";

    private const string PullRequestWithEditedCancelInProgressExpression =
        "${{ github.event_name == 'pull_request' && (github.event.action != 'edited' || github.event.changes.base != null) }}";

    private const string CancelWorkflowPrefix = "cancel-closed-pr-";

    public static TheoryData<string> NonCancellationPullRequestWorkflows()
    {
        var data = new TheoryData<string>();
        foreach (var workflow in DiscoverPullRequestWorkflows()
            .Where(w => !IsCancellationWorkflow(w.FileName)))
        {
            data.Add(workflow.FileName);
        }

        return data;
    }

    public static TheoryData<string> ClosedPrCancellationWorkflows()
    {
        var data = new TheoryData<string>();
        foreach (var workflow in DiscoverPullRequestWorkflows()
            .Where(w => IsCancellationWorkflow(w.FileName)))
        {
            data.Add(workflow.FileName);
        }

        return data;
    }

    [Fact]
    public void PullRequestWorkflowDiscovery_CoversAllKnownSourceAndCancellationWorkflows()
    {
        var discovered = DiscoverPullRequestWorkflows()
            .Select(w => w.FileName)
            .ToArray();

        discovered.Should().Contain(
        [
            "ci.yml",
            "cancel-closed-pr-ci.yml",
            "conflict-check.yml",
            "cancel-closed-pr-conflict-check.yml",
            "codeql.yml",
            "cancel-closed-pr-codeql.yml",
        ]);
    }

    [Theory]
    [MemberData(nameof(NonCancellationPullRequestWorkflows))]
    public void PullRequestWorkflows_UseStandardConcurrencyOmitClosedTriggerAndHaveCompanionCancellationWorkflow(
        string sourceWorkflowFile)
    {
        var source = ParseWorkflow(sourceWorkflowFile);
        string stem = Path.GetFileNameWithoutExtension(sourceWorkflowFile);
        string cancelWorkflowFile = $"{CancelWorkflowPrefix}{stem}.yml";

        source.Name.Should().NotBeNullOrWhiteSpace(
            $"workflow '{sourceWorkflowFile}' must define a non-empty name for concurrency-group pairing");
        source.ConcurrencyGroup.Should().Be(
            SourceConcurrencyGroupExpression,
            $"workflow '{sourceWorkflowFile}' must use the standard workflow/PR concurrency group expression");
        source.ConcurrencyCancelInProgress.Should().Be(
            ExpectedCancelInProgressExpression(source),
            $"workflow '{sourceWorkflowFile}' must cancel in-progress runs only for superseding pull_request events");

        foreach (string prTrigger in new[] { "pull_request", "pull_request_target" })
        {
            if (source.Triggers.TryGetValue(prTrigger, out var triggerProps) &&
                triggerProps.TryGetValue("types", out string? rawTypes))
            {
                ParseYamlSequence(rawTypes).Should().NotContain(
                    "closed",
                    $"workflow '{sourceWorkflowFile}' must delegate closed-PR cancellation to '{cancelWorkflowFile}'");
            }
        }

        var cancel = ParseWorkflow(cancelWorkflowFile);
        string expectedCancelGroup = $"{source.Name}-${{{{ github.event.pull_request.number }}}}";
        cancel.ConcurrencyGroup.Should().Be(
            expectedCancelGroup,
            $"companion workflow '{cancelWorkflowFile}' must match '{sourceWorkflowFile}' concurrency prefix '{source.Name}'");
        cancel.ConcurrencyCancelInProgress.Should().Be("true");
    }

    [Theory]
    [MemberData(nameof(ClosedPrCancellationWorkflows))]
    public void ClosedPrCancellationWorkflows_AreStrictlyClosedPrZeroRunnerAndZeroPrivilege(
        string cancelWorkflowFile)
    {
        string stem = Path.GetFileNameWithoutExtension(cancelWorkflowFile)[CancelWorkflowPrefix.Length..];
        string expectedJobKey = $"cancel-{stem}";

        var cancel = ParseWorkflow(cancelWorkflowFile);

        cancel.Triggers.Keys.Should().Equal("pull_request");
        cancel.Triggers["pull_request"].Should().ContainKey("types");
        ParseYamlSequence(cancel.Triggers["pull_request"]["types"]).Should().Equal("closed");
        cancel.Triggers["pull_request"].Should().NotContainKey("branches");
        cancel.Triggers["pull_request"].Should().NotContainKey("branches-ignore");

        cancel.TopLevelPermissions.Should().Be("{}");
        cancel.ConcurrencyCancelInProgress.Should().Be("true");

        cancel.Jobs.Keys.Should().Equal(expectedJobKey);
        var job = cancel.Jobs[expectedJobKey];
        job.Properties.Should().ContainKey("if").WhoseValue.Should().Be("github.event.action != 'closed'");
        job.Properties.Should().ContainKey("runs-on").WhoseValue.Should().Be("ubuntu-slim");
        job.Properties.Should().ContainKey("timeout-minutes").WhoseValue.Should().Be("5");
        job.StepRunValues.Should().ContainSingle().Which.Should().Be("\"true\"");

        string workflowsDir = WorkflowsDirectory();
        bool hasMatchingSource =
            File.Exists(Path.Combine(workflowsDir, $"{stem}.yml")) ||
            File.Exists(Path.Combine(workflowsDir, $"{stem}.yaml"));
        hasMatchingSource.Should().BeTrue(
            $"cancellation workflow '{cancelWorkflowFile}' must pair with '{stem}.yml' or '{stem}.yaml'");
    }

    [Theory]
    [InlineData("ci.yml")]
    [InlineData("conflict-check.yml")]
    public void MergeQueueSourceWorkflows_PreserveNonCancellableProtectedPushAndMergeGroupConcurrency(string sourceWorkflowFile)
    {
        var source = ParseWorkflow(sourceWorkflowFile);

        source.ConcurrencyGroup.Should().Be(SourceConcurrencyGroupExpression);
        source.ConcurrencyCancelInProgress.Should().Be(ExpectedCancelInProgressExpression(source));
        source.Triggers.Should().ContainKey("merge_group");

        if (string.Equals(sourceWorkflowFile, "conflict-check.yml", StringComparison.Ordinal))
        {
            source.ConcurrencyCancelInProgress.Should().Be(PullRequestWithEditedCancelInProgressExpression);
        }

        if (string.Equals(sourceWorkflowFile, "ci.yml", StringComparison.Ordinal))
        {
            source.Triggers.Should().ContainKey("push");
            source.Triggers["push"].Should().ContainKey("branches");
            source.Triggers["push"]["branches"].Should().Contain("main").And.Contain("release/*");
            source.Triggers["push"].Should().ContainKey("tags");
            source.Triggers["push"]["tags"].Should().Contain("v*").And.Contain("qualification-v*");
        }
    }

    [Fact]
    public void CodeQlWorkflow_PreservesNonCancellablePushAndScheduleTriggers()
    {
        var codeql = ParseWorkflow("codeql.yml");

        codeql.Name.Should().Be("CodeQL");
        codeql.ConcurrencyGroup.Should().Be(SourceConcurrencyGroupExpression);
        codeql.ConcurrencyCancelInProgress.Should().Be(PullRequestOnlyCancelInProgressExpression);

        codeql.Triggers.Should().ContainKey("push");
        codeql.Triggers["push"].Should().ContainKey("branches");
        codeql.Triggers["push"]["branches"].Should().Contain("main").And.Contain("release/*");

        codeql.Triggers.Should().ContainKey("schedule");
        codeql.Triggers.Should().NotContainKey("merge_group");
    }

    [Fact]
    public void LiveWorkflows_PassWorkflowSecurityAndYamlSyntaxValidation()
    {
        string repoRoot = RepoRoot();
        string[] discoveredPaths = DiscoverPullRequestWorkflows()
            .Select(w => $".github/workflows/{w.FileName}")
            .ToArray();

        discoveredPaths.Should().Contain(
        [
            ".github/workflows/codeql.yml",
            ".github/workflows/cancel-closed-pr-codeql.yml",
        ]);

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: repoRoot).Should().Be(0);
        YamlSyntaxValidatorService.ValidateYaml(discoveredPaths, repoRoot: repoRoot).Should().Be(0);
    }

    private static string WorkflowsDirectory() => Path.Combine(RepoRoot(), ".github", "workflows");

    private static string ExpectedCancelInProgressExpression(ParsedWorkflowSummary source) =>
        HasEditedPullRequestTrigger(source)
            ? PullRequestWithEditedCancelInProgressExpression
            : PullRequestOnlyCancelInProgressExpression;

    private static bool HasEditedPullRequestTrigger(ParsedWorkflowSummary source) =>
        source.Triggers.TryGetValue("pull_request", out var triggerProps) &&
        triggerProps.TryGetValue("types", out string? rawTypes) &&
        ParseYamlSequence(rawTypes).Contains("edited", StringComparer.Ordinal);

    private static bool IsCancellationWorkflow(string fileName) =>
        fileName.StartsWith(CancelWorkflowPrefix, StringComparison.Ordinal);

    private static IReadOnlyList<(string FileName, ParsedWorkflowSummary Summary)> DiscoverPullRequestWorkflows()
    {
        string workflowsDir = WorkflowsDirectory();
        Directory.Exists(workflowsDir).Should().BeTrue("expected .github/workflows directory to exist");

        var results = new List<(string FileName, ParsedWorkflowSummary Summary)>();
        foreach (string path in Directory.EnumerateFiles(workflowsDir)
            .Where(p => p.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) ||
                        p.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(Path.GetFileName, StringComparer.Ordinal))
        {
            string fileName = Path.GetFileName(path);
            var summary = ParseWorkflow(fileName);
            if (summary.Triggers.ContainsKey("pull_request") ||
                summary.Triggers.ContainsKey("pull_request_target"))
            {
                results.Add((fileName, summary));
            }
        }

        return results;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Cadence.slnx")))
        {
            dir = dir.Parent;
        }

        dir.Should().NotBeNull("tests must run inside the repository tree containing Cadence.slnx");
        return dir!.FullName;
    }

    private static ParsedWorkflowSummary ParseWorkflow(string fileName)
    {
        string path = Path.Combine(WorkflowsDirectory(), fileName);
        File.Exists(path).Should().BeTrue($"expected workflow '{fileName}' to exist under .github/workflows");

        string[] lines = File.ReadAllLines(path);
        var summary = new ParsedWorkflowSummary();

        string? topSection = null;
        string? currentTrigger = null;
        string? currentTriggerProperty = null;
        string? currentJobKey = null;
        bool inJobSteps = false;

        foreach (string rawLine in lines)
        {
            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            int indent = CountLeadingSpaces(rawLine);

            if (indent == 0)
            {
                currentTrigger = null;
                currentTriggerProperty = null;
                currentJobKey = null;
                inJobSteps = false;

                if (!TrySplitMapping(trimmed, out string key, out string val))
                {
                    topSection = null;
                    continue;
                }

                topSection = key;
                switch (key)
                {
                    case "name":
                        summary.Name = Unquote(val);
                        break;
                    case "permissions":
                        summary.TopLevelPermissions = val;
                        break;
                    case "on" when val.Length > 0:
                        foreach (string trigger in ParseYamlSequence(val))
                        {
                            summary.Triggers.TryAdd(trigger, new Dictionary<string, string>(StringComparer.Ordinal));
                        }

                        break;
                }

                continue;
            }

            switch (topSection)
            {
                case "on":
                    ParseOnSectionLine(indent, trimmed, summary, ref currentTrigger, ref currentTriggerProperty);
                    break;
                case "concurrency":
                    ParseConcurrencySectionLine(indent, trimmed, summary);
                    break;
                case "jobs":
                    ParseJobsSectionLine(indent, trimmed, summary, ref currentJobKey, ref inJobSteps);
                    break;
            }
        }

        return summary;
    }

    private static void ParseOnSectionLine(
        int indent,
        string trimmed,
        ParsedWorkflowSummary summary,
        ref string? currentTrigger,
        ref string? currentTriggerProperty)
    {
        if (indent == 2)
        {
            currentTriggerProperty = null;
            if (trimmed.StartsWith("- ", StringComparison.Ordinal))
            {
                string trigger = Unquote(trimmed[2..].Trim());
                currentTrigger = trigger;
                summary.Triggers.TryAdd(trigger, new Dictionary<string, string>(StringComparer.Ordinal));
                return;
            }

            if (TrySplitMapping(trimmed, out string triggerKey, out _))
            {
                currentTrigger = triggerKey;
                summary.Triggers.TryAdd(triggerKey, new Dictionary<string, string>(StringComparer.Ordinal));
            }

            return;
        }

        if (indent == 4 && currentTrigger is not null && TrySplitMapping(trimmed, out string propKey, out string propVal))
        {
            currentTriggerProperty = propKey;
            summary.Triggers[currentTrigger][propKey] = propVal;
            return;
        }

        if (indent >= 6 &&
            currentTrigger is not null &&
            currentTriggerProperty is not null &&
            trimmed.StartsWith("- ", StringComparison.Ordinal))
        {
            string item = Unquote(trimmed[2..].Trim());
            var triggerProps = summary.Triggers[currentTrigger];
            string existing = triggerProps.GetValueOrDefault(currentTriggerProperty, string.Empty);
            triggerProps[currentTriggerProperty] = existing.Length == 0 ? item : $"{existing}, {item}";
        }
    }

    private static string[] ParseYamlSequence(string rawValue)
    {
        string trimmed = rawValue.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[^1] == ']')
        {
            trimmed = trimmed[1..^1];
        }

        return trimmed
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Unquote)
            .Where(s => s.Length > 0)
            .ToArray();
    }

    private static void ParseConcurrencySectionLine(
        int indent,
        string trimmed,
        ParsedWorkflowSummary summary)
    {
        if (indent != 2 || !TrySplitMapping(trimmed, out string key, out string val))
        {
            return;
        }

        if (string.Equals(key, "group", StringComparison.Ordinal))
        {
            summary.ConcurrencyGroup = Unquote(val);
        }
        else if (string.Equals(key, "cancel-in-progress", StringComparison.Ordinal))
        {
            summary.ConcurrencyCancelInProgress = Unquote(val);
        }
    }

    private static void ParseJobsSectionLine(
        int indent,
        string trimmed,
        ParsedWorkflowSummary summary,
        ref string? currentJobKey,
        ref bool inJobSteps)
    {
        if (indent == 2 && TrySplitMapping(trimmed, out string jobKey, out _))
        {
            currentJobKey = jobKey;
            inJobSteps = false;
            summary.Jobs[jobKey] = new ParsedJobSummary();
            return;
        }

        if (currentJobKey is null)
        {
            return;
        }

        var job = summary.Jobs[currentJobKey];
        if (indent == 4 && TrySplitMapping(trimmed, out string propKey, out string propVal))
        {
            inJobSteps = string.Equals(propKey, "steps", StringComparison.Ordinal);
            if (!inJobSteps)
            {
                job.Properties[propKey] = Unquote(propVal);
            }

            return;
        }

        if (inJobSteps && indent >= 6)
        {
            string stepLine = trimmed.StartsWith("- ", StringComparison.Ordinal) ? trimmed[2..].TrimStart() : trimmed;
            if (TrySplitMapping(stepLine, out string stepKey, out string stepVal) &&
                string.Equals(stepKey, "run", StringComparison.Ordinal))
            {
                job.StepRunValues.Add(stepVal);
            }
        }
    }

    private static int CountLeadingSpaces(string line)
    {
        int count = 0;
        while (count < line.Length && line[count] == ' ')
        {
            count++;
        }

        return count;
    }

    private static bool TrySplitMapping(string trimmed, out string key, out string value)
    {
        int colonIdx = trimmed.IndexOf(':', StringComparison.Ordinal);
        if (colonIdx <= 0)
        {
            key = string.Empty;
            value = string.Empty;
            return false;
        }

        key = trimmed[..colonIdx].Trim();
        value = trimmed[(colonIdx + 1)..].Trim();
        return true;
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 &&
            ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
        {
            return value[1..^1];
        }

        return value;
    }

    private sealed class ParsedWorkflowSummary
    {
        public string Name { get; set; } = string.Empty;

        public string TopLevelPermissions { get; set; } = string.Empty;

        public string ConcurrencyGroup { get; set; } = string.Empty;

        public string ConcurrencyCancelInProgress { get; set; } = string.Empty;

        public Dictionary<string, Dictionary<string, string>> Triggers { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, ParsedJobSummary> Jobs { get; } = new(StringComparer.Ordinal);
    }

    private sealed class ParsedJobSummary
    {
        public Dictionary<string, string> Properties { get; } = new(StringComparer.Ordinal);

        public List<string> StepRunValues { get; } = [];
    }
}
