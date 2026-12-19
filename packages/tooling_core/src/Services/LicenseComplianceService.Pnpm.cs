#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Cadence.ToolingCore.Services;

public static partial class LicenseComplianceService
{
    private sealed class PnpmLockedPackage(string packageId, string version)
    {
        public string PackageId { get; } = packageId;
        public string Version { get; } = version;
        public List<string>? OsConstraints { get; set; }
        public List<string>? CpuConstraints { get; set; }
        public List<string>? LibcConstraints { get; set; }
    }

    private static int ScanPnpmEcosystem(
        string repoRoot,
        LicensePolicyDocument policy,
        List<LicenseFinding> findings)
    {
        string lockfilePath = Path.Combine(repoRoot, DependencyValidatorService.PnpmLockRelativePath);
        if (!File.Exists(lockfilePath))
        {
            return 0;
        }

        string nodeModulesDir = Path.Combine(repoRoot, "node_modules");
        if (!Directory.Exists(nodeModulesDir))
        {
            findings.Add(new LicenseFinding(
                "pnpm",
                "<node_modules-missing>",
                "0.0.0",
                "<missing>",
                "pnpm-lock.yaml exists but node_modules/ is missing. Run 'pnpm install --frozen-lockfile' before running license compliance."));
            return 0;
        }

        var lockedPackages = ParsePnpmLockfilePackages(lockfilePath);
        if (lockedPackages.Count == 0)
        {
            findings.Add(new LicenseFinding(
                "pnpm",
                "<pnpm-lock-empty>",
                "0.0.0",
                "<missing>",
                "pnpm-lock.yaml contains zero resolved packages in its 'packages:' section."));
            return 0;
        }

        var installedLicenses = IndexNodeModulesLicenses(nodeModulesDir);
        var runtimeDependencies = CollectWorkspaceRuntimeDependencies(repoRoot);
        int auditedCount = 0;

        foreach (PnpmLockedPackage pkg in lockedPackages)
        {
            var exemption = FindMatchingExemption(policy, "pnpm", pkg.PackageId, pkg.Version);
            if (exemption is not null)
            {
                auditedCount++;
                ValidatePnpmExemptionScope(pkg.PackageId, pkg.Version, exemption, runtimeDependencies, findings);
                continue;
            }

            if (!installedLicenses.TryGetValue((pkg.PackageId, pkg.Version), out string? spdx) &&
                !installedLicenses.TryGetValue((pkg.PackageId, "*"), out spdx))
            {
                if (IsExcludedForCurrentHost(pkg))
                {
                    continue;
                }

                auditedCount++;
                findings.Add(new LicenseFinding(
                    "pnpm",
                    pkg.PackageId,
                    pkg.Version,
                    "<missing>",
                    "Package is declared in pnpm-lock.yaml but its package.json was not found under node_modules/."));
                continue;
            }

            auditedCount++;
            if (string.IsNullOrWhiteSpace(spdx))
            {
                findings.Add(new LicenseFinding(
                    "pnpm",
                    pkg.PackageId,
                    pkg.Version,
                    "<missing>",
                    "package.json does not declare a 'license' or 'licenses' SPDX field."));
                continue;
            }

            var eval = EvaluateSpdxExpression(spdx, policy.Allowlist, policy.Denylist);
            if (!eval.IsAllowed)
            {
                findings.Add(new LicenseFinding("pnpm", pkg.PackageId, pkg.Version, spdx, eval.Reason));
            }
        }

        return auditedCount;
    }

