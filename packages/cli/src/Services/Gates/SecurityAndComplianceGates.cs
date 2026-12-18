using System.Collections.Generic;

using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services.Gates;

/// <summary>Workflow security, rulesets, service isolation, RBAC permission matrix, secrets, and DEID quality gates (gates 24–29).</summary>
public static class SecurityAndComplianceGates
{
    public static IReadOnlyList<QualityGate> All { get; } =
    [
        new("workflow-security", ["validate-workflow-security", "action-pinning", "check-action-pinning"],
            "40-hex commit SHAs with version comments, `sha256:` digests on `docker://` refs, `persist-credentials: false` and no fork checkouts on `actions/checkout`, fork-guarded PR write permissions, typed non-interpolated `workflow_dispatch` inputs, no direct or nested `inputs.*` / untrusted `github.event.*` / `github.head_ref` interpolation in `run:` scripts, ref-guarded dispatch triggers, least-privilege permissions, and no masked shell errors across `.github/workflows` and `.github/actions`",
            ctx => WorkflowSecurityValidatorService.ValidateWorkflowSecurity(ctx.Files, ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader) == 0)
        { TakesFiles = true },
        new("rulesets", ["validate-rulesets"],
            "Branch and signed `v*` tag rulesets in `.github/rulesets/*.json`, `pull_request`-only branch bypasses, release-admin-only tag bypasses, `merge_queue` policy, strict status checks, `CI Gate` upstream job coverage, `edited` / `merge_group` / `git merge-tree` conflict-check parity, and no `GITHUB_TOKEN` workflow merges",
            ctx => RulesetService.Validate(ctx.RepoRoot, preCommit: ctx.PreCommit, indexReader: ctx.IndexReader) == 0)
        {
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "validates staged `.github/rulesets` and `.github/workflows` blobs",
        },
        new("imports", ["validate-imports"],
            "No cross-service direct imports, qualified namespace references, or reflection string lookups across `apps/<service>` (ratcheted by `cross-service-isolation.baseline.txt`)",
            ctx => ImportValidatorService.ValidateImports(ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader) == 0)
        {
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "validates staged `apps/<service>` C# blobs and `cross-service-isolation.baseline.txt` against cross-service imports and reflection lookups",
        },
        new("permission-matrix", ["validate-permission-matrix", "rbac-matrix"],
            "Static role-to-permission grants in `PermissionMatrix` and repository RBAC sources do not exceed the shrink-only `permission-matrix/` shards",
            ctx => PermissionMatrixRatchetService.Check(ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader) == 0)
        {
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "checks staged RBAC sources and `permission-matrix/` shards against the shrink-only grant inventory",
        },
        new("security", ["audit-security", "detect-secrets", "secrets-scan"],
            "Scans changed or tracked files for hard-coded secrets, high-entropy strings, credentials, and tokens against sharded `baselines/secrets/` SHA-1 hashes",
            ctx => SecurityAuditorService.AuditSecurity(ctx.TargetFiles, ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader, baseRef: ctx.BaseRef, pushBefore: ctx.PushBefore, eventName: ctx.EventName, gitRef: ctx.GitRef, forceTrackedScope: ctx.ForceTrackedScope, includeUntracked: ctx.IncludeUntracked) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "scans staged blobs against sharded `baselines/secrets/` SHA-1 hashes without touching unstaged working-tree edits",
        },
        new("deid", ["deid-compliance-scan"],
            "PHI/PII in changed or tracked files including authored `docs/`, root portal docs, `.vue` templates and `stores/` (vendored `docs/CDISC/`, `docs/NCI/`, `docs/SDLC/runs/` and `baselines/` excluded), ratcheted by per-unit `baselines/deid/<unit>.baseline.txt` shards; a line that is not PHI takes a `deid-ignore` comment",
            ctx => DeidComplianceService.ScanDeidCompliance(ctx.Files, ctx.RepoRoot, preCommit: ctx.PreCommit, indexReader: ctx.IndexReader, baseRef: ctx.BaseRef, pushBefore: ctx.PushBefore, eventName: ctx.EventName, gitRef: ctx.GitRef, forceTrackedScope: ctx.ForceTrackedScope, includeUntracked: ctx.IncludeUntracked) == 0)
        { TakesFiles = true },
    ];
}
