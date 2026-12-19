#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Cadence.ToolingCore.Services;

public static partial class LicenseComplianceService
{
    /// <summary>Result of evaluating a compound SPDX expression against an allowlist and denylist.</summary>
    public sealed record SpdxEvaluationResult(bool IsAllowed, string Reason);

    /// <summary>
    /// Evaluates a compound SPDX expression supporting <c>AND</c>, <c>OR</c>, <c>WITH</c>, and parentheses.
    /// Fails closed on empty, malformed, denylisted, or non-allowlisted expressions.
    /// </summary>
    public static SpdxEvaluationResult EvaluateSpdxExpression(
        string? expression,
        IReadOnlyCollection<string> allowlist,
        IReadOnlyCollection<string> denylist)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return new SpdxEvaluationResult(false, "Missing or empty SPDX license expression.");
        }

        if (!TryTokenizeSpdx(expression, out var tokens, out string? tokenizeError))
        {
            return new SpdxEvaluationResult(false, tokenizeError ?? "Malformed SPDX expression.");
        }

        var parser = new SpdxExpressionParser(tokens);
        if (!parser.TryParse(out var root, out string? parseError) || root is null)
        {
            return new SpdxEvaluationResult(false, parseError ?? "Malformed SPDX expression.");
        }

        var allowSet = new HashSet<string>(allowlist, StringComparer.OrdinalIgnoreCase);
        return EvaluateNode(root, allowSet, denylist);
    }

    private static SpdxEvaluationResult EvaluateNode(
        ISpdxNode node,
        HashSet<string> allowSet,
        IReadOnlyCollection<string> denylist)
    {
        return node switch
        {
            SpdxLeaf leaf => EvaluateLeaf(leaf.Identifier, allowSet, denylist),
            SpdxAnd and => EvaluateAnd(and, allowSet, denylist),
            SpdxOr or => EvaluateOr(or, allowSet, denylist),
            _ => new SpdxEvaluationResult(false, "Unknown SPDX AST node."),
        };
    }

    private static SpdxEvaluationResult EvaluateLeaf(
        string identifier,
        HashSet<string> allowSet,
        IReadOnlyCollection<string> denylist)
    {
        string normalized = identifier.Trim();
        if (MatchesAnyPattern(normalized, denylist))
        {
            return new SpdxEvaluationResult(false, $"License '{normalized}' matches denylist.");
        }

        if (allowSet.Contains(normalized))
        {
            return new SpdxEvaluationResult(true, $"License '{normalized}' is allowlisted.");
        }

        return new SpdxEvaluationResult(false, $"License '{normalized}' is not in the SPDX allowlist.");
    }

    private static SpdxEvaluationResult EvaluateAnd(
        SpdxAnd and,
        HashSet<string> allowSet,
        IReadOnlyCollection<string> denylist)
    {
        var left = EvaluateNode(and.Left, allowSet, denylist);
        if (!left.IsAllowed)
        {
            return left;
        }

        var right = EvaluateNode(and.Right, allowSet, denylist);
        if (!right.IsAllowed)
        {
            return right;
        }

        return new SpdxEvaluationResult(true, "All AND branches are allowlisted.");
    }

    private static SpdxEvaluationResult EvaluateOr(
        SpdxOr or,
        HashSet<string> allowSet,
        IReadOnlyCollection<string> denylist)
    {
        var left = EvaluateNode(or.Left, allowSet, denylist);
        if (left.IsAllowed)
        {
            return left;
        }

        var right = EvaluateNode(or.Right, allowSet, denylist);
        if (right.IsAllowed)
        {
            return right;
        }

        return new SpdxEvaluationResult(false, $"Neither OR branch is allowed ({left.Reason}; {right.Reason}).");
    }

    private static bool MatchesAnyPattern(string identifier, IReadOnlyCollection<string> patterns)
    {
        foreach (string pattern in patterns)
        {
            string trimmed = pattern.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.EndsWith('*'))
            {
                string prefix = trimmed[..^1];
                if (identifier.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            else if (string.Equals(identifier, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private enum SpdxTokenKind
    {
        Identifier,
        And,
        Or,
        With,
        LeftParen,
        RightParen,
    }

    private readonly record struct SpdxToken(SpdxTokenKind Kind, string Text);

    private static bool TryTokenizeSpdx(string input, out List<SpdxToken> tokens, out string? error)
    {
        tokens = [];
        error = null;
        int i = 0;

        while (i < input.Length)
        {
            char c = input[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            if (c == '(')
            {
                tokens.Add(new SpdxToken(SpdxTokenKind.LeftParen, "("));
                i++;
                continue;
            }

            if (c == ')')
            {
                tokens.Add(new SpdxToken(SpdxTokenKind.RightParen, ")"));
                i++;
                continue;
            }

            if (IsIdentifierChar(c))
            {
                int start = i;
                while (i < input.Length && IsIdentifierChar(input[i]))
                {
                    i++;
                }

                string word = input[start..i];
                if (string.Equals(word, "AND", StringComparison.OrdinalIgnoreCase))
                {
                    tokens.Add(new SpdxToken(SpdxTokenKind.And, word));
                }
                else if (string.Equals(word, "OR", StringComparison.OrdinalIgnoreCase))
                {
                    tokens.Add(new SpdxToken(SpdxTokenKind.Or, word));
                }
                else if (string.Equals(word, "WITH", StringComparison.OrdinalIgnoreCase))
                {
                    tokens.Add(new SpdxToken(SpdxTokenKind.With, word));
                }
                else
                {
                    tokens.Add(new SpdxToken(SpdxTokenKind.Identifier, word));
                }

                continue;
            }

            error = $"Unexpected character '{c}' in SPDX expression '{input}'.";
            return false;
        }

        if (tokens.Count == 0)
        {
            error = "SPDX expression contains no tokens.";
            return false;
        }

        return true;
    }

    private static bool IsIdentifierChar(char c) =>
        char.IsLetterOrDigit(c) || c is '-' or '.' or '+' or ':';

    private interface ISpdxNode;

    private sealed record SpdxLeaf(string Identifier) : ISpdxNode;

    private sealed record SpdxAnd(ISpdxNode Left, ISpdxNode Right) : ISpdxNode;

    private sealed record SpdxOr(ISpdxNode Left, ISpdxNode Right) : ISpdxNode;

    private sealed class SpdxExpressionParser(List<SpdxToken> tokens)
    {
        private int _pos;

        public bool TryParse(out ISpdxNode? root, out string? error)
        {
            root = ParseOr(out error);
            if (root is null)
            {
                return false;
            }

            if (_pos < tokens.Count)
            {
                error = $"Unexpected trailing token '{tokens[_pos].Text}' in SPDX expression.";
                root = null;
                return false;
            }

            return true;
        }

        private ISpdxNode? ParseOr(out string? error)
        {
            var left = ParseAnd(out error);
            if (left is null)
            {
                return null;
            }

            while (_pos < tokens.Count && tokens[_pos].Kind == SpdxTokenKind.Or)
            {
                _pos++;
                var right = ParseAnd(out error);
                if (right is null)
                {
                    return null;
                }

                left = new SpdxOr(left, right);
            }

            return left;
        }

        private ISpdxNode? ParseAnd(out string? error)
        {
            var left = ParsePrimary(out error);
            if (left is null)
            {
                return null;
            }

            while (_pos < tokens.Count && tokens[_pos].Kind == SpdxTokenKind.And)
            {
                _pos++;
                var right = ParsePrimary(out error);
                if (right is null)
                {
                    return null;
                }

                left = new SpdxAnd(left, right);
            }

            return left;
        }

        private ISpdxNode? ParsePrimary(out string? error)
        {
            if (_pos >= tokens.Count)
            {
                error = "Unexpected end of SPDX expression.";
                return null;
            }

            var current = tokens[_pos];
            if (current.Kind == SpdxTokenKind.LeftParen)
            {
                _pos++;
                var inner = ParseOr(out error);
                if (inner is null)
                {
                    return null;
                }

                if (_pos >= tokens.Count || tokens[_pos].Kind != SpdxTokenKind.RightParen)
                {
                    error = "Unclosed '(' in SPDX expression.";
                    return null;
                }

                _pos++;
                return inner;
            }

            if (current.Kind == SpdxTokenKind.Identifier)
            {
                _pos++;
                string id = current.Text;
                if (_pos < tokens.Count && tokens[_pos].Kind == SpdxTokenKind.With)
                {
                    _pos++;
                    if (_pos >= tokens.Count || tokens[_pos].Kind != SpdxTokenKind.Identifier)
                    {
                        error = $"Expected exception identifier after WITH for '{id}'.";
                        return null;
                    }

                    string exception = tokens[_pos].Text;
                    _pos++;
                    error = null;
                    return new SpdxLeaf($"{id} WITH {exception}");
                }

                error = null;
                return new SpdxLeaf(id);
            }

            error = $"Unexpected token '{current.Text}' in SPDX expression.";
            return null;
        }
    }
}
