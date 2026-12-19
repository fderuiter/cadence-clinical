#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

using Cadence.Kernel.Time;
using Cadence.ToolingCore.Primitives;

namespace Cadence.ToolingCore.Services;

/// <summary>
/// Native AOT-safe SPDX license policy validator across resolved .NET (NuGet) and frontend (pnpm) dependency graphs.
/// Evaluates compound SPDX expressions against <c>docs/SDLC/license_policy.json</c> and fails closed on missing,
/// disallowed, expired, or scope-violating licenses.
/// </summary>
public static partial class LicenseComplianceService
{
    /// <summary>Repository-relative path to the version-controlled SPDX license policy ledger.</summary>
    public const string PolicyRelativePath = "docs/SDLC/license_policy.json";

    private static readonly HashSet<string> ValidEcosystems = new(StringComparer.OrdinalIgnoreCase)
    {
        "nuget",
        "pnpm",
    };

    private static readonly HashSet<string> ValidExemptionScopes = new(StringComparer.OrdinalIgnoreCase)
    {
        "build-time-only",
        "test-only",
    };

    /// <summary>Root schema for <c>docs/SDLC/license_policy.json</c>.</summary>
    public sealed class LicensePolicyDocument
    {
        /// <summary>Schema version string (currently <c>1.0.0</c>).</summary>
        [JsonPropertyName("schema_version")]
        public string SchemaVersion { get; set; } = string.Empty;

        /// <summary>Explicitly permitted SPDX license identifiers.</summary>
        [JsonPropertyName("allowlist")]
        public List<string> Allowlist { get; set; } = [];

        /// <summary>Explicitly prohibited SPDX license identifiers or prefix globs (e.g. <c>GPL-*</c>).</summary>
        [JsonPropertyName("denylist")]
        public List<string> Denylist { get; set; } = [];

        /// <summary>Scoped, time-bounded package exemptions for non-runtime dependencies.</summary>
        [JsonPropertyName("exemptions")]
        public List<LicenseExemptionRecord> Exemptions { get; set; } = [];
    }

    /// <summary>A schema-validated exemption entry in <c>docs/SDLC/license_policy.json</c>.</summary>
    public sealed class LicenseExemptionRecord
    {
        /// <summary>NuGet or npm package identifier.</summary>
        [JsonPropertyName("package_id")]
        public string PackageId { get; set; } = string.Empty;

        /// <summary>Target package ecosystem (<c>nuget</c> or <c>pnpm</c>).</summary>
        [JsonPropertyName("ecosystem")]
        public string Ecosystem { get; set; } = string.Empty;

        /// <summary>Exact version or version prefix constraint (e.g. <c>10.6.0.109712</c> or <c>10.6.*</c>).</summary>
        [JsonPropertyName("version_constraint")]
        public string VersionConstraint { get; set; } = string.Empty;

        /// <summary>Declared SPDX expression or LicenseRef for the exempted package.</summary>
        [JsonPropertyName("spdx_expression")]
        public string SpdxExpression { get; set; } = string.Empty;

        /// <summary>Allowed usage scope (<c>build-time-only</c> or <c>test-only</c>).</summary>
        [JsonPropertyName("scope")]
        public string Scope { get; set; } = string.Empty;

        /// <summary>Audit justification explaining why the exemption is safe for GxP compliance.</summary>
        [JsonPropertyName("justification")]
        public string Justification { get; set; } = string.Empty;

        /// <summary>Approver handle (e.g. <c>@fderuiter</c>).</summary>
        [JsonPropertyName("approved_by")]
        public string ApprovedBy { get; set; } = string.Empty;

        /// <summary>ISO-8601 UTC timestamp when the exemption expires and must be re-reviewed.</summary>
        [JsonPropertyName("review_due_utc")]
        public string ReviewDueUtc { get; set; } = string.Empty;
    }

    /// <summary>Represents a resolved package license violation or metadata failure.</summary>
    public sealed record LicenseFinding(
        string Ecosystem,
        string PackageId,
        string Version,
        string SpdxExpression,
        string Reason);

