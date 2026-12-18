using System;

using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services.Runners;

/// <summary>Runs the <c>merge-readiness</c> and <c>branch-freshness</c> Git policy quality gates.</summary>
public static class GitPolicyGateRunner
{
    public static bool CheckMergeReadiness(GateContext ctx)
    {
        if (ctx.PreCommit)
        {
            return true;
        }

        string effectiveBaseRef = GitRevisionScopeService.NormalizeBaseRef(ctx.BaseRef);
        var scope = GitRevisionScopeService.ResolveEventScope(ctx.RepoRoot, effectiveBaseRef, ctx.PushBefore, ctx.EventName, ctx.GitRef);
        if (scope.Kind == GitEventScopeKind.UnprotectedTargetRef)
        {
            Console.WriteLine($"[MERGE-READINESS] [ERROR] Unsupported target ref '{scope.GitRef}' for event '{scope.EventName}'.");
            return false;
        }

        if (scope.Kind == GitEventScopeKind.TargetRef)
        {
            if (scope.HeadCommit is null)
            {
                Console.WriteLine("[MERGE-READINESS] [ERROR] Could not resolve HEAD commit.");
                return false;
            }

            Console.WriteLine($"[MERGE-READINESS] Protected target ref '{scope.GitRef}' ({scope.EventName}) verified at HEAD; skipping branch merge-tree check against '{effectiveBaseRef}'.");
            return true;
        }

        if (scope.Kind is GitEventScopeKind.PushCommitRange or GitEventScopeKind.NewBranchPush &&
            string.IsNullOrWhiteSpace(ctx.BaseRef))
        {
            if (scope.HeadCommit is null)
            {
                Console.WriteLine("[MERGE-READINESS] [ERROR] Could not resolve HEAD commit.");
                return false;
            }

            Console.WriteLine($"[MERGE-READINESS] Push scope ({scope.Kind}) verified on HEAD; skipping branch merge-tree check against '{effectiveBaseRef}'.");
            return true;
        }

        var preview = GitRevisionScopeService.PreviewMergeTree(ctx.RepoRoot, effectiveBaseRef, "HEAD");
        if (!preview.Succeeded)
        {
            Console.WriteLine($"[MERGE-READINESS] [ERROR] {preview.ErrorMessage}");
            if (preview.HasConflicts && preview.ConflictingFiles.Count > 0)
            {
                foreach (string conflictPath in preview.ConflictingFiles)
                {
                    Console.WriteLine($"  ✖ {conflictPath}");
                }
            }

            return false;
        }

        Console.WriteLine(
            $"[MERGE-READINESS] ✔ HEAD merges cleanly with '{preview.EffectiveBaseRef}' (behind by {preview.BehindCount} commit(s); tree {preview.TreeOid}).");
        return true;
    }

    public static bool CheckBranchFreshness(GateContext ctx)
    {
        string baseRef = GitRevisionScopeService.NormalizeBaseRef(ctx.BaseRef);
        var scope = GitRevisionScopeService.ResolveEventScope(ctx.RepoRoot, baseRef, ctx.PushBefore, ctx.EventName, ctx.GitRef);
        if (scope.Kind == GitEventScopeKind.UnprotectedTargetRef)
        {
            Console.WriteLine($"[BRANCH-FRESHNESS ERROR] Unsupported target ref '{scope.GitRef}' for event '{scope.EventName}'.");
            return false;
        }

        if (scope.Kind == GitEventScopeKind.TargetRef)
        {
            if (scope.HeadCommit is null)
            {
                Console.WriteLine("[BRANCH-FRESHNESS ERROR] Could not resolve HEAD commit.");
                return false;
            }

            Console.WriteLine($"Protected target ref '{scope.GitRef}' ({scope.EventName}): skipping branch-freshness ancestor check against '{baseRef}'.");
            return true;
        }

        if (scope.Kind is GitEventScopeKind.PushCommitRange or GitEventScopeKind.NewBranchPush &&
            string.IsNullOrWhiteSpace(ctx.BaseRef))
        {
            Console.WriteLine("Push-scoped run (--push-before): skipping branch-freshness ancestor check.");
            return true;
        }

        if (GateProcessRunner.RunQuietProcess(ctx.RepoRoot, "git", "rev-parse", "--verify", "--quiet", baseRef) != 0)
        {
            Console.WriteLine($"[BRANCH-FRESHNESS ERROR] '{baseRef}' was not found. Fetch the base branch so branch ancestry can be verified.");
            return false;
        }

        if (GateProcessRunner.RunQuietProcess(ctx.RepoRoot, "git", "merge-base", "--is-ancestor", baseRef, "HEAD") != 0)
        {
            Console.WriteLine($"[BRANCH-FRESHNESS] Branch HEAD is behind '{baseRef}'. Rebase or merge '{baseRef}' before merging (enforces strict status check policy locally).");
            return false;
        }

        Console.WriteLine($"✔ Branch HEAD includes {baseRef}.");
        return true;
    }
}
