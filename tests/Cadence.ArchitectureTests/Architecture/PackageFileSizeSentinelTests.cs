using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

using FluentAssertions;

using Xunit;

namespace Cadence.ArchitectureTests.Architecture;

/// <summary>
/// Architecture sentinels enforcing that every non-migration C# source file across all standalone <c>apps/*/src/</c>
/// hosts, all <c>packages/*/src/</c> libraries (including <c>packages/kernel/src</c>, <c>packages/ddf/src</c>, and
/// <c>packages/cli/src</c>), and every <c>platform/*/*</c> and <c>products/*/*</c> project stays at or below 500
/// non-empty lines (or at or below its monotonically shrinking high-water mark in
/// <c>PackageFileSizeRatchetBaseline.json</c>) and that private <c>FindRepoRoot</c> duplicates never recur.
/// </summary>
public partial class PackageFileSizeSentinelTests
{
    public const int MaxNonEmptyLines = 500;

    /// <summary>
    /// Upper bound on the number of entries permitted in <c>PackageFileSizeRatchetBaseline.json</c>.
    /// Zero new entries may be added; shrink this constant as legacy monoliths are decomposed.
    /// </summary>
    public const int MaxRatchetBaselineEntries = 38;

    private const string RatchetBaselineRelativePath =
        "tests/Cadence.ArchitectureTests/Architecture/PackageFileSizeRatchetBaseline.json";