    /// <summary>Validates <c>docs/SDLC/license_policy.json</c> and scans resolved .NET and pnpm dependency graphs.</summary>
    /// <param name="repoRoot">Optional repository root path (defaults to discovering <c>Cadence.slnx</c>).</param>
    /// <param name="targetFiles">Optional explicit file list; an empty list returns <c>0</c> as a no-op.</param>
    /// <param name="preCommit">When <c>true</c>, validates policy offline and scans only ecosystems touched by staged files.</param>
    /// <param name="indexReader">Optional staged Git index reader for pre-commit mode.</param>
    /// <param name="clock">Optional UTC clock for exemption expiry validation (defaults to <see cref="SystemClock.Instance"/>).</param>
    /// <returns><c>0</c> on full compliance; <c>1</c> on any policy, scope, metadata, or license violation.</returns>
    public static int ValidateLicenses(
        string? repoRoot = null,
        IEnumerable<string>? targetFiles = null,
        bool preCommit = false,
        GitIndexReader? indexReader = null,
        IClock? clock = null)
    {
        var explicitFiles = targetFiles?.ToList();
        if (explicitFiles is { Count: 0 })
        {
            return 0;
        }

        repoRoot ??= WorkspacePrimitives.FindRepoRoot();
        DateTimeOffset utcNow = (clock ?? SystemClock.Instance).UtcNow;

        var reader = GitIndexReader.ResolvePreCommitReader(repoRoot, preCommit, indexReader, out var ownedReader);
        using (ownedReader)
        {
            var (policy, policyErrors) = LoadAndValidateScopedPolicy(repoRoot, reader, utcNow);
            if (policy is null || policyErrors.Count > 0)
            {
                Console.WriteLine("[ERROR] SPDX license policy validation failed:");
                foreach (string error in policyErrors)
                {
                    Console.WriteLine($"  ✖ {error}");
                }

                return 1;
            }

            bool scanDotNet = true;
            bool scanPnpm = true;
            if (preCommit || explicitFiles is not null)
            {
                IReadOnlyList<string> candidateFiles = explicitFiles ?? PreCommitOpenApiService.GetStagedFiles(repoRoot);
                (scanDotNet, scanPnpm) = ClassifyAffectedEcosystems(repoRoot, candidateFiles);
                if (!scanDotNet && !scanPnpm)
                {
                    Console.WriteLine("✔ License policy ledger is valid and no dependency manifests or lockfiles are affected; skipping ecosystem scans.");
                    return 0;
                }
            }

            var findings = new List<LicenseFinding>();
            int nugetChecked = 0;
            int pnpmChecked = 0;

            if (scanDotNet)
            {
                nugetChecked = ScanDotNetEcosystem(repoRoot, policy, findings);
            }

            if (scanPnpm)
            {
                pnpmChecked = ScanPnpmEcosystem(repoRoot, policy, findings);
            }

            if (findings.Count > 0)
            {
                Console.WriteLine($"[LICENSE VIOLATION] {findings.Count} SPDX license compliance issue(s) detected (checked {nugetChecked} NuGet, {pnpmChecked} pnpm packages):");
                foreach (var finding in findings
                    .OrderBy(f => f.Ecosystem, StringComparer.Ordinal)
                    .ThenBy(f => f.PackageId, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(f => f.Version, StringComparer.Ordinal))
                {
                    Console.WriteLine($"  ✖ [{finding.Ecosystem}] {finding.PackageId}@{finding.Version} (SPDX: '{finding.SpdxExpression}'): {finding.Reason}");
                }

                Console.WriteLine("  Remediation: Replace or pin the dependency to an allowlisted permissive license, or add a time-bounded build-time-only/test-only exemption in docs/SDLC/license_policy.json.");
                return 1;
            }

            Console.WriteLine($"✔ SPDX license compliance passed ({nugetChecked} NuGet packages, {pnpmChecked} pnpm packages, {policy.Exemptions.Count} active exemption(s)).");
            return 0;
        }
    }

    /// <summary>Determines which ecosystems need scanning based on a list of modified or staged file paths.</summary>
    public static (bool ScanDotNet, bool ScanPnpm) ClassifyAffectedEcosystems(string repoRoot, IEnumerable<string> files)
    {
        bool scanDotNet = false;
        bool scanPnpm = false;

        foreach (string rawFile in files)
        {
            string? rel = GitIndexReader.TryNormalizeRelativePath(repoRoot, rawFile);
            if (string.IsNullOrEmpty(rel))
            {
                continue;
            }

            if (string.Equals(rel, PolicyRelativePath, StringComparison.OrdinalIgnoreCase))
            {
                return (true, true);
            }

            if (IsDotNetLicenseTrigger(rel))
            {
                scanDotNet = true;
            }

            if (IsPnpmLicenseTrigger(rel))
            {
                scanPnpm = true;
            }

            if (scanDotNet && scanPnpm)
            {
                return (true, true);
            }
        }

        return (scanDotNet, scanPnpm);
    }

    /// <summary>Loads and validates a license policy JSON document from disk.</summary>
    public static (LicensePolicyDocument? Policy, List<string> Errors) LoadAndValidatePolicy(string policyPath, DateTimeOffset utcNow)
    {
        if (!File.Exists(policyPath))
        {
            return (null, [$"Missing SPDX license policy ledger at '{policyPath}'."]);
        }

        try
        {
            string json = File.ReadAllText(policyPath);
            return ParseAndValidatePolicyJson(json, utcNow);
        }
        catch (IOException ex)
        {
            return (null, [$"Could not read '{policyPath}': {ex.Message}"]);
        }
    }

    /// <summary>Parses and validates raw <c>license_policy.json</c> content against schema and expiry rules.</summary>
    public static (LicensePolicyDocument? Policy, List<string> Errors) ParseAndValidatePolicyJson(string json, DateTimeOffset utcNow)
    {
        var errors = new List<string>();
        LicensePolicyDocument? policy;
        try
        {
            policy = JsonSerializer.Deserialize(json, LicensePolicyJsonContext.Default.LicensePolicyDocument);
        }
        catch (JsonException ex)
        {
            errors.Add($"Invalid JSON in {PolicyRelativePath}: {ex.Message}");
            return (null, errors);
        }

        if (policy is null)
        {
            errors.Add($"{PolicyRelativePath} deserialized to null.");
            return (null, errors);
        }

        if (!string.Equals(policy.SchemaVersion, "1.0.0", StringComparison.Ordinal))
        {
            errors.Add($"Unsupported schema_version '{policy.SchemaVersion}'; expected '1.0.0'.");
        }

        if (policy.Allowlist is null || policy.Allowlist.Count == 0)
        {
            errors.Add("Policy must declare a non-empty 'allowlist' of SPDX identifiers.");
        }
        else if (policy.Allowlist.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add("Policy 'allowlist' must not contain blank entries.");
        }

        if (policy.Denylist is null || policy.Denylist.Count == 0)
        {
            errors.Add("Policy must declare a non-empty 'denylist' of disallowed SPDX identifiers/patterns.");
        }
        else if (policy.Denylist.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add("Policy 'denylist' must not contain blank entries.");
        }

        if (policy.Exemptions is not null)
        {
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < policy.Exemptions.Count; i++)
            {
                ValidateExemption(policy.Exemptions[i], i, utcNow, seenKeys, errors);
            }
        }

        return (policy, errors);
    }

