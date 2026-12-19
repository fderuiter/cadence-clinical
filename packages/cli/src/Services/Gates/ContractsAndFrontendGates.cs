using System.Collections.Generic;

using Cadence.Cli.Services.Runners;
using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services.Gates;

/// <summary>OpenAPI, API clients, MSW parity, EF Core schema docs, path patterns, query linting, dependencies, doc index, and demo manifest gates (gates 30–39).</summary>
public static class ContractsAndFrontendGates
{
    public static IReadOnlyList<QualityGate> All { get; } =
    [
        new("openapi", ["auto-stage-openapi"], "`docs/openapi` matches what the .NET services serve, and `docs/api` matches `docs/openapi`",
            ctx => PreCommitOpenApiService.ExecutePreCommitOpenApi(ctx.RepoRoot, quick: ctx.PreCommit, targetFiles: ctx.TargetFiles, indexReader: ctx.IndexReader) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "exports specs only for the services the staged C# files touch, otherwise checks staged `docs/api` against staged `docs/openapi`",
        },
        new("api-clients", ["validate-api-clients"],
            "The web API types are generated from the current `docs/openapi`, and the frontend workspace typechecks against them (`pnpm -r typecheck`)",
            ctx => ApiClientValidatorService.ValidateApiClients(ctx.RepoRoot, ctx.TargetFiles, ctx.PreCommit) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "runs `generate:api --check` and `pnpm -r typecheck` when staged files touch `docs/openapi` or frontend inputs; fails closed when `pnpm` or `apps/web/tsconfig.json` is missing",
        },
        new("msw-parity", ["validate-msw-parity"],
            "Every `/api/v1/*` MSW handler matches `docs/openapi/*_openapi.json` or is explicitly quarantined in `apps/web/src/mocks/demo-only-routes.json`, `packages/ui/mockGateway.js` enforces all signed endpoints in `docs/SDLC/Signature_Token_Cryptographic_Contract.md`, both MSW suites mount the pre-handler fail-closed gateway guard first, and `decodeReasonHeader` never injects a synthetic fallback reason",
            ctx => MswContractParityValidatorService.ValidateMswParity(ctx.RepoRoot) == 0),
        new("schema-doc", ["auto-stage-schema-doc"],
            "`docs/schema` matches the EF Core models, and all 18 persistence modules pass snapshot, `.Designer.cs`, attribute, and DDL uniqueness checks",
            ctx => ContractAndDocsGateRunner.CheckSchemaDoc(ctx))
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "runs the drift check when staged files include Entity Framework entities, migrations, configurations, or `docs/schema`",
        },
        new("path-patterns", ["validate-path-patterns"],
            "No `tmp`, `temp`, `scratch` or `old_src` directories, `.vue` files only under `apps/`, `packages/` and `docs/.vitepress/`, `.sh` files only under `scripts/`",
            ctx => PathPatternValidatorService.ValidatePathPatterns(ctx.Files, ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader) == 0)
        { TakesFiles = true },
        new("query-linter", ["query-style-linter"], "No interpolated SQL string passed to `FromSqlRaw` or `ExecuteSqlRaw`, and no comparison with a boolean literal",
            ctx => QueryLinterService.LintQueries(ctx.Files, ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader) == 0)
        { TakesFiles = true },
        new("vulnerabilities", ["validate-vulnerabilities"],
            "NuGet and pnpm dependency vulnerabilities not exempted by a valid `docs/SDLC/vulnerability_exclusions_ledger.json` entry (fails closed on missing or broken scanners)",
            ctx => VulnerabilityAuditorService.AuditVulnerabilities(ctx.RepoRoot, targetFiles: ctx.TargetFiles, preCommit: ctx.PreCommit, indexReader: ctx.IndexReader) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "validates `docs/SDLC/vulnerability_exclusions_ledger.json` offline and scans only ecosystems with staged manifests, lockfiles or ledger edits",
        },
        new("licenses", ["validate-licenses", "spdx-licenses"],
            "SPDX license allowlist, denylist, and time-bounded exemption scope compliance across all resolved NuGet and pnpm dependencies against `docs/SDLC/license_policy.json`",
            ctx => LicenseComplianceService.ValidateLicenses(ctx.RepoRoot, targetFiles: ctx.TargetFiles, preCommit: ctx.PreCommit, indexReader: ctx.IndexReader) == 0)
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "validates `docs/SDLC/license_policy.json` offline and scans only ecosystems with staged dependency manifests, lockfiles, or policy edits",
        },
        new("frontend-dependencies", ["validate-frontend-dependencies"],
            "All direct frontend workspace dependencies in `package.json` manifests are allowlisted in `tools/approved-dependencies.json` (`tools/frontend-checks/approved-dependencies.mjs`)",
            ctx => FrontendQualityGateService.CheckApprovedDependencies(ctx.RepoRoot) == 0),
        new("dependencies", ["validate-dependencies"],
            "Valid JSON/XML/YAML across workspace `package.json`, `pnpm-workspace.yaml`, `pnpm-lock.yaml`, `.config/dotnet-tools.json`, `Directory.Build.props`, and `Directory.Packages.props` manifests, lockstep NuGet/pnpm/CLI cohorts, `Directory.Packages.props` direct or transitive consumer reachability, comment-stripped `.csproj` and npm package usage, `pnpm-lock.yaml` catalog peer parity and ratcheted multi-version families, unique `.github/dependabot.yml` update targets and group/ignore rules, synchronized `PostgresTestImage` `@sha256` digests across Compose, CI, and AppHost, and no forbidden client-side crypto (`node-forge`, `elliptic`, `jose`) or runtime test-harness (`axe-core`, `@axe-core/playwright`, `vitest`, `@vue/test-utils`, `jsdom`, `fake-indexeddb`, `msw`) packages",
            ctx => DependencyValidatorService.ValidateDependencies(ctx.RepoRoot, ctx.PreCommit, ctx.IndexReader) == 0)
        {
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "validates staged dependency manifests, `.csproj`/C#/JS/TS consumers, `pnpm-lock.yaml`, `.github/dependabot.yml`, Compose, CI workflow, and AppHost blobs",
        },
        new("doc-index", ["validate-doc-index"], "Every non-ADR Markdown document under `docs/` is listed in its owning category shard (`docs/ROOT_INDEX.md`, `docs/<category>/INDEX.md`, `docs/<category>/DOC_INDEX.md`), sorted alphabetically by file path, and `docs/DOCUMENTATION_INDEX.md` links only to shards",
            ctx => DocIndexSyncService.SyncDocIndex(check: true, repoRoot: ctx.RepoRoot) == 0),
        new("demo-manifest", ["validate-demo-manifest"],
            "`packages/demo-fixtures/demo-seed.json` matches `docker/cadence-realm.json` in memory with zero committed `manifest.js` or `manifest.d.ts` files",
            ctx => ContractAndDocsGateRunner.CheckDemoManifest(ctx))
        {
            TakesFiles = true,
            PreCommit = PreCommitMode.Quick,
            PreCommitNote = "runs when staged files touch `packages/demo-fixtures`, `DevelopmentDemoData.cs`, `ExecutionDbSeeder.cs` or `docker/cadence-realm.json`, otherwise skips it",
        },
    ];
}
