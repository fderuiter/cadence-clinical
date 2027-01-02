using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Cli.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public partial class LocalCiPlanTests
{
    private enum ScriptNonDomainDispositionKind
    {
        UnconditionalCiJob,
        LocalOnlyHelper,
    }

    private sealed record ScriptNonDomainDisposition(ScriptNonDomainDispositionKind Kind, string Rationale);

    private static readonly string[] ClassifyDomainOutputKeys =
    [
        "dotnet",
        "frontend",
        "docs",
        "ci_pipeline",
        "workflows",
        "container_scan",
    ];

    private static readonly IReadOnlyDictionary<string, ScriptNonDomainDisposition> NonDomainScriptDispositions =
        new Dictionary<string, ScriptNonDomainDisposition>(StringComparer.Ordinal)
        {
            ["scripts/test_installer_checksums.sh"] = new(
                ScriptNonDomainDispositionKind.UnconditionalCiJob,
                "Executed unconditionally in ci.yml static-and-lint on every pull_request and merge_group."),
            ["scripts/local_stack_nodocker.sh"] = new(
                ScriptNonDomainDispositionKind.LocalOnlyHelper,
                "Strictly local-only non-Docker developer stack helper; not invoked by CI workflows or automated tests."),
            ["scripts/verify-restore-rto.mjs"] = new(
                ScriptNonDomainDispositionKind.LocalOnlyHelper,
                "Strictly local-only manual restore RTO verification helper; not invoked by CI workflows or automated tests."),
        };

    [Fact]
    public void ClassifyScriptsRouting_CoversEveryTrackedScriptWithFailClosedDispositionGuard()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = RepoRoot();
        string scriptsDir = Path.Combine(root, "scripts");
        var scriptRelativePaths = Directory.EnumerateFiles(scriptsDir, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/'))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        scriptRelativePaths.Should().NotBeEmpty("scripts/ must contain tracked automation scripts");

        var violations = ValidateScriptsClassificationContract(root, scriptRelativePaths, NonDomainScriptDispositions);
        violations.Should().BeEmpty(
            "every file under scripts/ must route to at least one CI domain in .github/workflows/ci.yml (classify) or have a valid, non-workflow/non-test-referenced disposition");

        // Explicit assertions for release-critical catalog and release/governance/CLI scripts.
        CiPlan.ContainerScanTriggerGlobs.Should().Contain("scripts/release-container-targets.json");
        CiPlan.IsContainerScanTrigger("scripts/release-container-targets.json").Should().BeTrue();

        var releaseCatalog = RunClassifyScript("scripts/release-container-targets.json");
        releaseCatalog["dotnet"].Should().Be("true", "scripts/release-container-targets.json must trigger DOTNET=true");
        releaseCatalog["container_scan"].Should().Be("true", "scripts/release-container-targets.json must trigger CONTAINER_SCAN=true");
        ExtractMatrixTargets(releaseCatalog["container_matrix"]).Should().BeEquivalentTo(
            "beacon-portal",
            "gateway",
            "kernel-api",
            "platform-host",
            "sce-python",
            "sce-r");

        foreach (string dotnetScript in new[]
        {
            "scripts/verify-release-envelope.mjs",
            "scripts/run-annex11-recovery-rehearsal.sh",
            "scripts/run-postgres-test-shard.sh",
            "scripts/generate-adr-register.mjs",
            "scripts/setup_wizard.sh",
            "scripts/setup_wizard.ps1",
            "scripts/claude_session_start.sh",
            "scripts/migrate_service_wizard.sh",
            "scripts/migrate_service_wizard.ps1",
        })
        {
            var result = RunClassifyScript(dotnetScript);
            result["dotnet"].Should().Be("true", $"'{dotnetScript}' must trigger DOTNET=true in ci.yml classify");
            if (dotnetScript.EndsWith(".sh", StringComparison.Ordinal))
            {
                result["is_safe"].Should().Be("false", $"shell script '{dotnetScript}' must preserve SAFE=false");
            }
        }

        var setupGitHooks = RunClassifyScript("scripts/setup-git-hooks.js");
        setupGitHooks["frontend"].Should().Be("true", "scripts/setup-git-hooks.js is invoked by root package.json prepare and must trigger FRONTEND=true");

        foreach (string ciScript in new[]
        {
            "scripts/ci/classify-changes.sh",
            "scripts/ci/evaluate-ci-gate.sh",
        })
        {
            var result = RunClassifyScript(ciScript);
            result["ci_pipeline"].Should().Be("true", $"'{ciScript}' must trigger CI_PIPELINE=true");
            result["workflows"].Should().Be("true", $"'{ciScript}' must trigger WORKFLOWS=true");
            result["is_safe"].Should().Be("false", $"'{ciScript}' must preserve SAFE=false");
        }
    }

    [Fact]
    public void CiWorkflow_InvokesExtractedClassifyAndEvaluateCiGateScripts()
    {
        string[] ciLines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        var classifyBlocks = ExtractJobStepBlocks(ciLines, "classify");
        classifyBlocks.Should().ContainSingle(b => b.Contains("bash scripts/ci/classify-changes.sh", StringComparison.Ordinal));

        var ciGateBlocks = ExtractJobStepBlocks(ciLines, "ci-gate");
        ciGateBlocks.Should().ContainSingle(b => b.Contains("bash scripts/ci/evaluate-ci-gate.sh", StringComparison.Ordinal));
    }

    [Fact]
    public void CiGate_ChecksOutCiScriptsAtExactCommitSha()
    {
        string[] ciLines = File.ReadAllLines(Path.Combine(RepoRoot(), ".github", "workflows", "ci.yml"));
        var ciGateBlocks = ExtractJobStepBlocks(ciLines, "ci-gate");
        string checkoutBlock = ciGateBlocks.Should()
            .ContainSingle(b => b.Contains("name: Check out CI scripts", StringComparison.Ordinal))
            .Subject;

        checkoutBlock.Should().Contain(
            "origin \"${GITHUB_SHA}\"",
            "ci-gate must fetch the exact commit SHA under test rather than a moving branch or merge ref");
        checkoutBlock.Should().NotContain(
            "GITHUB_REF",
            "ci-gate must not fetch a mutable ref that can advance before the gate job starts");
    }

    [Fact]
    public void ClassifyScriptsContractGuard_FailsDeterministicallyForUnclassifiedOrMisclassifiedScripts()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = RepoRoot();

        // 1. Synthetic unclassified script must fail closed with an actionable error naming the script.
        const string syntheticScript = "scripts/unclassified-synthetic-probe.sh";
        var unclassifiedViolations = ValidateScriptsClassificationContract(
            root,
            [syntheticScript],
            new Dictionary<string, ScriptNonDomainDisposition>(StringComparer.Ordinal));
        unclassifiedViolations.Should().ContainSingle(v =>
            v.Contains(syntheticScript, StringComparison.Ordinal)
            && v.Contains("matches no CI domain", StringComparison.Ordinal));

        // 2. Placing a workflow- or test-referenced script in the non-domain disposition list must fail closed.
        var misclassifiedDispositions = new Dictionary<string, ScriptNonDomainDisposition>(StringComparer.Ordinal)
        {
            ["scripts/verify-release-envelope.mjs"] = new(
                ScriptNonDomainDispositionKind.LocalOnlyHelper,
                "Invalid test probe: verify-release-envelope.mjs is referenced by release workflows and unit tests."),
            ["scripts/run-annex11-recovery-rehearsal.sh"] = new(
                ScriptNonDomainDispositionKind.LocalOnlyHelper,
                "Invalid test probe: run-annex11-recovery-rehearsal.sh is referenced by release and nightly workflows."),
        };

        var misclassifiedViolations = ValidateScriptsClassificationContract(
            root,
            ["scripts/verify-release-envelope.mjs", "scripts/run-annex11-recovery-rehearsal.sh"],
            misclassifiedDispositions);
        misclassifiedViolations.Should().Contain(v =>
            v.Contains("scripts/verify-release-envelope.mjs", StringComparison.Ordinal)
            && v.Contains("referenced by", StringComparison.Ordinal));
        misclassifiedViolations.Should().Contain(v =>
            v.Contains("scripts/run-annex11-recovery-rehearsal.sh", StringComparison.Ordinal)
            && v.Contains("referenced by", StringComparison.Ordinal));
    }

    private static List<string> ValidateScriptsClassificationContract(
        string repoRoot,
        IReadOnlyList<string> scriptRelativePaths,
        IReadOnlyDictionary<string, ScriptNonDomainDisposition> dispositions)
    {
        var violations = new List<string>();
        var scriptSet = new HashSet<string>(scriptRelativePaths, StringComparer.Ordinal);

        foreach (string dispositionPath in dispositions.Keys.OrderBy(p => p, StringComparer.Ordinal))
        {
            if (!scriptSet.Contains(dispositionPath))
            {
                violations.Add($"Stale non-domain disposition entry '{dispositionPath}' does not exist under scripts/.");
            }
        }

        var workflowFiles = Directory.EnumerateFiles(Path.Combine(repoRoot, ".github", "workflows"), "*.yml", SearchOption.TopDirectoryOnly)
            .Select(path => (RelativePath: Path.GetRelativePath(repoRoot, path).Replace('\\', '/'), Content: File.ReadAllText(path)))
            .OrderBy(item => item.RelativePath, StringComparer.Ordinal)
            .ToList();

        var selfTestPaths = new HashSet<string>(StringComparer.Ordinal)
        {
            Path.Combine("tests", "Cadence.UnitTests", "Packages", "LocalCiPlanTests.ClassifyScriptsContract.cs").Replace('\\', '/'),
            Path.Combine("tests", "Cadence.UnitTests", "Packages", "LocalCiPlanTests.ClassifyRouting.cs").Replace('\\', '/'),
        };
        var testSourceFiles = Directory.EnumerateFiles(Path.Combine(repoRoot, "tests"), "*.cs", SearchOption.AllDirectories)
            .Select(path => (RelativePath: Path.GetRelativePath(repoRoot, path).Replace('\\', '/'), Content: File.ReadAllText(path)))
            .Where(item => !selfTestPaths.Contains(item.RelativePath))
            .OrderBy(item => item.RelativePath, StringComparer.Ordinal)
            .ToList();

        foreach (string scriptPath in scriptRelativePaths)
        {
            var outputs = RunClassifyScript(scriptPath);
            var matchedDomains = ClassifyDomainOutputKeys
                .Where(key => string.Equals(outputs.GetValueOrDefault(key), "true", StringComparison.Ordinal))
                .ToList();

            bool hasDisposition = dispositions.TryGetValue(scriptPath, out var disposition);
            if (matchedDomains.Count == 0 && !hasDisposition)
            {
                violations.Add(
                    $"Unclassified script '{scriptPath}' matches no CI domain ({string.Join(", ", ClassifyDomainOutputKeys)}) in .github/workflows/ci.yml (classify). "
                    + "Route it to its owning CI domain in .github/workflows/ci.yml or document it in NonDomainScriptDispositions if it is strictly local-only or runs unconditionally.");
                continue;
            }

            if (hasDisposition && matchedDomains.Count > 0)
            {
                violations.Add(
                    $"Script '{scriptPath}' is listed in NonDomainScriptDispositions but already routes to CI domain(s) [{string.Join(", ", matchedDomains)}]; remove it from NonDomainScriptDispositions.");
            }

            if (hasDisposition && disposition is not null)
            {
                string fileName = Path.GetFileName(scriptPath);
                var referencingWorkflows = workflowFiles
                    .Where(wf => wf.Content.Contains(scriptPath, StringComparison.Ordinal) || wf.Content.Contains(fileName, StringComparison.Ordinal))
                    .Select(wf => wf.RelativePath)
                    .ToList();

                var nonCiWorkflows = referencingWorkflows
                    .Where(wf => !string.Equals(wf, ".github/workflows/ci.yml", StringComparison.Ordinal))
                    .ToList();

                if (nonCiWorkflows.Count > 0)
                {
                    violations.Add(
                        $"Disposition script '{scriptPath}' is referenced by release/sync/nightly workflow(s) [{string.Join(", ", nonCiWorkflows)}] and must be routed to a CI domain instead of NonDomainScriptDispositions.");
                }

                if (disposition.Kind == ScriptNonDomainDispositionKind.LocalOnlyHelper && referencingWorkflows.Count > 0)
                {
                    violations.Add(
                        $"Local-only disposition script '{scriptPath}' is referenced by workflow(s) [{string.Join(", ", referencingWorkflows)}] and must not be marked local-only.");
                }

                if (disposition.Kind == ScriptNonDomainDispositionKind.UnconditionalCiJob
                    && !referencingWorkflows.Contains(".github/workflows/ci.yml", StringComparer.Ordinal))
                {
                    violations.Add(
                        $"Unconditional-CI disposition script '{scriptPath}' is not referenced by .github/workflows/ci.yml.");
                }

                var referencingTests = testSourceFiles
                    .Where(t => t.Content.Contains(scriptPath, StringComparison.Ordinal) || t.Content.Contains(fileName, StringComparison.Ordinal))
                    .Select(t => t.RelativePath)
                    .ToList();

                if (referencingTests.Count > 0)
                {
                    violations.Add(
                        $"Disposition script '{scriptPath}' is referenced by .NET test file(s) [{string.Join(", ", referencingTests)}] and must be routed to DOTNET=true instead of NonDomainScriptDispositions.");
                }
            }
        }

        return violations;
    }
}