    [GeneratedRegex(@"\bprivate\s+static\s+string\s+FindRepoRoot\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateFindRepoRootRegex();

    [Fact(DisplayName = "TargetPackages_NonRegistryCSharpFiles_MustNotExceed500NonEmptyLines")]
    [Trait("Category", "Architecture")]
    public void TargetPackagesNonRegistryCSharpFilesMustNotExceed500NonEmptyLines()
    {
        string repoRoot = KernelBoundaryBaseline.RepositoryRoot();
        var baseline = LoadRatchetBaseline(repoRoot);

        baseline.Count.Should().BeLessThanOrEqualTo(
            MaxRatchetBaselineEntries,
            $"zero new baseline entries may be added to {RatchetBaselineRelativePath}; decompose growing files to <= {MaxNonEmptyLines} non-empty lines instead");

        var targetRoots = DiscoverTargetSourceRoots(repoRoot);
        targetRoots.Should().Contain(
            [
                "apps/ctms/src",
                "apps/econsent/src",
                "apps/etmf/src",
                "apps/imaging/src",
                "apps/interop/src",
                "apps/kernel-api/src",
                "apps/knowledge/src",
                "apps/payments/src",
                "packages/cli/src",
                "packages/compliance/src",
                "packages/ddf/src",
                "packages/deid/src",
                "packages/kernel/src",
                "packages/security/src",
                "packages/tooling_core/src",
                "platform/core/Cadence.Core.GxP",
                "platform/host/Cadence.Platform.Host",
                "products/folio/Cadence.Products.Folio",
                "products/folio/Cadence.Products.Folio.Ecrf",
            ],
            "all standalone apps/*/src hosts, all packages/*/src libraries (including kernel and ddf), and platform/products projects must be dynamically scanned");
        targetRoots.Should().NotContain(
            root => root.StartsWith("apps/execution/module", StringComparison.Ordinal),
            "the retired apps/execution/module must not return");

        var files = EnumerateTargetCSharpFiles(repoRoot)
            .Select(fullPath =>
            {
                string relPath = Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/');
                return (RelativePath: relPath, Lines: (IReadOnlyList<string>)File.ReadAllLines(fullPath));
            })
            .ToList();

        files.Should().NotBeEmpty("standalone apps/*/src and packages/*/src directories must contain C# source files");

        var violations = EvaluateFileSizeCeiling(files, baseline);
        violations.Should().BeEmpty(
            $"every non-migration C# file must contain at most {MaxNonEmptyLines} non-empty lines (or at most its shrinking high-water mark in {RatchetBaselineRelativePath}); remove stale baseline entries immediately when a file drops to <= {MaxNonEmptyLines} or is deleted");
    }

    [Fact(DisplayName = "TargetPackages_MustContainZeroPrivateFindRepoRootDuplicates")]
    [Trait("Category", "Architecture")]
    public void TargetPackagesMustContainZeroPrivateFindRepoRootDuplicates()
    {
        string repoRoot = KernelBoundaryBaseline.RepositoryRoot();

        var files = EnumerateTargetCSharpFiles(repoRoot)
            .Select(fullPath =>
            {
                string relPath = Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/');
                return (RelativePath: relPath, Content: File.ReadAllText(fullPath));
            })
            .ToList();

        var duplicates = EvaluatePrivateFindRepoRootDuplicates(files);
        duplicates.Should().BeEmpty(
            "workspace root resolution must delegate to shared WorkspacePrimitives.FindRepoRoot() rather than duplicating private FindRepoRoot helpers");
    }

    [Fact(DisplayName = "PackageFileSizeSentinel_Bites_At501NonEmptyLines_InKernelAndDdf_AndAllows500")]
    [Trait("Category", "Architecture")]
    public void PackageFileSizeSentinelBitesAt501NonEmptyLinesAndAllows500()
    {
        string[] fiveHundredWithBlanks =
        [
            .. Enumerable.Range(1, 500).Select(i => $"    public const int Item{i} = {i};"),
            "",
            "   ",
            "\t",
        ];
        string[] fiveHundredAndOne =
        [
            .. Enumerable.Range(1, 501).Select(i => $"    public const int Item{i} = {i};"),
        ];
        string[] nineHundredMigration =
        [
            .. Enumerable.Range(1, 900).Select(i => $"    public const int Gate{i} = {i};"),
        ];

        var syntheticFiles = new (string RelativePath, IReadOnlyList<string> Lines)[]
        {
            ("apps/ctms/src/Infrastructure/Persistence/Migrations/20260801000000_Initial.cs", nineHundredMigration),
            ("apps/etmf/src/Application/Documents/DocumentApplicationService.cs", fiveHundredWithBlanks),
            ("apps/knowledge/src/Application/OverLimitSeeder.cs", fiveHundredAndOne),
            ("packages/cli/src/Services/NonExemptCliService.cs", fiveHundredAndOne),
            ("packages/compliance/src/OverLimitScanner.cs", fiveHundredAndOne),
            ("packages/ddf/src/NewOverLimitImporter.cs", fiveHundredAndOne),
            ("packages/deid/src/OverLimitDeidentifier.cs", fiveHundredAndOne),
            ("packages/kernel/src/Cadence.Kernel.Api/NewOverLimitEndpoint.cs", fiveHundredAndOne),
            ("packages/security/src/Rbac/OverLimitMatrix.cs", fiveHundredAndOne),
            ("packages/tooling_core/src/Services/AtLimitService.cs", fiveHundredWithBlanks),
            ("packages/tooling_core/src/Services/OverLimitService.cs", fiveHundredAndOne),
        };

        var violations = EvaluateFileSizeCeiling(syntheticFiles, new Dictionary<string, int>(StringComparer.Ordinal));
        violations.Should().Equal(
            "apps/knowledge/src/Application/OverLimitSeeder.cs (501 non-empty lines > 500)",
            "packages/cli/src/Services/NonExemptCliService.cs (501 non-empty lines > 500)",
            "packages/compliance/src/OverLimitScanner.cs (501 non-empty lines > 500)",
            "packages/ddf/src/NewOverLimitImporter.cs (501 non-empty lines > 500)",
            "packages/deid/src/OverLimitDeidentifier.cs (501 non-empty lines > 500)",
            "packages/kernel/src/Cadence.Kernel.Api/NewOverLimitEndpoint.cs (501 non-empty lines > 500)",
            "packages/security/src/Rbac/OverLimitMatrix.cs (501 non-empty lines > 500)",
            "packages/tooling_core/src/Services/OverLimitService.cs (501 non-empty lines > 500)");
    }

    [Fact(DisplayName = "PackageFileSizeSentinel_Ratchet_BitesOnPlusOneGrowth_AndStaleOrDeletedBaselineEntries")]
    [Trait("Category", "Architecture")]
    public void PackageFileSizeSentinelRatchetBitesOnPlusOneGrowthAndStaleEntries()
    {
        string[] lines600 = [.. Enumerable.Range(1, 600).Select(i => $"    public const int A{i} = {i};")];
        string[] lines601 = [.. Enumerable.Range(1, 601).Select(i => $"    public const int B{i} = {i};")];
        string[] lines500 = [.. Enumerable.Range(1, 500).Select(i => $"    public const int C{i} = {i};")];

        var baseline = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["packages/kernel/src/Cadence.Kernel.Api/AtCap.cs"] = 600,
            ["packages/kernel/src/Cadence.Kernel.Api/GrewByOne.cs"] = 600,
            ["packages/ddf/src/DroppedToLimit.cs"] = 650,
            ["packages/cli/src/Services/DeletedFile.cs"] = 700,
        };

        var syntheticFiles = new (string RelativePath, IReadOnlyList<string> Lines)[]
        {
            ("packages/kernel/src/Cadence.Kernel.Api/AtCap.cs", lines600),
            ("packages/kernel/src/Cadence.Kernel.Api/GrewByOne.cs", lines601),
            ("packages/ddf/src/DroppedToLimit.cs", lines500),
        };

        var violations = EvaluateFileSizeCeiling(syntheticFiles, baseline);
        violations.Should().Equal(
            "packages/cli/src/Services/DeletedFile.cs (stale baseline entry: file no longer exists; remove from baseline)",
            "packages/ddf/src/DroppedToLimit.cs (stale baseline entry: 500 non-empty lines <= 500; remove from baseline)",
            "packages/kernel/src/Cadence.Kernel.Api/GrewByOne.cs (601 non-empty lines > baselined high-water mark 600)");
    }

    [Fact(DisplayName = "PrivateFindRepoRootSentinel_Bites_WhenDuplicateHelperIsIntroduced")]
    [Trait("Category", "Architecture")]
    public void PrivateFindRepoRootSentinelBitesWhenDuplicateHelperIsIntroduced()
    {
        var syntheticFiles = new (string RelativePath, string Content)[]
        {
            ("packages/tooling_core/src/Services/GoodService.cs", "public static string FindRepoRoot() => WorkspacePrimitives.FindRepoRoot();"),
            ("packages/tooling_core/src/Services/BadService.cs", "private static string FindRepoRoot() => Directory.GetCurrentDirectory();"),
        };

        var duplicates = EvaluatePrivateFindRepoRootDuplicates(syntheticFiles);
        duplicates.Should().Equal("packages/tooling_core/src/Services/BadService.cs");
    }

    internal static IReadOnlyDictionary<string, int> LoadRatchetBaseline(string repoRoot)
    {
        string baselinePath = Path.Combine(repoRoot, RatchetBaselineRelativePath.Replace('/', Path.DirectorySeparatorChar));
        File.Exists(baselinePath).Should().BeTrue($"file size ratchet baseline '{RatchetBaselineRelativePath}' must exist");

        string json = File.ReadAllText(baselinePath);
        var parsed = JsonSerializer.Deserialize<Dictionary<string, int>>(json);
        parsed.Should().NotBeNull($"'{RatchetBaselineRelativePath}' must deserialize to a JSON object of path -> max non-empty lines");

        return new Dictionary<string, int>(parsed!, StringComparer.Ordinal);
    }

    internal static IReadOnlyList<string> DiscoverTargetSourceRoots(string repoRoot)
    {
        var roots = new List<string>();

        string appsDir = Path.Combine(repoRoot, "apps");
        if (Directory.Exists(appsDir))
        {
            foreach (string appPath in Directory.EnumerateDirectories(appsDir))
            {
                string srcPath = Path.Combine(appPath, "src");
                if (Directory.Exists(srcPath))
                {
                    roots.Add(Path.GetRelativePath(repoRoot, srcPath).Replace('\\', '/'));
                }
            }
        }

        string packagesDir = Path.Combine(repoRoot, "packages");
        if (Directory.Exists(packagesDir))
        {
            foreach (string pkgPath in Directory.EnumerateDirectories(packagesDir))
            {
                string srcPath = Path.Combine(pkgPath, "src");
                if (Directory.Exists(srcPath))
                {
                    roots.Add(Path.GetRelativePath(repoRoot, srcPath).Replace('\\', '/'));
                }
            }
        }

        foreach (string tier in new[] { "platform", "products" })
        {
            string tierDir = Path.Combine(repoRoot, tier);
            if (!Directory.Exists(tierDir))
            {
                continue;
            }

            foreach (string groupPath in Directory.EnumerateDirectories(tierDir))
            {
                foreach (string projectPath in Directory.EnumerateDirectories(groupPath))
                {
                    if (Directory.EnumerateFiles(projectPath, "*.csproj").Any())
                    {
                        roots.Add(Path.GetRelativePath(repoRoot, projectPath).Replace('\\', '/'));
                    }
                }
            }
        }

        roots.Sort(StringComparer.Ordinal);
        return roots;
    }

    internal static IReadOnlyList<string> EvaluateFileSizeCeiling(
        IEnumerable<(string RelativePath, IReadOnlyList<string> Lines)> files,
        IReadOnlyDictionary<string, int> ratchetBaseline)
    {
        var violations = new List<string>();
        var observedPaths = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (relativePath, lines) in files.OrderBy(f => f.RelativePath, StringComparer.Ordinal))
        {
            string normalized = relativePath.Replace('\\', '/');
            if (normalized.Contains("/Migrations/", StringComparison.Ordinal)
                || normalized.Contains("/CompiledModels/", StringComparison.Ordinal))
            {
                continue;
            }

            observedPaths.Add(normalized);
            int nonEmptyCount = CountNonEmptyLines(lines);

            if (ratchetBaseline.TryGetValue(normalized, out int highWaterMark))
            {
                if (nonEmptyCount <= MaxNonEmptyLines)
                {
                    violations.Add($"{normalized} (stale baseline entry: {nonEmptyCount} non-empty lines <= {MaxNonEmptyLines}; remove from baseline)");
                }
                else if (nonEmptyCount > highWaterMark)
                {
                    violations.Add($"{normalized} ({nonEmptyCount} non-empty lines > baselined high-water mark {highWaterMark})");
                }
            }
            else if (nonEmptyCount > MaxNonEmptyLines)
            {
                violations.Add($"{normalized} ({nonEmptyCount} non-empty lines > {MaxNonEmptyLines})");
            }
        }

        foreach (string baselinePath in ratchetBaseline.Keys.Order(StringComparer.Ordinal))
        {
            if (!observedPaths.Contains(baselinePath))
            {
                violations.Add($"{baselinePath} (stale baseline entry: file no longer exists; remove from baseline)");
            }
        }

        violations.Sort(StringComparer.Ordinal);
        return violations;
    }

