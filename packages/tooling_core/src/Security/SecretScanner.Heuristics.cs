using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Cadence.ToolingCore.Security;

public static partial class SecretScanner
{
    private static readonly HashSet<string> NonSecretKeywordValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "true", "false", "null", "none", "nil", "undefined", "yes", "no", "on", "off",
        "empty", "default", "optional", "required", "redacted", "masked", "hidden", "unknown",
        "string", "number", "boolean", "object", "array",
        "todo", "tbd", "n/a", "na", "xxx", "xxxx",
    };

    private static readonly string AsciiDigits = string.Concat(Enumerable.Range(0, 10));
    private static readonly string ReverseAsciiDigits = string.Concat(Enumerable.Range(0, 10).Reverse());

    private static readonly string[] SequentialSequences =
    [
        string.Concat(Enumerable.Repeat("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz" + AsciiDigits + "+/", 2)),
        string.Concat(Enumerable.Repeat("ABCDEFGHIJKLMNOPQRSTUVWXYZ" + AsciiDigits + "+/", 2)),
        string.Concat(Enumerable.Repeat(AsciiDigits + "ABCDEFGHIJKLMNOPQRSTUVWXYZ+/", 2)),
        string.Concat(Enumerable.Repeat(AsciiDigits + "ABCDEFGHIJKLMNOPQRSTUVWXYZ", 2)),
        string.Concat(Enumerable.Repeat(AsciiDigits + "ABCDEF", 6)),
        string.Concat(Enumerable.Repeat("FEDCBA" + ReverseAsciiDigits, 6)),
        string.Concat(Enumerable.Repeat("QWERTYUIOPASDFGHJKLZXCVBNM", 2)),
        string.Concat(Enumerable.Repeat("ZYXWVUTSRQPONMLKJIHGFEDCBA", 2)),
        "ABCDEFGHIJKLMNOPQRSTUVWXYZ=/",
    ];

    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.CultureInvariant)]
    private static partial Regex UuidRegex();

    [GeneratedRegex(@"(?i)(?:^|[^A-Za-z0-9])id(?:s)?['""]?\s*(?::|=)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex PrecedingIdIdentifierRegex();

    [GeneratedRegex(@"(?i)(?:_id|Id|ID|Ids|_ids|Uuid|_uuid|Guid|_guid)['""]?\s*(?::|=)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex PrecedingCamelOrSnakeIdRegex();

    [GeneratedRegex(@"[:=]\s*[A-Za-z_][A-Za-z0-9_.]*\(\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex PrecedingAssignedFunctionCallRegex();

    [GeneratedRegex(@"^ADR-[A-Z]+-\d{8}-[a-z0-9-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex AdrIdRegex();

    private static bool FilteredByCommonHeuristics(string secret, string line, int valueStartIndex)
    {
        return IsNotAlphanumericString(secret) ||
               IsPotentialUuid(secret) ||
               IsPrefixedWithDollarSign(secret) ||
               IsTemplatedSecret(secret) ||
               IsSequentialString(secret) ||
               IsLikelyIdString(line, valueStartIndex) ||
               IsIndirectReference(secret, line, valueStartIndex);
    }

    private static bool IsNotAlphanumericString(string secret) =>
        !secret.Any(char.IsAsciiLetter);

    private static bool IsPotentialUuid(string secret) =>
        UuidRegex().IsMatch(secret);

    private static bool IsPrefixedWithDollarSign(string secret) =>
        secret.StartsWith('$');

    private static bool IsTemplatedSecret(string secret)
    {
        if (secret.Length >= 2 &&
            ((secret[0] == '{' && secret[^1] == '}') ||
             (secret[0] == '<' && secret[^1] == '>') ||
             (secret[0] == '[' && secret[^1] == ']') ||
             (secret[0] == '%' && secret[^1] == '%')))
        {
            return true;
        }

        return secret.Contains("${", StringComparison.Ordinal) ||
               secret.Contains("{{", StringComparison.Ordinal) ||
               secret.Contains("}}", StringComparison.Ordinal);
    }

    private static bool IsSequentialString(string secret)
    {
        string upper = secret.ToUpperInvariant();
        for (int i = 0; i < SequentialSequences.Length; i++)
        {
            string target = i == 0 ? secret : upper;
            if (SequentialSequences[i].Contains(target, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLikelyIdString(string line, int valueStartIndex)
    {
        if (valueStartIndex <= 1)
        {
            return false;
        }

        // Step back over the opening quote
        int prefixLength = valueStartIndex - 1;
        string prefix = line[..prefixLength];
        return PrecedingIdIdentifierRegex().IsMatch(prefix) ||
               PrecedingCamelOrSnakeIdRegex().IsMatch(prefix);
    }

    private static bool IsIndirectReference(string secret, string line, int valueStartIndex)
    {
        // Function call, member lookup, or regex/glob syntax inside value
        if (secret.Contains('(') || secret.Contains(')') ||
            secret.Contains('[') || secret.Contains(']') ||
            secret.Contains('*') || secret.Contains('?'))
        {
            return true;
        }

        if (valueStartIndex > 1)
        {
            string prefix = line[..(valueStartIndex - 1)].TrimEnd();
            if (prefix.EndsWith("env.", StringComparison.OrdinalIgnoreCase) ||
                prefix.EndsWith("GetEnvironment" + "Variable(", StringComparison.Ordinal) ||
                prefix.EndsWith("GetProperty(", StringComparison.Ordinal) ||
                prefix.EndsWith("Header(", StringComparison.OrdinalIgnoreCase) ||
                PrecedingAssignedFunctionCallRegex().IsMatch(prefix))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsFalsePositiveKeywordMatch(string key, string candidate, string line, int valueStartIndex)
    {
        if (NonSecretKeywordValues.Contains(candidate))
        {
            return true;
        }

        // Metadata / routing / schema keys that contain 'secret' or 'password' by domain name, not a literal secret
        if (key.Equals("hashed_secret", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Baseline", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Required", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Directory", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Dir", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("File", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Path", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Route", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Url", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Uri", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Endpoint", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Header", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Label", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Title", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Message", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Description", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Placeholder", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Selector", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Name", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Type", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Field", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Column", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Table", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("EnvVar", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Config", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Policy", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Status", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Error", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Code", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Regex", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Pattern", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Suffix", StringComparison.OrdinalIgnoreCase) ||
            key.EndsWith("Prefix", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // File paths, URLs, CSS selectors, or environment variable names assigned to keyword variables
        if (candidate.StartsWith('/') ||
            candidate.StartsWith("./", StringComparison.Ordinal) ||
            candidate.StartsWith("../", StringComparison.Ordinal) ||
            candidate.StartsWith('#') ||
            candidate.Contains("://", StringComparison.Ordinal) ||
            candidate.EndsWith(".baseline", StringComparison.OrdinalIgnoreCase) ||
            candidate.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
            candidate.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) ||
            candidate.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) ||
            candidate.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
            candidate.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
            candidate.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) ||
            candidate.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
            candidate.EndsWith(".vue", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // ALL_CAPS_SNAKE_CASE identifier names (env var names / enum constants like "AUDIT_LOG_SECRET_KEY")
        if (candidate.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_') && candidate.Contains('_'))
        {
            return true;
        }

        return FilteredByCommonHeuristics(candidate, line, valueStartIndex);
    }

    private static bool IsNonSecretHighEntropyArtifact(string candidate, string line, int valueStartIndex, string rel)
    {
        // Subresource / packageManager integrity digests (sha256-..., sha384-..., sha512-...)
        if (candidate.StartsWith("sha256-", StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith("sha384-", StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith("sha512-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Canonical ADR identifiers (e.g. ADR-SECURITY-20261209-deferred-sig-token-...)
        if (AdrIdRegex().IsMatch(candidate))
        {
            return true;
        }

        // Import/require module specifiers filtered by indirect_reference
        if (valueStartIndex > 1)
        {
            string prefix = line[..(valueStartIndex - 1)].TrimEnd();
            if (prefix.EndsWith("from", StringComparison.Ordinal) ||
                prefix.EndsWith("import", StringComparison.Ordinal) ||
                prefix.EndsWith("require(", StringComparison.Ordinal))
            {
                return true;
            }
        }

        _ = rel;
        return false;
    }
}
