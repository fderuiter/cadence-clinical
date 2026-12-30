using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

using Cadence.ToolingCore.Primitives;

namespace Cadence.ToolingCore.Services;

public static partial class WorkflowSecurityValidatorService
{
    [GeneratedRegex(@"^[0-9a-fA-F]{40}$")]
    private static partial Regex CommitShaRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]*/[A-Za-z0-9._-]+(?:/[A-Za-z0-9._-]+)*$")]
    private static partial Regex ValidActionSlugRegex();

    [GeneratedRegex(@"^docker://[A-Za-z0-9][A-Za-z0-9._/-]*(?::[A-Za-z0-9._-]+)?@sha256:[0-9a-fA-F]{64}$")]
    private static partial Regex DockerSha256DigestRegex();

    [GeneratedRegex(@"^\$\{\{\s*github\.repository\s*\}\}$")]
    private static partial Regex SelfRepositoryExpressionRegex();

    [GeneratedRegex(@"\$\{\{.*?\}\}")]
    private static partial Regex GitHubExpressionRegex();

    [GeneratedRegex(@"\|\|\s*(?:true\b|:(?:\s|$|;|\))|exit\s+0\b|echo\b|printf\b)")]
    private static partial Regex MaskedShellErrorRegex();

    [GeneratedRegex(@"^(?:@[A-Za-z0-9._-]+/[A-Za-z0-9._-]+|[A-Za-z0-9._-]+)@\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$")]
    private static partial Regex ExactSemverNpmPackageSpecRegex();

    [GeneratedRegex(@"(?:&&|\|\||;|\|)")]
    private static partial Regex ShellCommandSeparatorRegex();

    [GeneratedRegex(@"'(?:''|[^'])*'")]
    private static partial Regex SingleQuotedStringLiteralRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9_.-])(?:inputs|github\.event\.inputs)(?:\.[A-Za-z0-9_-]+(?![A-Za-z0-9_-])|\s*\[)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UntrustedInputsContextRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9_.-])github\.(?:head_ref|event\.(?:pull_request\.(?:title|body|head\.(?:ref|label|repo\.default_branch))|issue\.(?:title|body)|comment\.body|review\.body|review_comment\.body|discussion\.(?:title|body)|pages(?:\.\*|\[\s*\d+\s*\])\.page_name|commits(?:\.\*|\[\s*\d+\s*\])\.(?:message|author\.(?:email|name)|\*)|head_commit\.(?:message|author\.(?:email|name))|workflow_run\.(?:head_branch|head_commit\.(?:message|author\.(?:email|name)))))(?![A-Za-z0-9_-])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UntrustedEventContextRegex();

    private static void ValidateStep(
        string relativePath,
        ParsedStep step,
        bool triggersPullRequest,
        List<string> errors)
    {
        ValidateStepRunInterpolation(relativePath, step, errors);

        if (step.Uses is { } uses)
        {
            string? actionName = ValidateUsesReference(relativePath, uses, errors);
            if (actionName is not null && IsCheckoutAction(actionName))
            {
                if (!string.Equals(step.PersistCredentials, "false", StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add($"{relativePath}:{uses.LineNumber}: Step using '{actionName}' must set 'persist-credentials: false' under 'with:'.");
                }

                if (step.CheckoutRepository is { } checkoutRepo)
                {
                    bool isSelfRepo = SelfRepositoryExpressionRegex().IsMatch(checkoutRepo.Value);
                    if (checkoutRepo.Value.Contains("head.repo", StringComparison.OrdinalIgnoreCase) ||
                        checkoutRepo.Value.Contains("head_ref", StringComparison.OrdinalIgnoreCase) ||
                        (triggersPullRequest && !isSelfRepo))
                    {
                        errors.Add($"{relativePath}:{checkoutRepo.LineNumber}: Step using '{actionName}' sets 'repository: {checkoutRepo.Value}'; checking out fork or external pull request repositories is forbidden.");
                    }
                }

                if (step.CheckoutRef is { } checkoutRef &&
                    (checkoutRef.Value.Contains("pull_request.head.", StringComparison.OrdinalIgnoreCase) ||
                     checkoutRef.Value.Contains("github.head_ref", StringComparison.OrdinalIgnoreCase)))
                {
                    errors.Add($"{relativePath}:{checkoutRef.LineNumber}: Step using '{actionName}' sets 'ref: {checkoutRef.Value}'; checking out untrusted pull request head refs is forbidden (fetch refs from '$GITHUB_REPOSITORY' instead).");
                }
            }
        }

        ValidateStepRunScript(relativePath, step, errors);
    }

    private static void ValidateStepRunInterpolation(string relativePath, ParsedStep step, List<string> errors)
    {
        foreach (var (lineNumber, text) in step.RunLines.Concat(step.CommentedRunLines))
        {
            bool reportedInputs = false;
            foreach (Match exprMatch in GitHubExpressionRegex().Matches(text))
            {
                string exprBody = exprMatch.Value[3..^2];
                string stripped = SingleQuotedStringLiteralRegex().Replace(exprBody, "''");

                if (!reportedInputs && UntrustedInputsContextRegex().IsMatch(stripped))
                {
                    errors.Add($"{relativePath}:{lineNumber}: Step 'run:' script interpolates workflow inputs directly; pass 'inputs.*' through 'env:' variables to prevent script injection.");
                    reportedInputs = true;
                }

                foreach (Match eventMatch in UntrustedEventContextRegex().Matches(stripped))
                {
                    errors.Add($"{relativePath}:{lineNumber}: Step 'run:' script interpolates untrusted GitHub context '{eventMatch.Value}' directly; pass it through an 'env:' variable to prevent script injection.");
                }
            }
        }
    }

    private static void ValidateStepRunScript(string relativePath, ParsedStep step, List<string> errors)
    {
        foreach (var (lineNumber, rawLine) in step.RunLines)
        {
            string sanitized = StripShellComment(StripGitHubExpressions(rawLine));
            if (sanitized.Length == 0)
            {
                continue;
            }

            if (MaskedShellErrorRegex().IsMatch(sanitized))
            {
                errors.Add($"{relativePath}:{lineNumber}: Step 'run:' script masks command failure with a fallback ('|| ...'); fail closed instead of swallowing errors.");
            }

            ValidateNpmGlobalAndNpxPinning(relativePath, lineNumber, sanitized, errors);
        }
    }

    private static void ValidateNpmGlobalAndNpxPinning(string relativePath, int lineNumber, string sanitizedLine, List<string> errors)
    {
        foreach (string rawSegment in ShellCommandSeparatorRegex().Split(sanitizedLine))
        {
            string[] tokens = rawSegment.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                continue;
            }

            int idx = 0;
            while (idx < tokens.Length && tokens[idx].Contains('=', StringComparison.Ordinal) && !tokens[idx].StartsWith('-'))
            {
                idx++;
            }

            if (idx >= tokens.Length)
            {
                continue;
            }

            string cmd = UnquoteToken(tokens[idx]);
            if (string.Equals(cmd, "npm", StringComparison.Ordinal))
            {
                ValidateNpmGlobalInstallCommand(relativePath, lineNumber, tokens, idx + 1, errors);
            }
            else if (string.Equals(cmd, "npx", StringComparison.Ordinal))
            {
                ValidateNpxCommand(relativePath, lineNumber, tokens, idx + 1, errors);
            }
        }
    }

    private static void ValidateNpmGlobalInstallCommand(string relativePath, int lineNumber, string[] tokens, int startIndex, List<string> errors)
    {
        if (startIndex >= tokens.Length)
        {
            return;
        }

        string subcommand = UnquoteToken(tokens[startIndex]);
        if (!string.Equals(subcommand, "install", StringComparison.Ordinal) &&
            !string.Equals(subcommand, "i", StringComparison.Ordinal))
        {
            return;
        }

        bool isGlobal = false;
        var packageSpecs = new List<string>();
        int i = startIndex + 1;
        while (i < tokens.Length)
        {
            string token = UnquoteToken(tokens[i]);
            if (token == "--")
            {
                for (int j = i + 1; j < tokens.Length; j++)
                {
                    packageSpecs.Add(UnquoteToken(tokens[j]));
                }
                break;
            }

            if (token is "-g" or "--global" or "--location=global")
            {
                isGlobal = true;
                i++;
                continue;
            }

            if (token.StartsWith('-'))
            {
                if (token is "--prefix" or "--registry" or "--cache" or "--location" && i + 1 < tokens.Length)
                {
                    if (token == "--location" && string.Equals(UnquoteToken(tokens[i + 1]), "global", StringComparison.Ordinal))
                    {
                        isGlobal = true;
                    }
                    i += 2;
                    continue;
                }
                i++;
                continue;
            }

            packageSpecs.Add(token);
            i++;
        }

        if (!isGlobal)
        {
            return;
        }

        foreach (string spec in packageSpecs)
        {
            if (!ExactSemverNpmPackageSpecRegex().IsMatch(spec))
            {
                errors.Add($"{relativePath}:{lineNumber}: Step 'run:' script runs 'npm {subcommand} -g' with unpinned package '{spec}'; pin global npm packages to an exact '@x.y.z' semver version.");
            }
        }
    }

    private static void ValidateNpxCommand(string relativePath, int lineNumber, string[] tokens, int startIndex, List<string> errors)
    {
        var explicitPackages = new List<string>();
        string? primaryPackage = null;
        bool noInstall = false;

        int i = startIndex;
        while (i < tokens.Length)
        {
            string token = UnquoteToken(tokens[i]);
            if (token is "--no" or "--no-install")
            {
                noInstall = true;
                i++;
                continue;
            }

            if (token is "-p" or "--package")
            {
                if (i + 1 < tokens.Length)
                {
                    explicitPackages.Add(UnquoteToken(tokens[i + 1]));
                    i += 2;
                    continue;
                }
                i++;
                continue;
            }

            if (token.StartsWith("--package=", StringComparison.Ordinal))
            {
                explicitPackages.Add(UnquoteToken(token["--package=".Length..]));
                i++;
                continue;
            }

            if (token == "--")
            {
                if (i + 1 < tokens.Length)
                {
                    primaryPackage = UnquoteToken(tokens[i + 1]);
                }
                break;
            }

            if (token.StartsWith('-'))
            {
                i++;
                continue;
            }

            primaryPackage = token;
            break;
        }

        if (noInstall)
        {
            return;
        }

        List<string> specsToCheck;
        if (explicitPackages.Count > 0)
        {
            specsToCheck = explicitPackages;
        }
        else if (primaryPackage is not null)
        {
            specsToCheck = [primaryPackage];
        }
        else
        {
            specsToCheck = [];
        }

        foreach (string spec in specsToCheck)
        {
            if (!ExactSemverNpmPackageSpecRegex().IsMatch(spec))
            {
                errors.Add($"{relativePath}:{lineNumber}: Step 'run:' script invokes 'npx' with unpinned package '{spec}'; pin 'npx' packages to an exact '@x.y.z' semver version (or pass '--no-install' for local binaries).");
            }
        }
    }

    private static string UnquoteToken(string token) =>
        token.Length >= 2 && ((token[0] == '"' && token[^1] == '"') || (token[0] == '\'' && token[^1] == '\''))
            ? token[1..^1]
            : token;

    private static string StripGitHubExpressions(string line) =>
        GitHubExpressionRegex().Replace(line, "EXPR");

    private static string StripShellComment(string line) =>
        YamlPrimitives.StripInlineComment(line);

    private static bool IsCheckoutAction(string actionName) =>
        string.Equals(actionName, "actions/checkout", StringComparison.OrdinalIgnoreCase) ||
        actionName.StartsWith("actions/checkout/", StringComparison.OrdinalIgnoreCase);

    private static string? ValidateUsesReference(string relativePath, UsesEntry uses, List<string> errors)
    {
        ExtractUsesRefAndComment(uses.RawValue, out string actionRef, out string comment);
        if (string.IsNullOrEmpty(actionRef))
        {
            errors.Add($"{relativePath}:{uses.LineNumber}: Empty 'uses:' reference.");
            return null;
        }

        // Only './' and '../' relative paths are local; never skip arbitrary dot-prefixed external references.
        if (actionRef.StartsWith("./", StringComparison.Ordinal) || actionRef.StartsWith("../", StringComparison.Ordinal))
        {
            if (actionRef.Contains('@', StringComparison.Ordinal))
            {
                errors.Add($"{relativePath}:{uses.LineNumber}: Local path reference '{actionRef}' must not include '@<ref>'.");
            }

            return null;
        }

        if (actionRef.StartsWith("docker://", StringComparison.OrdinalIgnoreCase))
        {
            ValidateDockerReference(relativePath, uses.LineNumber, actionRef, errors);
            return null;
        }

        if (actionRef.StartsWith('.'))
        {
            errors.Add($"{relativePath}:{uses.LineNumber}: Dot-prefixed external action '{actionRef}' is forbidden; local actions must start with './' or '../'.");
            return null;
        }

        int atIndex = actionRef.IndexOf('@', StringComparison.Ordinal);
        if (atIndex <= 0 || actionRef.IndexOf('@', atIndex + 1) >= 0)
        {
            errors.Add($"{relativePath}:{uses.LineNumber}: Action reference '{actionRef}' is missing '@<40-char-commit-sha>'.");
            return null;
        }

        string actionName = actionRef[..atIndex];
        string refValue = actionRef[(atIndex + 1)..];

        if (!ValidActionSlugRegex().IsMatch(actionName))
        {
            errors.Add($"{relativePath}:{uses.LineNumber}: Action reference '{actionName}' is not a valid 'owner/repo' slug.");
            return actionName;
        }

        if (!CommitShaRegex().IsMatch(refValue))
        {
            errors.Add($"{relativePath}:{uses.LineNumber}: Action '{actionName}' is pinned to '{refValue}' instead of a full 40-character hexadecimal commit SHA.");
            return actionName;
        }

        if (string.IsNullOrWhiteSpace(comment))
        {
            errors.Add($"{relativePath}:{uses.LineNumber}: Action '{actionName}' pinned to '{refValue}' must include an inline version comment (e.g. '# v4').");
        }

        return actionName;
    }

    private static void ValidateDockerReference(string relativePath, int lineNumber, string dockerRef, List<string> errors)
    {
        if (!DockerSha256DigestRegex().IsMatch(dockerRef))
        {
            errors.Add($"{relativePath}:{lineNumber}: Container reference '{dockerRef}' must be pinned to an immutable 'sha256:<64-hex>' digest (e.g. 'docker://image:tag@sha256:...')."); // pragma: allowlist secret
        }
    }

    private static void ExtractUsesRefAndComment(string rawValue, out string actionRef, out string comment)
    {
        string trimmed = rawValue.Trim();
        comment = string.Empty;

        if (trimmed.Length >= 2 && (trimmed[0] == '"' || trimmed[0] == '\''))
        {
            char quote = trimmed[0];
            int closeIdx = trimmed.IndexOf(quote, 1);
            if (closeIdx > 0)
            {
                actionRef = trimmed[1..closeIdx].Trim();
                string rest = trimmed[(closeIdx + 1)..].Trim();
                if (rest.StartsWith('#'))
                {
                    comment = rest[1..].Trim();
                }

                return;
            }
        }

        for (int i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] == '#' && (i == 0 || char.IsWhiteSpace(trimmed[i - 1])))
            {
                actionRef = trimmed[..i].Trim();
                comment = trimmed[(i + 1)..].Trim();
                return;
            }
        }

        actionRef = trimmed;
    }
}