    internal static IReadOnlyList<string> EvaluatePrivateFindRepoRootDuplicates(
        IEnumerable<(string RelativePath, string Content)> files) =>
        files
            .Where(f => PrivateFindRepoRootRegex().IsMatch(f.Content))
            .Select(f => f.RelativePath.Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();

    internal static int CountNonEmptyLines(IEnumerable<string> lines) =>
        lines.Count(line => !string.IsNullOrWhiteSpace(line));

    private static IEnumerable<string> EnumerateTargetCSharpFiles(string repoRoot)
    {
        foreach (string sourceRoot in DiscoverTargetSourceRoots(repoRoot))
        {
            string rootPath = Path.Combine(repoRoot, sourceRoot.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(rootPath))
            {
                continue;
            }

            var stack = new Stack<string>();
            stack.Push(rootPath);
            while (stack.Count > 0)
            {
                string current = stack.Pop();
                foreach (string subDir in Directory.EnumerateDirectories(current))
                {
                    string dirName = Path.GetFileName(subDir);
                    if (dirName is "Migrations" or "CompiledModels" or "bin" or "obj" or "node_modules" or ".git")
                    {
                        continue;
                    }

                    stack.Push(subDir);
                }

                foreach (string file in Directory.EnumerateFiles(current, "*.cs"))
                {
                    yield return file;
                }
            }
        }
    }
}
