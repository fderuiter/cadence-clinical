using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using FluentAssertions;

using Xunit;

namespace Cadence.ArchitectureTests.Architecture;

/// <summary>
/// Zero-baseline architecture sentinels enforcing that every non-migration, non-registry C# source file across all
/// standalone <c>apps/*/src/</c> hosts, non-kernel <c>packages/*/src/</c> libraries, and every <c>platform/*/*</c> and
/// <c>products/*/*</c> project stays at or below 500 non-empty lines and that private <c>FindRepoRoot</c> duplicates never recur.
/// </summary>
public partial class PackageFileSizeSentinelTests
{
    public const int MaxNonEmptyLines = 500;

    private static readonly HashSet<string> OutOfScopePackageNames = new(StringComparer.Ordinal)
    {
        "kernel",
        "ddf",
    };

    private static readonly HashSet<string> ExemptDeclarativeRegistries = new(StringComparer.Ordinal)
    {
        "packages/cli/src/Services/QualityGates.cs",
        "packages/cli/src/Services/CiPlan.cs",
    };

    [GeneratedRegex(@"\bprivate\s+static\s+string\s+FindRepoRoot\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateFindRepoRootRegex();

    [Fact(DisplayName = "TargetPackages_NonRegistryCSharpFiles_MustNotExceed500NonEmptyLines")]
    [Trait("Category", "Architecture")]
    public void TargetPackagesNonRegistryCSharpFilesMustNotExceed500NonEmptyLines()
    {
        string repoRoot = KernelBoundaryBaseline.RepositoryRoot();

        ExemptDeclarativeRegistries.Should().HaveCount(
            2,
            "zero new exemptions may be added beyond packages/cli/src/Services/QualityGates.cs and packages/cli/src/Services/CiPlan.cs");

        foreach (string exemptPath in ExemptDeclarativeRegistries)
        {
            string fullExemptPath = Path.Combine(repoRoot, exemptPath.Replace('/', Path.DirectorySeparatorChar));
            File.Exists(fullExemptPath).Should().BeTrue(
                $"exempt declarative registry '{exemptPath}' must exist; remove stale exemptions immediately");
        }

        var targetRoots = DiscoverTargetSourceRoots(repoRoot);
        targetRoots.Should().Contain(
            [
                "apps/ctms/src",
                "apps/econsent/src",
                "apps/etmf/src",
                "apps/execution/src",
                "apps/imaging/src",
                "apps/interop/src",
                "apps/kernel-api/src",
                "apps/knowledge/src",
                "apps/payments/src",
                "packages/cli/src",
                "packages/compliance/src",
                "packages/deid/src",
                "packages/security/src",
                "packages/tooling_core/src",
                "platform/core/Cadence.Core.GxP",
                "platform/host/Cadence.Platform.Host",
                "products/folio/Cadence.Products.Folio",
                "products/folio/Cadence.Products.Folio.Ecrf",
            ],
            "all standalone apps/*/src hosts, non-kernel packages/*/src libraries, and platform/products projects must be dynamically scanned");
        targetRoots.Should().NotContain(
            root => root.StartsWith("packages/kernel/", StringComparison.Ordinal)
                    || root.StartsWith("packages/ddf/", StringComparison.Ordinal)
                    || root.StartsWith("apps/execution/module", StringComparison.Ordinal),
            "kernel and DDF remain outside the slice ceiling scope, and the retired apps/execution/module must not return");

        var files = EnumerateTargetCSharpFiles(repoRoot)
            .Select(fullPath =>
            {
                string relPath = Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/');
                return (RelativePath: relPath, Lines: (IReadOnlyList<string>)File.ReadAllLines(fullPath));
            })
            .ToList();

        files.Should().NotBeEmpty("standalone apps/*/src and non-kernel packages/*/src directories must contain C# source files");

        var violations = EvaluateFileSizeCeiling(files);
        violations.Should().BeEmpty(
            $"every non-migration, non-registry C# file across standalone apps/*/src/ and non-kernel packages/*/src/ must contain at most {MaxNonEmptyLines} non-empty lines (!string.IsNullOrWhiteSpace(line)); split growing services into vertical slice files instead of adding baseline exemptions");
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

    [Fact(DisplayName = "PackageFileSizeSentinel_Bites_At501NonEmptyLines_AndAllows500OrExemptRegistries")]
    [Trait("Category", "Architecture")]
    public void PackageFileSizeSentinelBitesAt501NonEmptyLinesAndAllows500OrExemptRegistries()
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
        string[] nineHundredRegistry =
        [
            .. Enumerable.Range(1, 900).Select(i => $"    public const int Gate{i} = {i};"),
        ];

        var syntheticFiles = new (string RelativePath, IReadOnlyList<string> Lines)[]
        {
            ("apps/ctms/src/Infrastructure/Persistence/Migrations/20260801000000_Initial.cs", nineHundredRegistry),
            ("apps/execution/src/Application/Subjects/SubjectApplicationService.cs", fiveHundredWithBlanks),
            ("apps/knowledge/src/Application/OverLimitSeeder.cs", fiveHundredAndOne),
            ("packages/cli/src/Services/CiPlan.cs", nineHundredRegistry),
            ("packages/cli/src/Services/NonExemptCliService.cs", fiveHundredAndOne),
            ("packages/cli/src/Services/QualityGates.cs", nineHundredRegistry),
            ("packages/compliance/src/OverLimitScanner.cs", fiveHundredAndOne),
            ("packages/deid/src/OverLimitDeidentifier.cs", fiveHundredAndOne),
            ("packages/security/src/Rbac/OverLimitMatrix.cs", fiveHundredAndOne),
            ("packages/tooling_core/src/Services/AtLimitService.cs", fiveHundredWithBlanks),
            ("packages/tooling_core/src/Services/OverLimitService.cs", fiveHundredAndOne),
        };

        var violations = EvaluateFileSizeCeiling(syntheticFiles);
        violations.Should().Equal(
            "apps/knowledge/src/Application/OverLimitSeeder.cs (501 non-empty lines > 500)",
            "packages/cli/src/Services/NonExemptCliService.cs (501 non-empty lines > 500)",
            "packages/compliance/src/OverLimitScanner.cs (501 non-empty lines > 500)",
            "packages/deid/src/OverLimitDeidentifier.cs (501 non-empty lines > 500)",
            "packages/security/src/Rbac/OverLimitMatrix.cs (501 non-empty lines > 500)",
            "packages/tooling_core/src/Services/OverLimitService.cs (501 non-empty lines > 500)");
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
                string pkgName = Path.GetFileName(pkgPath);
                if (OutOfScopePackageNames.Contains(pkgName))
                {
                    continue;
                }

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
        IEnumerable<(string RelativePath, IReadOnlyList<string> Lines)> files)
    {
        var violations = new List<string>();
        foreach (var (relativePath, lines) in files.OrderBy(f => f.RelativePath, StringComparer.Ordinal))
        {
            string normalized = relativePath.Replace('\\', '/');
            if (ExemptDeclarativeRegistries.Contains(normalized)
                || normalized.Contains("/Migrations/", StringComparison.Ordinal)
                || normalized.Contains("/CompiledModels/", StringComparison.Ordinal))
            {
                continue;
            }

            int nonEmptyCount = CountNonEmptyLines(lines);
            if (nonEmptyCount > MaxNonEmptyLines)
            {
                violations.Add($"{normalized} ({nonEmptyCount} non-empty lines > {MaxNonEmptyLines})");
            }
        }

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