    private static (LicensePolicyDocument? Policy, List<string> Errors) LoadAndValidateScopedPolicy(
        string repoRoot,
        GitIndexReader? reader,
        DateTimeOffset utcNow)
    {
        if (reader is { HasAuthoritativeIndex: true })
        {
            if (!reader.FileExists(PolicyRelativePath))
            {
                return (null, [$"Missing staged SPDX license policy ledger '{PolicyRelativePath}'."]);
            }

            if (reader.TryReadText(PolicyRelativePath, out string stagedJson))
            {
                return ParseAndValidatePolicyJson(stagedJson, utcNow);
            }

            return (null, [$"Could not read staged SPDX license policy ledger '{PolicyRelativePath}'."]);
        }

        string diskPath = Path.Combine(repoRoot, PolicyRelativePath.Replace('/', Path.DirectorySeparatorChar));
        return LoadAndValidatePolicy(diskPath, utcNow);
    }

    private static void ValidateExemption(
        LicenseExemptionRecord exemption,
        int index,
        DateTimeOffset utcNow,
        HashSet<string> seenKeys,
        List<string> errors)
    {
        string prefix = $"exemptions[{index}]";
        if (string.IsNullOrWhiteSpace(exemption.PackageId))
        {
            errors.Add($"{prefix}: 'package_id' is required.");
        }

        if (string.IsNullOrWhiteSpace(exemption.Ecosystem) || !ValidEcosystems.Contains(exemption.Ecosystem.Trim()))
        {
            errors.Add($"{prefix}: 'ecosystem' must be 'nuget' or 'pnpm' (got '{exemption.Ecosystem}').");
        }

        if (string.IsNullOrWhiteSpace(exemption.VersionConstraint))
        {
            errors.Add($"{prefix}: 'version_constraint' is required.");
        }

        if (string.IsNullOrWhiteSpace(exemption.SpdxExpression))
        {
            errors.Add($"{prefix}: 'spdx_expression' is required.");
        }

        if (string.IsNullOrWhiteSpace(exemption.Scope) || !ValidExemptionScopes.Contains(exemption.Scope.Trim()))
        {
            errors.Add($"{prefix}: 'scope' must be 'build-time-only' or 'test-only' (got '{exemption.Scope}').");
        }

        if (string.IsNullOrWhiteSpace(exemption.Justification) || exemption.Justification.Trim().Length < 10)
        {
            errors.Add($"{prefix}: 'justification' must be a meaningful explanation (>= 10 chars).");
        }

        if (string.IsNullOrWhiteSpace(exemption.ApprovedBy))
        {
            errors.Add($"{prefix}: 'approved_by' is required.");
        }

        if (string.IsNullOrWhiteSpace(exemption.ReviewDueUtc) ||
            !DateTimeOffset.TryParse(
                exemption.ReviewDueUtc,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset reviewDue))
        {
            errors.Add($"{prefix}: 'review_due_utc' must be a valid ISO-8601 UTC timestamp (got '{exemption.ReviewDueUtc}').");
        }
        else if (reviewDue < utcNow)
        {
            errors.Add($"{prefix} ({exemption.PackageId}): exemption review_due_utc '{exemption.ReviewDueUtc}' has expired.");
        }

        string uniqueKey = $"{exemption.Ecosystem}:{exemption.PackageId}:{exemption.VersionConstraint}";
        if (!string.IsNullOrWhiteSpace(exemption.PackageId) && !seenKeys.Add(uniqueKey))
        {
            errors.Add($"{prefix}: duplicate exemption for '{uniqueKey}'.");
        }
    }

