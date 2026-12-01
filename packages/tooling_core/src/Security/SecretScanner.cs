using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Cadence.ToolingCore.Services;

namespace Cadence.ToolingCore.Security;

public record SecretScanFinding(
    string FilePath,
    int LineNumber,
    string PatternName,
    string FindingSnippet,
    string HashedSecret = "",
    string? BaselineType = null)
{
    public string EffectiveBaselineType => BaselineType ?? PatternName;
}

public static partial class SecretScanner
{
    public const double HexEntropyLimit = 3.0;
    public const double Base64EntropyLimit = 4.5;

    private static readonly (string PatternName, Regex Pattern)[] SecretPatterns =
    [
        ("Private Key Header", new Regex(@"-----BEGIN (?:(?:RSA|DSA|EC|OPENSSH|PGP|ENCRYPTED) )?PRIVATE KEY-----", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("AWS Access Key ID", new Regex(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("AWS Secret Key", new Regex(@"(?i)aws_secret_access_key\s*[:=]\s*['""]?([A-Za-z0-9/+=]{40})['""]?", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("GCP API Key", new Regex(@"\bAIza[0-9A-Za-z\-_]{35}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("Azure Storage Account Key", new Regex(@"(?i)AccountKey\s*=\s*([A-Za-z0-9+/]{86}==)", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("GitHub Token", new Regex(@"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{36}\b|\bgithub_pat_[A-Za-z0-9_]{82}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("Slack Token", new Regex(@"\bxox[baprs]-[0-9A-Za-z\-]{10,}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("Stripe Live Secret Key", new Regex(@"\b(?:sk|rk)_live_[0-9A-Za-z]{24,}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("Hardcoded Compliance Secret", new Regex(@"(?i)\b(?:AUDIT_LOG_SECRET_KEY|GATEWAY_SECRET_KEY)\b\s*[:=]\s*['""]([^'""\r\n]{8,})['""]|(development_secret_key_for_rtm_generation)", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
    ];

    private static readonly (string PatternName, string BaselineType, Regex Pattern)[] AdditionalTokenPatterns =
    [
        ("GitLab Token", "GitLab Token", new Regex(@"\bglpat-[0-9a-zA-Z_\-]{20}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("OpenAI Token", "OpenAI Token", new Regex(@"\bsk-[A-Za-z0-9]{20}T3BlbkFJ[A-Za-z0-9]{20}\b|\bsk-proj-[A-Za-z0-9_\-]{48,}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("SendGrid Key", "SendGrid Key", new Regex(@"\bSG\.[A-Za-z0-9_\-]{22}\.[A-Za-z0-9_\-]{43}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("NPM Token", "Npm tokens", new Regex(@"\bnpm_[A-Za-z0-9]{36}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("PyPI Token", "PyPI Token", new Regex(@"\bpypi-AgEIcHlwaS5vcmc[A-Za-z0-9_\-]{50,}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("Square OAuth Secret", "Square OAuth Secret", new Regex(@"\bsq0csp-[0-9A-Za-z\-_]{43}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
        ("Twilio API Key", "Twilio API Key", new Regex(@"\bSK[0-9a-fA-F]{32}\b", RegexOptions.Compiled | RegexOptions.CultureInvariant)),
    ];

    /// <summary>Compiled secret patterns shared with post-build public bundle verification.</summary>
    public static IReadOnlyList<(string PatternName, Regex Pattern)> Patterns => SecretPatterns;

    private static readonly string[] ExcludedDirKeywords =
    [
        ".git", "bin", "obj", "node_modules", ".venv", ".agents", ".cadence", "baselines", "TestResults", "coverage",
    ];

    private static readonly string[] BinaryExtensions =
    [
        ".dll", ".exe", ".pdb", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".ico", ".woff", ".woff2", ".ttf", ".otf",
        ".eot", ".pdf", ".zip", ".gz", ".tar", ".sqlite", ".db",
    ];

    [GeneratedRegex(@"DisplayName = ""[A-Za-z0-9_]+""", RegexOptions.CultureInvariant)]
    private static partial Regex ExcludedLineRegex();

    [GeneratedRegex(@"(?<q>['""])(?<val>[^\r\n]*?)\k<q>", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedStringRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_\-]+\.eyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]*\b", RegexOptions.CultureInvariant)]
    private static partial Regex JwtCandidateRegex();

    [GeneratedRegex(@"://[^:/@\s'""`<>]+:(?<pwd>[^:/@\s'""`<>]+)@", RegexOptions.CultureInvariant)]
    private static partial Regex BasicAuthCandidateRegex();

    [GeneratedRegex(
        @"(?i)(?<kq>['""])?(?<key>(?:[A-Za-z0-9_.\-]*\.)?[A-Za-z0-9_\-]*(?:api_?key|auth_?key|service_?key|account_?key|db_?key|database_?key|priv_?key|private_?key|client_?key|db_?pass|database_?pass|key_?pass|password|passwd|pwd|secret|contrase(?:ñ|n)a|passphrase)[A-Za-z0-9_\-]*)(?:['""])?\s*(?<op>:=|:(?!:)|(?<![=!<>])=(?!=))\s*(?<quote>['""])(?<val>[^\s'""\r\n]{4,})\k<quote>",
        RegexOptions.CultureInvariant)]
    private static partial Regex KeywordQuotedAssignmentRegex();

    public static string ComputeSha1Hex(string secretValue)
    {
        ArgumentNullException.ThrowIfNull(secretValue);
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(secretValue));
        return Convert.ToHexStringLower(hash);
    }

    public static double CalculateShannonEntropy(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return 0.0;
        }

        Span<int> asciiCounts = stackalloc int[128];
        Dictionary<char, int>? nonAsciiCounts = null;
        foreach (char ch in value)
        {
            if (ch < 128)
            {
                asciiCounts[ch]++;
            }
            else
            {
                nonAsciiCounts ??= [];
                nonAsciiCounts[ch] = nonAsciiCounts.GetValueOrDefault(ch) + 1;
            }
        }

        double entropy = 0.0;
        double length = value.Length;
        for (int i = 0; i < asciiCounts.Length; i++)
        {
            int count = asciiCounts[i];
            if (count > 0)
            {
                double p = count / length;
                entropy -= p * Math.Log2(p);
            }
        }

        if (nonAsciiCounts is not null)
        {
            foreach (int count in nonAsciiCounts.Values)
            {
                double p = count / length;
                entropy -= p * Math.Log2(p);
            }
        }

        return entropy;
    }

    public static double CalculateHexShannonEntropy(ReadOnlySpan<char> value)
    {
        if (value.Length <= 1)
        {
            return 0.0;
        }

        double entropy = CalculateShannonEntropy(value);
        bool allDigits = true;
        foreach (char ch in value)
        {
            if (!char.IsAsciiDigit(ch))
            {
                allDigits = false;
                break;
            }
        }

        if (allDigits)
        {
            entropy -= 1.2 / Math.Log2(value.Length);
        }

        return entropy;
    }

    public static List<SecretScanFinding> ScanFiles(
        string repoRoot,
        IEnumerable<string> filesToScan,
        GitIndexReader? indexReader = null)
    {
        ArgumentNullException.ThrowIfNull(repoRoot);
        ArgumentNullException.ThrowIfNull(filesToScan);

        var findings = new List<SecretScanFinding>();

        foreach (var file in filesToScan)
        {
            string? rel;
            if (indexReader is not null)
            {
                rel = GitIndexReader.TryNormalizeRelativePath(repoRoot, file);
                if (string.IsNullOrEmpty(rel) || !indexReader.FileExists(rel))
                {
                    continue;
                }
            }
            else
            {
                if (!File.Exists(file))
                {
                    continue;
                }

                rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            }

            if (ShouldExcludePath(rel))
            {
                continue;
            }

            try
            {
                IEnumerable<string> lines;
                if (indexReader is not null)
                {
                    if (!indexReader.TryReadLines(rel, out string[] indexedLines))
                    {
                        continue;
                    }

                    lines = indexedLines;
                }
                else
                {
                    lines = File.ReadLines(file);
                }

                int lineNum = 1;
                foreach (var line in lines)
                {
                    ScanLine(rel, lineNum, line, findings);
                    lineNum++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Skip unreadable files
            }
        }

        return findings;
    }

    private static bool ShouldExcludePath(string rel)
    {
        var pathParts = rel.Split('/');
        if (pathParts.Any(p => ExcludedDirKeywords.Contains(p, StringComparer.OrdinalIgnoreCase)) ||
            rel.StartsWith("docs/SDLC/runs/", StringComparison.OrdinalIgnoreCase) ||
            rel.EndsWith("SecretScanner.cs", StringComparison.OrdinalIgnoreCase) ||
            rel.EndsWith("SecretScanner.Heuristics.cs", StringComparison.OrdinalIgnoreCase) ||
            rel.EndsWith("SecurityAuditorService.cs", StringComparison.OrdinalIgnoreCase) ||
            SecretsBaselineCleanerService.IsExcludedFile(rel) ||
            IsSwaggerOrLockFile(rel))
        {
            return true;
        }

        string filename = Path.GetFileName(rel);
        return filename == ".secrets.baseline" ||
               BinaryExtensions.Any(ext => filename.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSwaggerOrLockFile(string rel)
    {
        string fileName = Path.GetFileName(rel);
        if (fileName is "Cargo.lock" or "Gemfile.lock" or "poetry.lock" or "composer.lock" or "Pipfile.lock" or "packages.lock.json")
        {
            return true;
        }

        return (fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)) &&
               fileName.Contains("swagger", StringComparison.OrdinalIgnoreCase);
    }

    private static void ScanLine(string rel, int lineNum, string line, List<SecretScanFinding> findings)
    {
        if (string.IsNullOrWhiteSpace(line) ||
            line.Contains("pragma: allowlist secret", StringComparison.OrdinalIgnoreCase) ||
            ExcludedLineRegex().IsMatch(line))
        {
            return;
        }

        string snippet = line.Trim();
        var claimedSpans = new List<(int Start, int End)>();

        // 1. Explicit high-confidence token and header patterns (preserved in SecretScanner.Patterns)
        foreach (var (patternName, regex) in SecretPatterns)
        {
            foreach (Match match in regex.Matches(line))
            {
                if (!match.Success)
                {
                    continue;
                }

                claimedSpans.Add((match.Index, match.Index + match.Length));
                string secretToken = ExtractPrimaryTokenSecret(patternName, match);
                string baselineType = patternName == "Private Key Header" ? "Private Key" : patternName;
                findings.Add(new SecretScanFinding(
                    FilePath: rel,
                    LineNumber: lineNum,
                    PatternName: patternName,
                    FindingSnippet: snippet,
                    HashedSecret: ComputeSha1Hex(secretToken),
                    BaselineType: baselineType));
            }
        }

        foreach (var (patternName, baselineType, regex) in AdditionalTokenPatterns)
        {
            foreach (Match match in regex.Matches(line))
            {
                if (!match.Success || OverlapsAny(claimedSpans, match.Index, match.Index + match.Length))
                {
                    continue;
                }

                claimedSpans.Add((match.Index, match.Index + match.Length));
                findings.Add(new SecretScanFinding(
                    FilePath: rel,
                    LineNumber: lineNum,
                    PatternName: patternName,
                    FindingSnippet: snippet,
                    HashedSecret: ComputeSha1Hex(match.Value),
                    BaselineType: baselineType));
            }
        }

        // 2. JSON Web Token (JwtTokenDetector)
        foreach (Match match in JwtCandidateRegex().Matches(line))
        {
            if (!match.Success || OverlapsAny(claimedSpans, match.Index, match.Index + match.Length))
            {
                continue;
            }

            if (IsFormallyValidJwt(match.Value))
            {
                claimedSpans.Add((match.Index, match.Index + match.Length));
                findings.Add(new SecretScanFinding(
                    FilePath: rel,
                    LineNumber: lineNum,
                    PatternName: "JSON Web Token",
                    FindingSnippet: snippet,
                    HashedSecret: ComputeSha1Hex(match.Value),
                    BaselineType: "JSON Web Token"));
            }
        }

        // 3. Basic Auth Credentials (BasicAuthDetector)
        foreach (Match match in BasicAuthCandidateRegex().Matches(line))
        {
            Group pwdGroup = match.Groups["pwd"];
            if (!pwdGroup.Success)
            {
                continue;
            }

            string password = pwdGroup.Value;
            if (FilteredByCommonHeuristics(password, line, pwdGroup.Index))
            {
                continue;
            }

            claimedSpans.Add((match.Index, match.Index + match.Length));
            findings.Add(new SecretScanFinding(
                FilePath: rel,
                LineNumber: lineNum,
                PatternName: "Basic Auth Credentials",
                FindingSnippet: snippet,
                HashedSecret: ComputeSha1Hex(password),
                BaselineType: "Basic Auth Credentials"));
        }

        // 4. Secret Keyword (KeywordDetector)
        foreach (Match match in KeywordQuotedAssignmentRegex().Matches(line))
        {
            string key = match.Groups["key"].Value;
            string op = match.Groups["op"].Value;
            Group valGroup = match.Groups["val"];
            string candidate = valGroup.Value;

            // Unquoted `key: "value"` is valid at YAML line start (not in C# named arguments or mid-line expressions)
            if (op == ":" && !match.Groups["kq"].Success &&
                (rel.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || !IsYamlLineKeyPrefix(line.AsSpan(0, match.Index))))
            {
                continue;
            }

            // Vue / HTML dynamic attribute bindings like `:password-reentry-required="expr"` bind JS identifiers, not literals
            if (op == "=" && match.Index > 0 && line[match.Index - 1] == ':')
            {
                continue;
            }

            if (OverlapsAny(claimedSpans, valGroup.Index, valGroup.Index + valGroup.Length))
            {
                continue;
            }

            if (IsFalsePositiveKeywordMatch(key, candidate, line, valGroup.Index))
            {
                continue;
            }

            findings.Add(new SecretScanFinding(
                FilePath: rel,
                LineNumber: lineNum,
                PatternName: "Secret Keyword",
                FindingSnippet: snippet,
                HashedSecret: ComputeSha1Hex(candidate),
                BaselineType: "Secret Keyword"));
        }

        // 5 & 6. Quoted High Entropy Strings (Hex limit 3.0, Base64 limit 4.5)
        foreach (Match match in QuotedStringRegex().Matches(line))
        {
            Group valGroup = match.Groups["val"];
            string candidate = valGroup.Value;
            if (candidate.Length < 16 || OverlapsAny(claimedSpans, valGroup.Index, valGroup.Index + valGroup.Length))
            {
                continue;
            }

            if (IsHexCandidate(candidate) &&
                CalculateHexShannonEntropy(candidate) >= HexEntropyLimit &&
                !FilteredByCommonHeuristics(candidate, line, valGroup.Index))
            {
                claimedSpans.Add((valGroup.Index, valGroup.Index + valGroup.Length));
                findings.Add(new SecretScanFinding(
                    FilePath: rel,
                    LineNumber: lineNum,
                    PatternName: "Hex High Entropy String",
                    FindingSnippet: snippet,
                    HashedSecret: ComputeSha1Hex(candidate),
                    BaselineType: "Hex High Entropy String"));
                continue;
            }

            if (IsBase64Candidate(candidate) &&
                CalculateShannonEntropy(candidate) >= Base64EntropyLimit &&
                !FilteredByCommonHeuristics(candidate, line, valGroup.Index) &&
                !IsNonSecretHighEntropyArtifact(candidate, line, valGroup.Index, rel))
            {
                findings.Add(new SecretScanFinding(
                    FilePath: rel,
                    LineNumber: lineNum,
                    PatternName: "Base64 High Entropy String",
                    FindingSnippet: snippet,
                    HashedSecret: ComputeSha1Hex(candidate),
                    BaselineType: "Base64 High Entropy String"));
            }
        }
    }

    private static bool IsYamlLineKeyPrefix(ReadOnlySpan<char> prefix)
    {
        ReadOnlySpan<char> trimmed = prefix.Trim();
        return trimmed.IsEmpty || trimmed.SequenceEqual("-");
    }

    private static bool IsHexCandidate(ReadOnlySpan<char> value)
    {
        if (value.Length < 16)
        {
            return false;
        }

        foreach (char ch in value)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsBase64Candidate(ReadOnlySpan<char> value)
    {
        if (value.Length < 20)
        {
            return false;
        }

        foreach (char ch in value)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '+' or '/' or '=' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static string ExtractPrimaryTokenSecret(string patternName, Match match)
    {
        if (patternName == "Private Key Header")
        {
            return match.Value.Trim('-');
        }

        for (int i = 1; i < match.Groups.Count; i++)
        {
            if (match.Groups[i].Success && !string.IsNullOrEmpty(match.Groups[i].Value))
            {
                return match.Groups[i].Value;
            }
        }

        return match.Value;
    }

    private static bool OverlapsAny(List<(int Start, int End)> spans, int start, int end)
    {
        foreach (var (s, e) in spans)
        {
            if (start < e && end > s)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsFormallyValidJwt(string token)
    {
        string[] parts = token.Split('.');
        if (parts.Length != 3)
        {
            return false;
        }

        return TryParseBase64UrlJsonObject(parts[0]) && TryParseBase64UrlJsonObject(parts[1]);
    }

    private static bool TryParseBase64UrlJsonObject(string segment)
    {
        if (string.IsNullOrEmpty(segment))
        {
            return false;
        }

        string padded = segment.Replace('-', '+').Replace('_', '/');
        int mod = padded.Length % 4;
        if (mod == 2) padded += "==";
        else if (mod == 3) padded += "=";
        else if (mod == 1) return false;

        try
        {
            byte[] bytes = Convert.FromBase64String(padded);
            using var doc = JsonDocument.Parse(bytes);
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch
        {
            return false;
        }
    }
}
