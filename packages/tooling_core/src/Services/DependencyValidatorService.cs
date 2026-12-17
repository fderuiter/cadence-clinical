using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using Cadence.ToolingCore.Primitives;

namespace Cadence.ToolingCore.Services;

/// <summary>
/// Validates JSON, XML, and YAML dependency manifests, lockstep MSBuild and <c>pnpm</c> catalog cohorts,
/// <c>.github/dependabot.yml</c> target/ignore uniqueness, cohort and trailing catch-all group ordering,
/// <c>open-pull-requests-limit</c> caps, synchronized <c>PostgresTestImage</c> <c>@sha256</c> digests, and forbidden
/// client-side crypto or runtime test-harness packages across the workspace or staged Git index.
/// </summary>
public static partial class DependencyValidatorService
{
    public const string PnpmLockRelativePath = "pnpm-lock.yaml";
    public const string PnpmMultiVersionBaselinePath = "baselines/dependencies/pnpm-multi-version-families.baseline.txt";

    private static readonly HashSet<string> IgnoredWalkDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        "node_modules",
        "bin",
        "obj",
        "dist",
        "cache",
        "coverage",
        "test-results",
        "playwright-report",
        ".vite",
        ".vite-demo",
        ".e2e-prod",
        ".e2e-demo",
    };

    private static readonly string[] RequiredSolutionFiles =
    [
        "Directory.Build.props",
        "Directory.Packages.props",
        ".config/dotnet-tools.json",
        "pnpm-workspace.yaml",
        PnpmLockRelativePath,
        PnpmMultiVersionBaselinePath,
        DependabotRelativePath,
        "packages/testing/src/Persistence/PostgresTestImage.cs",
        "docker/docker-compose.yml",
        ".github/workflows/ci.yml",
        ".github/workflows/production-pipeline.yml",
        ".github/workflows/qualify-release-candidate.yml",
        ".github/workflows/nightly-assurance.yml",
        "scripts/run-annex11-recovery-rehearsal.sh",
        "apps/apphost/src/Program.cs",
    ];

    private sealed record RepoSnapshot(string RepoRoot, GitIndexReader? Reader)
    {
        public bool Exists(string relativePath) =>
            Reader is { HasAuthoritativeIndex: true }
                ? Reader.FileExists(relativePath)
                : File.Exists(Path.Combine(RepoRoot, relativePath));

        public List<string> EnumerateFiles(Func<string, bool> predicate)
        {
            if (Reader is { HasAuthoritativeIndex: true })
            {
                return [.. Reader.Paths
                    .Where(path => !IsInsideIgnoredDirectory(path) && predicate(path))
                    .Order(StringComparer.Ordinal)];
            }

            var results = new List<string>();
            if (!Directory.Exists(RepoRoot))
            {
                return results;
            }

            var stack = new Stack<string>();
            stack.Push(RepoRoot);
            while (stack.Count > 0)
            {
                string currentDir = stack.Pop();
                IEnumerable<string> subDirs;
                IEnumerable<string> files;
                try
                {
                    subDirs = Directory.EnumerateDirectories(currentDir);
                    files = Directory.EnumerateFiles(currentDir);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                foreach (string subDir in subDirs)
                {
                    string name = Path.GetFileName(subDir);
                    if (!IgnoredWalkDirectories.Contains(name))
                    {
                        stack.Push(subDir);
                    }
                }

                foreach (string file in files)
                {
                    string rel = Path.GetRelativePath(RepoRoot, file).Replace('\\', '/');
                    if (predicate(rel))
                    {
                        results.Add(rel);
                    }
                }
            }

            results.Sort(StringComparer.Ordinal);
            return results;
        }

        private static bool IsInsideIgnoredDirectory(string relativePath)
        {
            string[] segments = relativePath.Split('/');
            for (int i = 0; i < segments.Length - 1; i++)
            {
                if (IgnoredWalkDirectories.Contains(segments[i]))
                {
                    return true;
                }
            }

            return false;
        }

        public bool TryReadBytes(string relativePath, out byte[] bytes, out string? error) =>
            WorkspacePrimitives.TryReadBytes(
                RepoRoot,
                relativePath,
                Reader is { HasAuthoritativeIndex: true } ? Reader : null,
                out bytes,
                out error);

        public bool TryReadText(string relativePath, out string text, out string? error)
        {
            text = string.Empty;
            if (!TryReadBytes(relativePath, out byte[] bytes, out error))
            {
                return false;
            }

            try
            {
                text = WorkspacePrimitives.StrictUtf8.GetString(WorkspacePrimitives.StripBom(bytes));
                return true;
            }
            catch (DecoderFallbackException ex)
            {
                error = $"Invalid UTF-8 byte sequence ({ex.Message}).";
                return false;
            }
        }
    }

    public static int ValidateDependencies(
        string? repoRoot = null,
        bool preCommit = false,
        GitIndexReader? indexReader = null)
    {
        repoRoot ??= WorkspacePrimitives.FindRepoRoot();
        Console.WriteLine("Validating dependency manifests, MSBuild/pnpm cohorts, package reachability, lockfile splits, Dependabot rules, and PostgreSQL digest parity...");

        var reader = GitIndexReader.ResolvePreCommitReader(repoRoot, preCommit, indexReader, out var ownedReader);
        using (ownedReader)
        {
            var snapshot = new RepoSnapshot(repoRoot, reader);
            var packageManifests = DiscoverPackageManifests(snapshot);
            var csprojPaths = DiscoverCsprojFiles(snapshot);
            bool hasSlnx = snapshot.Exists(SolutionManifestParser.DefaultSolutionFileName);
            bool hasLegacySln = snapshot.Exists(SolutionManifestParser.LegacySolutionFileName);
            bool hasSolution = hasSlnx || hasLegacySln;
            bool hasPnpmWorkspace = snapshot.Exists("pnpm-workspace.yaml");
            bool hasPnpmLock = snapshot.Exists(PnpmLockRelativePath);
            bool hasDotnetTools = snapshot.Exists(".config/dotnet-tools.json");
            bool hasBuildProps = snapshot.Exists("Directory.Build.props");
            bool hasPackagesProps = snapshot.Exists("Directory.Packages.props");
            string? dependabotPath = ResolveDependabotPath(snapshot);
            bool hasDependabot = dependabotPath is not null;
            bool hasPostgresImageSource = snapshot.Exists("packages/testing/src/Persistence/PostgresTestImage.cs");
            bool hasDockerCompose = snapshot.Exists("docker/docker-compose.yml");

            if (!hasSolution &&
                packageManifests.Count == 0 &&
                csprojPaths.Count == 0 &&
                !hasPnpmWorkspace &&
                !hasPnpmLock &&
                !hasDotnetTools &&
                !hasBuildProps &&
                !hasPackagesProps &&
                !hasDependabot &&
                !hasPostgresImageSource &&
                !hasDockerCompose)
            {
                Console.WriteLine("✔ No dependency manifests found, skipping.");
                return 0;
            }

            int errors = 0;
            if (hasSolution)
            {
                errors += ValidateRequiredSolutionFiles(snapshot);
            }

            Dictionary<string, string>? catalog = null;
            if (hasPnpmWorkspace)
            {
                errors += ValidatePnpmWorkspaceCatalog(snapshot, out catalog);
            }

            errors += ValidateWorkspacePackageManifests(snapshot, packageManifests, catalog);
            errors += ValidateWorkspaceNpmPackageUsage(snapshot, packageManifests);

            if (hasPnpmLock)
            {
                errors += ValidatePnpmLockfile(snapshot, catalog);
            }

            Dictionary<string, string>? msBuildProps = null;
            if (hasBuildProps)
            {
                errors += ValidateDirectoryBuildProps(snapshot, out msBuildProps);
            }

            HashSet<string>? pinnedNugetIds = null;
            if (hasPackagesProps)
            {
                errors += ValidateDirectoryPackagesProps(snapshot, msBuildProps, out pinnedNugetIds);
            }

            if (csprojPaths.Count > 0)
            {
                errors += ValidateDotNetPackageReachabilityAndUsage(snapshot, csprojPaths, pinnedNugetIds);
            }

            if (hasDotnetTools)
            {
                errors += ValidateDotnetToolsManifest(snapshot, msBuildProps);
            }

            if (dependabotPath is not null)
            {
                errors += ValidateDependabotConfig(snapshot, dependabotPath);
            }

            if (hasPostgresImageSource || hasDockerCompose)
            {
                errors += ValidatePostgresDigestParity(snapshot, hasSolution);
            }

            if (errors > 0)
            {
                Console.WriteLine($"\n[ERROR] Found {errors} dependency manifest, cohort, Dependabot, or container digest violation(s).");
                return 1;
            }

            Console.WriteLine("✔ Dependency manifests, cohort pins, Dependabot rules, and PostgreSQL digest checks passed cleanly.");
            return 0;
        }
    }

    private static int ValidateRequiredSolutionFiles(RepoSnapshot snapshot)
    {
        int errors = 0;
        if (!snapshot.Exists(SolutionManifestParser.DefaultSolutionFileName))
        {
            Console.WriteLine($"[DEPENDENCY VIOLATION] Missing required solution manifest '{SolutionManifestParser.DefaultSolutionFileName}'.");
            errors++;
        }

        if (snapshot.Exists(SolutionManifestParser.LegacySolutionFileName))
        {
            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] Legacy solution manifest '{SolutionManifestParser.LegacySolutionFileName}' is prohibited; use '{SolutionManifestParser.DefaultSolutionFileName}' exclusively.");
            errors++;
        }

        foreach (string requiredPath in RequiredSolutionFiles)
        {
            if (!snapshot.Exists(requiredPath))
            {
                Console.WriteLine($"[ERROR] Missing required dependency manifest or guardrail file '{requiredPath}'.");
                errors++;
            }
        }

        return errors;
    }
}