    private static LicenseExemptionRecord? FindMatchingExemption(
        LicensePolicyDocument policy,
        string ecosystem,
        string packageId,
        string version)
    {
        if (policy.Exemptions is null || policy.Exemptions.Count == 0)
        {
            return null;
        }

        foreach (var exemption in policy.Exemptions)
        {
            if (!string.Equals(exemption.Ecosystem, ecosystem, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.Equals(exemption.PackageId, packageId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (MatchesVersionConstraint(version, exemption.VersionConstraint))
            {
                return exemption;
            }
        }

        return null;
    }

    internal static bool MatchesVersionConstraint(string version, string constraint)
    {
        string trimmedVersion = version.Trim();
        string trimmedConstraint = constraint.Trim();
        if (trimmedConstraint.EndsWith('*'))
        {
            string prefix = trimmedConstraint[..^1];
            return trimmedVersion.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(trimmedVersion, trimmedConstraint, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDotNetLicenseTrigger(string relativePath)
    {
        if (relativePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
            relativePath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) ||
            relativePath.EndsWith(".packages.lock.json", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string fileName = Path.GetFileName(relativePath);
        return string.Equals(fileName, "Directory.Packages.props", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "Directory.Build.props", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "Directory.Build.targets", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "NuGet.Config", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPnpmLicenseTrigger(string relativePath)
    {
        if (relativePath.StartsWith("node_modules/", StringComparison.OrdinalIgnoreCase) ||
            relativePath.Contains("/node_modules/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string fileName = Path.GetFileName(relativePath);
        return string.Equals(fileName, "pnpm-lock.yaml", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "pnpm-workspace.yaml", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "package.json", StringComparison.OrdinalIgnoreCase);
    }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = false, ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(LicenseComplianceService.LicensePolicyDocument))]
internal sealed partial class LicensePolicyJsonContext : JsonSerializerContext;