    private static List<PnpmLockedPackage> ParsePnpmLockfilePackages(string lockfilePath)
    {
        var results = new List<PnpmLockedPackage>();
        var seen = new HashSet<(string, string)>();
        bool inPackagesSection = false;
        PnpmLockedPackage? current = null;

        foreach (string rawLine in File.ReadLines(lockfilePath))
        {
            if (rawLine.Length == 0 || rawLine[0] == '#')
            {
                continue;
            }

            if (!char.IsWhiteSpace(rawLine[0]))
            {
                inPackagesSection = rawLine.TrimEnd() == "packages:";
                current = null;
                continue;
            }

            if (!inPackagesSection)
            {
                continue;
            }

            // pnpm-lock.yaml v9 lists resolved packages at 2-space indent: "  pkg@1.2.3:" or "  '@scope/pkg@1.2.3':"
            if (rawLine.Length > 2 && rawLine[0] == ' ' && rawLine[1] == ' ' && rawLine[2] != ' ')
            {
                current = null;
                string key = rawLine.Trim();
                if (!key.EndsWith(':'))
                {
                    continue;
                }

                key = key[..^1].Trim();
                if ((key.StartsWith('\'') && key.EndsWith('\'')) || (key.StartsWith('"') && key.EndsWith('"')))
                {
                    key = key[1..^1];
                }

                // Strip peer-dependency suffix like "(react@18.0.0)" if present.
                int parenIdx = key.IndexOf('(');
                if (parenIdx > 0)
                {
                    key = key[..parenIdx];
                }

                // Strip leading '/' from lockfile v6 format if ever encountered.
                if (key.StartsWith('/'))
                {
                    key = key[1..];
                }

                int atIdx = key.LastIndexOf('@');
                if (atIdx <= 0 || atIdx == key.Length - 1)
                {
                    continue;
                }

                string packageId = key[..atIdx];
                string version = key[(atIdx + 1)..];
                if (seen.Add((packageId, version)))
                {
                    current = new PnpmLockedPackage(packageId, version);
                    results.Add(current);
                }

                continue;
            }

            if (current is not null && rawLine.StartsWith("    ", StringComparison.Ordinal) && rawLine.Length > 4 && rawLine[4] != ' ')
            {
                string trimmed = rawLine.Trim();
                if (trimmed.StartsWith("os:", StringComparison.Ordinal))
                {
                    current.OsConstraints = ParseInlineYamlList(trimmed["os:".Length..]);
                }
                else if (trimmed.StartsWith("cpu:", StringComparison.Ordinal))
                {
                    current.CpuConstraints = ParseInlineYamlList(trimmed["cpu:".Length..]);
                }
                else if (trimmed.StartsWith("libc:", StringComparison.Ordinal))
                {
                    current.LibcConstraints = ParseInlineYamlList(trimmed["libc:".Length..]);
                }
            }
        }

        return results;
    }

    private static List<string> ParseInlineYamlList(string rawValue)
    {
        string value = rawValue.Trim();
        if (value.StartsWith('[') && value.EndsWith(']'))
        {
            value = value[1..^1];
        }

        var items = new List<string>();
        foreach (string part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string cleaned = part.Trim('\'', '"');
            if (!string.IsNullOrWhiteSpace(cleaned))
            {
                items.Add(cleaned);
            }
        }

        return items;
    }

    private static bool IsExcludedForCurrentHost(PnpmLockedPackage pkg)
    {
        string hostOs = "unknown";
        if (OperatingSystem.IsLinux())
        {
            hostOs = "linux";
        }
        else if (OperatingSystem.IsMacOS())
        {
            hostOs = "darwin";
        }
        else if (OperatingSystem.IsWindows())
        {
            hostOs = "win32";
        }

        string hostCpu = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "ia32",
            Architecture.Arm => "arm",
            _ => "unknown",
        };

        if (pkg.OsConstraints is { Count: > 0 } && !MatchesPlatformList(pkg.OsConstraints, hostOs))
        {
            return true;
        }

        if (pkg.CpuConstraints is { Count: > 0 } && !MatchesPlatformList(pkg.CpuConstraints, hostCpu))
        {
            return true;
        }

