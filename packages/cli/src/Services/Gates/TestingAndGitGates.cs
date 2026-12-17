using System.Collections.Generic;

using Cadence.Cli.Services.Runners;
using Cadence.Compliance;
using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services.Gates;

/// <summary>GxP RTM, snapshot guard, baseline ratchet, Git policy, public bundle, and .NET test suite quality gates (gates 40–47).</summary>
public static class TestingAndGitGates
{
    public static IReadOnlyList<QualityGate> All { get; } =
    [
        new("rtm", ["gxp-rtm-validate"],
            "Requirement tags name known requirements and sit on test methods, and the generated documents match their integrity stamps and are not drafts",
            ctx => GxpRtmValidatorService.ValidateGxpRtm(ctx.RepoRoot, ctx.EventName, ctx.GitRef)),
        new("gxp-snapshot", ["gxp-snapshot-guard"],
            "The branch or push range does not change the generated RTM, IQ/OQ/PQ report or `docs/SDLC/runs/` unless `CADENCE_GXP_SNAPSHOT=1` (ADR-2532)",
            ctx => GxpSnapshotGuardService.Check(ctx.RepoRoot, ctx.PreCommit, baseRef: ctx.BaseRef, pushBefore: ctx.PushBefore, eventName: ctx.EventName, gitRef: ctx.GitRef) == 0)
        {
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "checks the staged files instead of the branch",
        },
        new("baseline-ratchet", ["baselines"],
            "No ratchet baseline gate (`*.baseline.txt`, `*-baseline.txt`, `baselines/deid/*.baseline.txt`, `baselines/secrets/*.secrets.baseline.json`) gained an entry without a `Baseline-Growth: <path> +<count> - <reason>` trailer on the commit that grew it",
            ctx => BaselineRatchetService.Check(ctx.RepoRoot, ctx.PreCommit, baseRef: ctx.BaseRef, pushBefore: ctx.PushBefore, eventName: ctx.EventName, gitRef: ctx.GitRef) == 0)
        {
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "checks staged files against `HEAD`; `CADENCE_BASELINE_GROWTH=\"<path> +<count> - <reason>\"` admits growth",
        },
        new("merge-readiness", ["check-merge-readiness"],
            "Verifies `origin/main` (or `--base`) is present, shares history with `HEAD`, and merges cleanly via `git merge-tree --write-tree` without conflicts",
            GitPolicyGateRunner.CheckMergeReadiness)
        {
            PreCommit = PreCommitMode.Skipped,
            PreCommitNote = "skipped so pre-commit stays offline and fast; runs in `cadence check`, `cadence ci`, pull requests, and `merge_group`",
        },
        new("public-bundle", ["validate-public-bundle"],
            "Zero-exemption post-build scan of `docs/.vitepress/dist`, `apps/web/dist`, and `apps/subject-portal/dist` for national IDs, unapproved emails, secrets, external assets, executable local URLs, CSP meta headers, `axe-core`/`keycloak-js` demo contamination, forbidden modulepreloads, and standalone/staged cold-boot byte budgets (skipped in unscoped `cadence check` only when all three `dist/` folders are absent; fails closed on partial `dist/` or direct `check public-bundle`)",
            ctx => PublicBundleValidatorService.ValidatePublicBundles(ctx.RepoRoot) == 0)
        {
            PreCommit = PreCommitMode.Skipped,
            PreCommitNote = "post-build gate; skipped in unscoped `check` only when all three `dist/` folders are absent, and enforced fail-closed in `docs-build` and `deploy-docs`",
            PostBuild = true,
            PostBuildSkipNote = "post-build gate; none of docs/.vitepress/dist, apps/web/dist, or apps/subject-portal/dist exist yet (build bundles or run 'pnpm cadence check public-bundle')",
        },
        new("branch-freshness", ["check-branch-freshness", "validate-branch-freshness"],
            "Branch `HEAD` includes `origin/main` (or `--base <ref>`) so local and PR runs enforce strict branch-freshness policy",
            GitPolicyGateRunner.CheckBranchFreshness)
        {
            PreCommit = PreCommitMode.Skipped,
            PreCommitNote = "skipped on commit so local work-in-progress commits stay offline; run by `cadence check` before push",
        },
        new("architecture-tests", ["arch-tests"],
            "Hexagonal layering, direct-write IL sentinels, RBAC grant inventory, cross-service isolation, and kernel boundary invariants across all discovered architecture test projects",
            DotnetTestGateRunner.CheckArchitectureTests)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "runs when staged files touch backend C#/MSBuild, architecture baselines, or test files; skips docs-only and non-test frontend asset commits",
        },
        new("unit-tests", ["dotnet-unit-tests"],
            ".NET unit test suites dynamically discovered from Cadence.slnx (<CadenceTestTier>Unit</CadenceTestTier>)",
            ctx => DotnetTestGateRunner.CheckDotnetTestTier(ctx.RepoRoot, CadenceTestTier.Unit))
        {
            PreCommit = PreCommitMode.Skipped,
            PreCommitNote = "full xUnit unit test suite; run by `cadence check` and CI's `dotnet-test-unit` job",
        },
    ];
}
