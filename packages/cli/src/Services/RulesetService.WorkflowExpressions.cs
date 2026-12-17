using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

using Cadence.ToolingCore.Primitives;

namespace Cadence.Cli.Services;

public static partial class RulesetService
{
    private static readonly string[] PushOrDispatchEvents = ["push", "workflow_dispatch"];

    private static readonly string[] PullRequestEvents = ["pull_request"];

    private static readonly string[] HelperResultVars = ["result", "2"];

    [GeneratedRegex(@"^(?:github\.event_name\s*(?<op>==|!=)\s*['""](?<val>[A-Za-z0-9_]+)['""]|['""](?<val2>[A-Za-z0-9_]+)['""]\s*(?<op>==|!=)\s*github\.event_name)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex EventNameComparisonRegex();

    [GeneratedRegex(@"^needs\.classify\.outputs\.[A-Za-z0-9_-]+\s*==\s*['""]true['""]$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ClassifyOutputTrueRegex();

    [GeneratedRegex(@"^contains\(\s*needs\.classify\.outputs\.[A-Za-z0-9_-]+\s*,\s*['""][^'""]+['""]\s*\)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ClassifyOutputContainsRegex();

    [GeneratedRegex(@"^needs\.[A-Za-z0-9_-]+\.(?:result|outputs\.[A-Za-z0-9_-]+)\s*==\s*['""]success['""]$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NeedsSuccessRegex();

    [GeneratedRegex(@"^needs\.[A-Za-z0-9_-]+\.result\s*==\s*['""]skipped['""]$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NeedsSkippedRegex();

    [GeneratedRegex(@"^github\.ref\s*==\s*['""](?<ref>[^'""]+)['""]$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex GitRefEqualsRegex();

    [GeneratedRegex(@"^startsWith\(\s*github\.ref\s*,\s*['""](?<prefix>[^'""]+)['""]\s*\)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex GitRefStartsWithRegex();

    [GeneratedRegex(@"^(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\(\)\s*\{$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ShellFunctionHeaderRegex();

    private static bool IsPushOnlyJob(WorkflowJobInfo job) =>
        job.IfCondition is not null && RequiresPushEvent(job.IfCondition);

    private static bool IsPullRequestOnlyJob(WorkflowJobInfo job) =>
        job.IfCondition is not null && RequiresAnyEvent(job.IfCondition, PullRequestEvents);

    /// <summary>True when a GitHub Actions <c>if:</c> expression restricts execution to <c>push</c> or <c>workflow_dispatch</c> events.</summary>
    public static bool RequiresPushEvent(string expression) =>
        RequiresAnyEvent(expression, PushOrDispatchEvents);

    private static bool RequiresAnyEvent(string expression, IReadOnlyList<string> eventNames)
    {
        string trimmed = WorkflowExpressionPrimitives.UnwrapExpression(expression);
        if (trimmed.Length == 0)
        {
            return false;
        }

        var orClauses = WorkflowExpressionPrimitives.SplitTopLevelLogical(trimmed, "||");
        if (orClauses.Count > 1)
        {
            return orClauses.All(clause => RequiresAnyEvent(clause, eventNames));
        }

        var andClauses = WorkflowExpressionPrimitives.SplitTopLevelLogical(trimmed, "&&");
        if (andClauses.Count > 1)
        {
            return andClauses.Any(clause => RequiresAnyEvent(clause, eventNames));
        }

        string normalized = WorkflowExpressionPrimitives.CollapseWhitespace(trimmed);
        return eventNames.Any(eventName =>
            normalized == $"github.event_name == '{eventName}'"
            || normalized == $"github.event_name == \"{eventName}\""
            || normalized == $"'{eventName}' == github.event_name"
            || normalized == $"\"{eventName}\" == github.event_name");
    }

    private static bool EvaluatesJobIf(string? expression, string eventName, bool classifyOutputTrue, string gitRef)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return true;
        }

        string trimmed = WorkflowExpressionPrimitives.UnwrapExpression(expression);
        if (trimmed.Length == 0)
        {
            return true;
        }

        var orClauses = WorkflowExpressionPrimitives.SplitTopLevelLogical(trimmed, "||");
        if (orClauses.Count > 1)
        {
            return orClauses.Any(clause => EvaluatesJobIf(clause, eventName, classifyOutputTrue, gitRef));
        }

        var andClauses = WorkflowExpressionPrimitives.SplitTopLevelLogical(trimmed, "&&");
        if (andClauses.Count > 1)
        {
            return andClauses.All(clause => EvaluatesJobIf(clause, eventName, classifyOutputTrue, gitRef));
        }

        if (trimmed.StartsWith('!'))
        {
            return !EvaluatesJobIf(trimmed[1..], eventName, classifyOutputTrue, gitRef);
        }

        return EvaluateAtomicIfClause(WorkflowExpressionPrimitives.CollapseWhitespace(trimmed), eventName, classifyOutputTrue, gitRef);
    }

    private static bool EvaluateAtomicIfClause(string normalized, string eventName, bool classifyOutputTrue, string gitRef)
    {
        if (normalized is "always()" or "success()" or "true")
        {
            return true;
        }

        if (normalized is "cancelled()" or "failure()" or "false")
        {
            return false;
        }

        var eventEq = EventNameComparisonRegex().Match(normalized);
        if (eventEq.Success)
        {
            string op = eventEq.Groups["op"].Value;
            string target = eventEq.Groups["val"].Success ? eventEq.Groups["val"].Value : eventEq.Groups["val2"].Value;
            bool matches = string.Equals(eventName, target, StringComparison.Ordinal);
            return op == "==" ? matches : !matches;
        }

        if (ClassifyOutputTrueRegex().IsMatch(normalized) || ClassifyOutputContainsRegex().IsMatch(normalized))
        {
            return classifyOutputTrue;
        }

        if (NeedsSuccessRegex().IsMatch(normalized))
        {
            return true;
        }

        if (NeedsSkippedRegex().IsMatch(normalized))
        {
            return false;
        }

        var refEq = GitRefEqualsRegex().Match(normalized);
        if (refEq.Success)
        {
            return string.Equals(gitRef, refEq.Groups["ref"].Value, StringComparison.Ordinal);
        }

        var refPrefix = GitRefStartsWithRegex().Match(normalized);
        if (refPrefix.Success)
        {
            return gitRef.StartsWith(refPrefix.Groups["prefix"].Value, StringComparison.Ordinal);
        }

        return false;
    }

    private static bool IsAlwaysOnlyCondition(string? condition) =>
        condition is not null && WorkflowExpressionPrimitives.CollapseWhitespace(condition) is "always()" or "${{ always() }}";

    private static bool HasPullRequestAndMergeGroupOnlySkipAllowance(string stepRun, IReadOnlyList<string> envVars)
    {
        if (envVars.Count == 0)
        {
            return false;
        }

        if (HasInlinePullRequestAndMergeGroupOnlySkipAllowance(stepRun, envVars))
        {
            return true;
        }

        var skipHelpers = ExtractSkipAllowingShellHelpers(stepRun);
        foreach (var (helperName, helperBody) in skipHelpers)
        {
            if (envVars.Any(envVar => CallsHelperWithEnvVar(stepRun, helperName, envVar))
                && HasInlinePullRequestAndMergeGroupOnlySkipAllowance(helperBody, HelperResultVars))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasInlinePullRequestAndMergeGroupOnlySkipAllowance(string script, IReadOnlyList<string> envVars)
    {
        if (envVars.Count == 0 || !envVars.Any(envVar => AllowsSkippedDirectlyForEnvVar(script, envVar)))
        {
            return false;
        }

        int guardDepth = 0;
        bool sawNonConditionalFailureBranch = false;
        foreach (string rawLine in script.Split('\n'))
        {
            string line = rawLine.Trim();
            if (guardDepth == 0)
            {
                if (IsPullRequestAndMergeGroupShellIf(line) && !EndsWithInlineFi(line))
                {
                    guardDepth = 1;
                    continue;
                }
            }
            else
            {
                UpdateShellGuardDepth(line, ref guardDepth, ref sawNonConditionalFailureBranch);
            }

            if (envVars.Any(envVar => AllowsSkippedOnLine(line, envVar)) && guardDepth == 0)
            {
                return false;
            }
        }

        return sawNonConditionalFailureBranch;
    }

    private static void UpdateShellGuardDepth(string line, ref int guardDepth, ref bool sawNonConditionalFailureBranch)
    {
        if (guardDepth == 1 && (line.StartsWith("elif ", StringComparison.Ordinal) || line == "else"))
        {
            guardDepth = 0;
            sawNonConditionalFailureBranch = true;
            return;
        }

        if (line.StartsWith("if ", StringComparison.Ordinal) && !EndsWithInlineFi(line))
        {
            guardDepth++;
        }
        else if ((line == "fi" || line.StartsWith("fi;", StringComparison.Ordinal)) && guardDepth > 0)
        {
            guardDepth--;
        }
    }

    private static bool IsPullRequestAndMergeGroupShellIf(string trimmedLine) =>
        trimmedLine.StartsWith("if ", StringComparison.Ordinal)
        && trimmedLine.Contains("EVENT_NAME", StringComparison.Ordinal)
        && trimmedLine.Contains("pull_request", StringComparison.Ordinal)
        && trimmedLine.Contains("merge_group", StringComparison.Ordinal);

    private static bool EndsWithInlineFi(string trimmedLine) =>
        trimmedLine.EndsWith("; fi", StringComparison.Ordinal)
        || trimmedLine.EndsWith("\tfi", StringComparison.Ordinal);

    private static bool AllowsSkippedForEnvVar(string stepRun, string envVar)
    {
        if (AllowsSkippedDirectlyForEnvVar(stepRun, envVar))
        {
            return true;
        }

        foreach (var (helperName, _) in ExtractSkipAllowingShellHelpers(stepRun))
        {
            if (CallsHelperWithEnvVar(stepRun, helperName, envVar))
            {
                return true;
            }
        }

        return false;
    }

    private static bool AllowsSkippedDirectlyForEnvVar(string script, string envVar) =>
        script.Split('\n').Any(line => AllowsSkippedOnLine(line, envVar));

    private static bool AllowsSkippedOnLine(string line, string envVar) =>
        ReferencesEnvVar(line, envVar) && line.Contains("skipped", StringComparison.Ordinal);

    private static bool ReferencesEnvVar(string line, string envVar) =>
        line.Contains($"${envVar}", StringComparison.Ordinal) || line.Contains($"${{{envVar}}}", StringComparison.Ordinal);

    private static bool CallsHelperWithEnvVar(string stepRun, string helperName, string envVar) =>
        stepRun.Split('\n').Any(rawLine =>
        {
            string line = rawLine.Trim();
            return line.StartsWith(helperName + " ", StringComparison.Ordinal) && ReferencesEnvVar(line, envVar);
        });

    private static List<(string Name, string Body)> ExtractSkipAllowingShellHelpers(string stepRun)
    {
        var helpers = new List<(string Name, string Body)>();
        string[] lines = stepRun.Split('\n');
        int i = 0;
        while (i < lines.Length)
        {
            var match = ShellFunctionHeaderRegex().Match(lines[i].Trim());
            if (!match.Success)
            {
                i++;
                continue;
            }

            string name = match.Groups["name"].Value;
            var bodyLines = new List<string>();
            int j = i + 1;
            while (j < lines.Length && lines[j].Trim() != "}")
            {
                bodyLines.Add(lines[j]);
                j++;
            }

            string body = string.Join('\n', bodyLines);
            if (body.Contains("skipped", StringComparison.Ordinal))
            {
                helpers.Add((name, body));
            }

            i = j + 1;
        }

        return helpers;
    }
}