        if (pkg.LibcConstraints is { Count: > 0 } && OperatingSystem.IsLinux())
        {
            string hostLibc = File.Exists("/lib/ld-musl-x86_64.so.1") || File.Exists("/lib/ld-musl-aarch64.so.1")
                ? "musl"
                : "glibc";
            if (!MatchesPlatformList(pkg.LibcConstraints, hostLibc))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesPlatformList(List<string> constraints, string current)
    {
        bool hasPositive = false;
        bool matchedPositive = false;
        foreach (string item in constraints)
        {
            if (item.StartsWith('!'))
            {
                if (string.Equals(item[1..], current, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            else
            {
                hasPositive = true;
                if (string.Equals(item, current, StringComparison.OrdinalIgnoreCase))
                {
                    matchedPositive = true;
                }
            }
        }

        return !hasPositive || matchedPositive;
    }

    private static Dictionary<(string PackageId, string Version), string?> IndexNodeModulesLicenses(string nodeModulesDir)
    {
        var map = new Dictionary<(string PackageId, string Version), string?>();

        string pnpmStore = Path.Combine(nodeModulesDir, ".pnpm");
        if (Directory.Exists(pnpmStore))
        {
            foreach (string entryDir in Directory.EnumerateDirectories(pnpmStore))
            {
                string innerNm = Path.Combine(entryDir, "node_modules");
                if (Directory.Exists(innerNm))
                {
                    ScanNodeModulesDirectory(innerNm, map);
                }
            }
        }

        ScanNodeModulesDirectory(nodeModulesDir, map);
        return map;
    }

    private static void ScanNodeModulesDirectory(
        string nmDir,
        Dictionary<(string PackageId, string Version), string?> map)
    {
        IEnumerable<string> children;
        try
        {
            children = Directory.EnumerateDirectories(nmDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (string child in children)
        {
            string name = Path.GetFileName(child);
            if (name.StartsWith('.'))
            {
                continue;
            }

            if (name.StartsWith('@'))
            {
                try
                {
                    foreach (string scopedChild in Directory.EnumerateDirectories(child))
                    {
                        ReadPackageJsonLicense(scopedChild, map);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Ignore inaccessible scope entries.
                }
            }
            else
            {
                ReadPackageJsonLicense(child, map);
            }
        }
    }

    private static void ReadPackageJsonLicense(
        string packageDir,
        Dictionary<(string PackageId, string Version), string?> map)
    {
        string pkgJsonPath = Path.Combine(packageDir, "package.json");
        if (!File.Exists(pkgJsonPath))
        {
            return;
        }

        try
        {
            using var stream = File.OpenRead(pkgJsonPath);
            using var doc = JsonDocument.Parse(stream);
            JsonElement root = doc.RootElement;

            string? name = root.TryGetProperty("name", out JsonElement nameEl) ? nameEl.GetString()?.Trim() : null;
            string? version = root.TryGetProperty("version", out JsonElement verEl) ? verEl.GetString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version))
            {
                return;
            }

            string? spdx = ExtractNpmLicenseExpression(root);
            map[(name, version)] = spdx;
            map.TryAdd((name, "*"), spdx);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // Handled as missing/unreadable if referenced by pnpm-lock.yaml.
        }
    }

    private static string? ExtractNpmLicenseExpression(JsonElement root)
    {
        if (root.TryGetProperty("license", out JsonElement licenseEl))
        {
            if (licenseEl.ValueKind == JsonValueKind.String)
            {
                return licenseEl.GetString()?.Trim();
            }

            if (licenseEl.ValueKind == JsonValueKind.Object &&
                licenseEl.TryGetProperty("type", out JsonElement typeEl) &&
                typeEl.ValueKind == JsonValueKind.String)
            {
                return typeEl.GetString()?.Trim();
            }
        }

        if (root.TryGetProperty("licenses", out JsonElement licensesEl) &&
            licensesEl.ValueKind == JsonValueKind.Array)
        {
            var types = new List<string>();
            foreach (JsonElement item in licensesEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                {
                    types.Add(item.GetString()!.Trim());
                }
                else if (item.ValueKind == JsonValueKind.Object &&
                         item.TryGetProperty("type", out JsonElement itemType) &&
                         itemType.ValueKind == JsonValueKind.String &&
                         !string.IsNullOrWhiteSpace(itemType.GetString()))
                {
                    types.Add(itemType.GetString()!.Trim());
                }
            }

            if (types.Count > 0)
            {
                return types.Count == 1 ? types[0] : $"({string.Join(" OR ", types)})";
            }
        }

        return null;
    }

    private static HashSet<string> CollectWorkspaceRuntimeDependencies(string repoRoot)
    {
        var runtimeDeps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] manifestPaths =
        [
            "package.json",
            "apps/web/package.json",
            "apps/subject-portal/package.json",
            "packages/ui/package.json",
            "packages/demo-fixtures/package.json",
            "packages/usdm-schemas/package.json",
        ];

        foreach (string rel in manifestPaths)
        {
            string full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                continue;
            }

            try
            {
                using var stream = File.OpenRead(full);
                using var doc = JsonDocument.Parse(stream);
                if (doc.RootElement.TryGetProperty("dependencies", out JsonElement depsEl) &&
                    depsEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty dep in depsEl.EnumerateObject())
                    {
                        runtimeDeps.Add(dep.Name);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                // Validated elsewhere by DependencyValidatorService.
            }
        }

        return runtimeDeps;
    }

    private static void ValidatePnpmExemptionScope(
        string packageId,
        string version,
        LicenseExemptionRecord exemption,
        HashSet<string> runtimeDependencies,
        List<LicenseFinding> findings)
    {
        if (runtimeDependencies.Contains(packageId))
        {
            findings.Add(new LicenseFinding(
                "pnpm",
                packageId,
                version,
                exemption.SpdxExpression,
                $"Exemption scope '{exemption.Scope}' violated: '{packageId}' is declared under runtime 'dependencies' in a workspace package.json."));
        }
    }
}
