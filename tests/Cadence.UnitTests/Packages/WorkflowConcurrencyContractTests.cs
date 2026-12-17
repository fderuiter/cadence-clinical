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

    [Theory]
    [InlineData("ci.yml", "cancel-closed-pr-ci.yml", "CI")]
    [InlineData("conflict-check.yml", "cancel-closed-pr-conflict-check.yml", "Conflict Check")]
    public void ClosedPrCancellationWorkflows_MatchSourceWorkflowConcurrencyPrefixAndPrNumberExpression(
        string sourceWorkflowFile,
        string cancelWorkflowFile,
        string expectedWorkflowName)
    {
        var source = ParseWorkflow(sourceWorkflowFile);
        var cancel = ParseWorkflow(cancelWorkflowFile);

        source.Name.Should().Be(expectedWorkflowName);
        source.ConcurrencyGroup.Should().Be(SourceConcurrencyGroupExpression);

        string expectedCancelGroup = $"{source.Name}-${{{{ github.event.pull_request.number }}}}";
        cancel.ConcurrencyGroup.Should().Be(expectedCancelGroup);
        cancel.ConcurrencyCancelInProgress.Should().Be("true");
    }

    [Theory]
    [InlineData("cancel-closed-pr-ci.yml", "cancel-ci")]
    [InlineData("cancel-closed-pr-conflict-check.yml", "cancel-conflict-check")]
    public void ClosedPrCancellationWorkflows_AreStrictlyClosedPrZeroRunnerAndZeroPrivilege(
        string cancelWorkflowFile,
        string expectedJobKey)
    {
        var cancel = ParseWorkflow(cancelWorkflowFile);

        cancel.Triggers.Keys.Should().Equal("pull_request");
        cancel.Triggers["pull_request"].Should().ContainKey("types");
        cancel.Triggers["pull_request"]["types"].Should().Be("[closed]");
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
    }

    [Theory]
    [InlineData("ci.yml")]
    [InlineData("conflict-check.yml")]
    public void SourceWorkflows_PreserveNonCancellableProtectedPushAndMergeGroupConcurrency(string sourceWorkflowFile)
    {
        var source = ParseWorkflow(sourceWorkflowFile);

        source.ConcurrencyGroup.Should().Be(SourceConcurrencyGroupExpression);
        source.ConcurrencyCancelInProgress.Should().Be(PullRequestOnlyCancelInProgressExpression);
        source.Triggers.Should().ContainKey("merge_group");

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
    public void LiveWorkflows_PassWorkflowSecurityAndYamlSyntaxValidation()
    {
        string repoRoot = RepoRoot();

        WorkflowSecurityValidatorService.ValidateWorkflowSecurity(repoRoot: repoRoot).Should().Be(0);
        YamlSyntaxValidatorService.ValidateYaml(
            [
                ".github/workflows/cancel-closed-pr-ci.yml",
                ".github/workflows/cancel-closed-pr-conflict-check.yml",
            ],
            repoRoot: repoRoot).Should().Be(0);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Cadence.sln")))
        {
            dir = dir.Parent;
        }

        dir.Should().NotBeNull("tests must run inside the repository tree containing Cadence.sln");
        return dir!.FullName;
    }

    private static ParsedWorkflowSummary ParseWorkflow(string fileName)
    {
        string path = Path.Combine(RepoRoot(), ".github", "workflows", fileName);
        File.Exists(path).Should().BeTrue($"expected workflow '{fileName}' to exist under .github/workflows");

        string[] lines = File.ReadAllLines(path);
        var summary = new ParsedWorkflowSummary();

        string? topSection = null;
        string? currentTrigger = null;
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
                }

                continue;
            }

            switch (topSection)
            {
                case "on":
                    ParseOnSectionLine(indent, trimmed, summary, ref currentTrigger);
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
        ref string? currentTrigger)
    {
        if (indent == 2 && TrySplitMapping(trimmed, out string triggerKey, out _))
        {
            currentTrigger = triggerKey;
            summary.Triggers.TryAdd(triggerKey, new Dictionary<string, string>(StringComparer.Ordinal));
            return;
        }

        if (indent == 4 && currentTrigger is not null && TrySplitMapping(trimmed, out string propKey, out string propVal))
        {
            summary.Triggers[currentTrigger][propKey] = propVal;
        }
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
