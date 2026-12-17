using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Cadence.ToolingCore.Services;

/// <summary>
/// Shell command extraction and tokenization helpers for <see cref="CiWorkflowParser"/>.
/// </summary>
public static partial class CiWorkflowParser
{
    /// <summary>Extracts checked shell commands and their <c>--base</c> forwarding behavior from a workflow step's <c>run:</c> script.</summary>
    public static IReadOnlyList<ParsedShellCommand> ParseRunCommands(string? rawRun)
    {
        if (string.IsNullOrWhiteSpace(rawRun))
        {
            return [];
        }

        var logicalLines = JoinContinuations(rawRun);
        var commands = new List<ParsedShellCommand>();

        foreach (string logicalLine in logicalLines)
        {
            string trimmed = logicalLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            string commandPart = StripShellControlTail(trimmed);
            string normalized = WhitespaceRegex().Replace(commandPart, " ").Trim();
            if (!IsCheckedWorkflowCommand(normalized))
            {
                continue;
            }

            var tokens = TokenizeShellCommand(commandPart);
            if (tokens.Count == 0)
            {
                continue;
            }

            bool forwardsBaseRef = WorkflowCommandForwardsBaseRef(normalized, rawRun);

            // Drop trailing shell variable expansions (e.g. "${SCOPE_ARGS[@]}", "$CHANGED_FILES") that the CLI handles natively.
            int argCount = tokens.Count;
            while (argCount > 1 && IsShellVariableToken(tokens[argCount - 1]))
            {
                argCount--;
            }

            string fileName = tokens[0].Value;
            var args = new List<string>(argCount - 1);
            for (int i = 1; i < argCount; i++)
            {
                args.Add(tokens[i].Value);
            }

            commands.Add(new ParsedShellCommand(fileName, args, forwardsBaseRef, normalized));
        }

        return commands;
    }

    /// <summary>Returns <c>true</c> when a normalized shell line invokes one of the checked workflow tools.</summary>
    public static bool IsCheckedWorkflowCommand(string line) =>
        line == "actionlint"
        || line.StartsWith("actionlint ", StringComparison.Ordinal)
        || line == "hadolint"
        || line.StartsWith("hadolint ", StringComparison.Ordinal)
        || line == "shellcheck"
        || line.StartsWith("shellcheck ", StringComparison.Ordinal)
        || line.StartsWith("docker ", StringComparison.Ordinal)
        || line == "trivy"
        || line.StartsWith("trivy ", StringComparison.Ordinal)
        || line.StartsWith("dotnet ", StringComparison.Ordinal)
        || line.StartsWith("pnpm ", StringComparison.Ordinal)
        || line.StartsWith("node ", StringComparison.Ordinal)
        || line.StartsWith("bash ", StringComparison.Ordinal)
        || (line.StartsWith("python3 ", StringComparison.Ordinal)
            && !line.StartsWith("python3 -m venv ", StringComparison.Ordinal)
            && !line.StartsWith("python3 -m pip ", StringComparison.Ordinal))
        || line.StartsWith("git diff --exit-code", StringComparison.Ordinal);

    /// <summary>Returns <c>true</c> when a workflow command passes <c>--base</c> directly or via <c>SCOPE_ARGS</c>.</summary>
    public static bool WorkflowCommandForwardsBaseRef(string workflowLine, string stepRun) =>
        workflowLine.Contains("--base ", StringComparison.Ordinal)
        || ((workflowLine.Contains("\"${SCOPE_ARGS[@]}\"", StringComparison.Ordinal)
                || workflowLine.Contains("${SCOPE_ARGS[@]}", StringComparison.Ordinal))
            && stepRun.Contains("--base ", StringComparison.Ordinal));

    private static List<string> JoinContinuations(string rawRun)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        foreach (string rawLine in rawRun.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            if (line.TrimEnd().EndsWith('\\'))
            {
                string trimmedEnd = line.TrimEnd();
                current.Append(trimmedEnd[..^1]).Append(' ');
            }
            else
            {
                current.Append(line);
                result.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    private static string StripShellControlTail(string line)
    {
        bool inSingle = false;
        bool inDouble = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\'' && !inDouble)
            {
                inSingle = !inSingle;
                continue;
            }

            if (c == '"' && !inSingle)
            {
                inDouble = !inDouble;
                continue;
            }

            if (inSingle || inDouble || c != ' ' || i + 1 >= line.Length)
            {
                continue;
            }

            string rest = line[(i + 1)..];
            if (rest.StartsWith("||", StringComparison.Ordinal)
                || rest.StartsWith("&&", StringComparison.Ordinal)
                || rest.StartsWith('|')
                || rest.StartsWith("2>", StringComparison.Ordinal)
                || rest.StartsWith('>'))
            {
                return line[..i].TrimEnd();
            }
        }

        return line;
    }

    private readonly record struct ShellToken(string Value, string Raw);

    private static bool IsShellVariableToken(ShellToken token) =>
        token.Raw.StartsWith('$') || token.Raw.StartsWith("\"$", StringComparison.Ordinal);

    private static List<ShellToken> TokenizeShellCommand(string command)
    {
        var tokens = new List<ShellToken>();
        var value = new StringBuilder();
        var raw = new StringBuilder();
        bool inSingle = false;
        bool inDouble = false;

        void Flush()
        {
            if (raw.Length > 0)
            {
                tokens.Add(new ShellToken(value.ToString(), raw.ToString()));
                value.Clear();
                raw.Clear();
            }
        }

        int i = 0;
        while (i < command.Length)
        {
            char c = command[i];
            if (inSingle)
            {
                raw.Append(c);
                if (c == '\'')
                {
                    inSingle = false;
                }
                else
                {
                    value.Append(c);
                }
            }
            else if (inDouble)
            {
                raw.Append(c);
                if (c == '"')
                {
                    inDouble = false;
                }
                else if (c == '\\' && i + 1 < command.Length && command[i + 1] is '"' or '\\')
                {
                    i++;
                    raw.Append(command[i]);
                    value.Append(command[i]);
                }
                else
                {
                    value.Append(c);
                }
            }
            else if (char.IsWhiteSpace(c))
            {
                Flush();
            }
            else if (c == '\'')
            {
                inSingle = true;
                raw.Append(c);
            }
            else if (c == '"')
            {
                inDouble = true;
                raw.Append(c);
            }
            else
            {
                raw.Append(c);
                value.Append(c);
            }

            i++;
        }

        Flush();
        return tokens;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
