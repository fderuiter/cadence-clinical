using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services;

public static partial class GateDocs
{
    public sealed record BuildTimeRegion(
        string RelativePath,
        string RegionId,
        string OutputFileName,
        string OpeningMarker,
        string ClosingMarker,
        Func<string, string> Render);

    /// <summary>
    /// Documentation regions synthesized at docs build time (<c>pnpm docs:build</c>) via
    /// <c>cadence generate-cli-docs --output-dir docs/.generated</c> rather than committed as generated tables.
    /// </summary>
    public static IReadOnlyList<BuildTimeRegion> BuildTimeRegions { get; } =
    [
        new("docs/cli.md", "quality-gates", "cli-quality-gates.md", BeginMarker, EndMarker, _ => RenderCliTable()),
        new("docs/cli.md", "check-ports", "cli-check-ports.md", CheckPortsBeginMarker, CheckPortsEndMarker, RenderCliCheckPortsRegion),
        new("docs/CI.md", "ci-workflows", "ci-workflows.md", CiWorkflowsBeginMarker, CiWorkflowsEndMarker, RenderCiWorkflowsTable),
        new("docs/CI.md", "ci-jobs", "ci-jobs.md", CiJobsBeginMarker, CiJobsEndMarker, RenderCiJobsTable),
        new("docs/CI.md", "quality-gates", "ci-quality-gates.md", BeginMarker, EndMarker, _ => RenderCiTable()),
    ];

    /// <summary>
    /// Writes all build-time synthesized documentation fragments into <paramref name="outputDir"/> without mutating
    /// committed Markdown files.
    /// </summary>
    public static int WriteBuildTime(string repoRoot, string outputDir)
    {
        string resolvedOut = Path.IsPathRooted(outputDir)
            ? outputDir
            : Path.Combine(repoRoot, outputDir);
        Directory.CreateDirectory(resolvedOut);

        foreach (var region in BuildTimeRegions)
        {
            string rendered = region.Render(repoRoot).ReplaceLineEndings("\n").TrimEnd('\n') + "\n";
            File.WriteAllText(Path.Combine(resolvedOut, region.OutputFileName), rendered);
        }

        Console.WriteLine($"Wrote {BuildTimeRegions.Count} build-time CLI/CI documentation fragments to {resolvedOut}.");
        return 0;
    }

    private static bool CheckBuildTimeRegions(string repoRoot)
    {
        bool passed = true;
        string expectedPorts = PortCheckerService.FormatPortRanges(PortCheckerService.DefaultPorts);

        foreach (var group in BuildTimeRegions.GroupBy(r => r.RelativePath, StringComparer.Ordinal))
        {
            string path = Path.Combine(repoRoot, group.Key);
            if (!File.Exists(path))
            {
                Console.WriteLine($"[ERROR] {group.Key} not found; it must carry its build-time documentation markers.");
                passed = false;
                continue;
            }

            string content = File.ReadAllText(path).ReplaceLineEndings("\n");
            foreach (var region in group)
            {
                string rendered = region.Render(repoRoot);
                if (string.IsNullOrWhiteSpace(rendered))
                {
                    Console.WriteLine($"[ERROR] In-memory rendering for build-time region '{region.RegionId}' in {group.Key} produced empty output.");
                    passed = false;
                }

                if (ReplaceRegion(content, region.OpeningMarker, region.ClosingMarker, rendered) is null)
                {
                    Console.WriteLine($"[ERROR] {group.Key} has no build-time '{region.RegionId}' marker region ('{region.OpeningMarker}' .. '{region.ClosingMarker}').");
                    passed = false;
                    continue;
                }

                if (string.Equals(region.RegionId, "quality-gates", StringComparison.Ordinal))
                {
                    foreach (var gate in QualityGates.All)
                    {
                        if (!rendered.Contains($"`{gate.Name}`", StringComparison.Ordinal))
                        {
                            Console.WriteLine($"[ERROR] In-memory '{region.RegionId}' synthesis for {group.Key} omitted gate '{gate.Name}'.");
                            passed = false;
                        }
                    }
                }
                else if (string.Equals(region.RegionId, "check-ports", StringComparison.Ordinal)
                         && !rendered.Contains(expectedPorts, StringComparison.Ordinal))
                {
                    Console.WriteLine($"[ERROR] In-memory '{region.RegionId}' synthesis for {group.Key} omitted PortCheckerService.DefaultPorts ('{expectedPorts}').");
                    passed = false;
                }
                else if (string.Equals(region.RegionId, "ci-workflows", StringComparison.Ordinal))
                {
                    string workflowsDir = Path.Combine(repoRoot, ".github", "workflows");
                    if (Directory.Exists(workflowsDir))
                    {
                        foreach (string workflowFile in Directory.EnumerateFiles(workflowsDir, "*.yml", SearchOption.TopDirectoryOnly)
                                     .Concat(Directory.EnumerateFiles(workflowsDir, "*.yaml", SearchOption.TopDirectoryOnly)))
                        {
                            string fileName = Path.GetFileName(workflowFile);
                            if (!rendered.Contains($"`{fileName}`", StringComparison.Ordinal))
                            {
                                Console.WriteLine($"[ERROR] In-memory '{region.RegionId}' synthesis for {group.Key} omitted workflow '{fileName}'.");
                                passed = false;
                            }
                        }
                    }
                }
                else if (string.Equals(region.RegionId, "ci-jobs", StringComparison.Ordinal))
                {
                    string ciPath = Path.Combine(repoRoot, ".github", "workflows", "ci.yml");
                    if (File.Exists(ciPath))
                    {
                        foreach (var job in CiWorkflowParser.ParseWorkflow(File.ReadAllLines(ciPath)))
                        {
                            if (!rendered.Contains($"`{job.Key}`", StringComparison.Ordinal))
                            {
                                Console.WriteLine($"[ERROR] In-memory '{region.RegionId}' synthesis for {group.Key} omitted ci.yml job '{job.Key}'.");
                                passed = false;
                            }
                        }
                    }
                }
            }
        }

        return passed;
    }
}
