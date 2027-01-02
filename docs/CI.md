# Continuous Integration

How CI is set up, which checks run where, and how to reproduce and fix each failure locally. The Cadence CLI runs as
`pnpm cadence <command>` (via `scripts/run-cli.js`, which builds `./bin/cadence` on demand as a local `Debug` binary or
reuses/publishes a `Release` Native AOT binary in CI).

## Workflows

<!-- ci-workflows:begin (generated from .github/workflows/*.yml by `pnpm cadence generate-cli-docs`; do not edit) -->

_Synthesized at docs build time by `pnpm docs:build` (`cadence generate-cli-docs --output-dir docs/.generated`). Run
`pnpm cadence generate-cli-docs --output-dir docs/.generated` to inspect the live workflow inventory._

<!-- ci-workflows:end -->

### `ci.yml` jobs

<!-- ci-jobs:begin (generated from .github/workflows/ci.yml and CiPlan by `pnpm cadence generate-cli-docs`; do not edit) -->

_Synthesized at docs build time by `pnpm docs:build` (`cadence generate-cli-docs --output-dir docs/.generated`). Run
`pnpm cadence generate-cli-docs --output-dir docs/.generated` to inspect the live `ci.yml` job matrix._

<!-- ci-jobs:end -->

### Branch rulesets and local reconciliation

`.github/rulesets/main.json` (`refs/heads/main`) and `.github/rulesets/release_branches.json` (`refs/heads/release/*`)
restrict repository-administrator bypasses (`actor_id: 5`, `RepositoryRole`) to `bypass_mode: "pull_request"`
(rejecting `"always"` direct-push bypasses), enforce `strict_required_status_checks_policy: true`, non-fast-forward,
deletion, and code-owner pull-request review protections, and require only two GitHub Actions (`integration_id: 15368`)
checks: `CI Gate` (`ci.yml`) and `Check for Merge Conflicts` (`conflict-check.yml`), decoupling branch protection rules
from internal CI job refactors. `.github/rulesets/main.json` also declares a `merge_queue` rule (`SQUASH`, `ALLGREEN`),
and both `ci.yml` and `conflict-check.yml` subscribe to `merge_group` triggers alongside `pull_request`.
`.github/rulesets/version_tags.json` enforces `required_signatures`, `deletion`, and `non_fast_forward` on both
`refs/tags/v*` and `refs/tags/qualification-v*`, while `.github/rulesets/version_tags_creation.json` enforces
`creation` with `bypass_actors` pinned to release admins (`actor_id: 5`, `actor_type: "RepositoryRole"`,
`bypass_mode: "always"`).

The `rulesets` quality gate (`pnpm cadence check rulesets`, and against staged index blobs in
`pnpm cadence check --pre-commit`) fails closed if `.github/rulesets` is missing and verifies ruleset JSON schema,
`pull_request`-only branch bypasses, release-admin tag signing/creation/deletion/non-fast-forward protections,
`merge_queue` parameters, strict status check policy, unconditional `CI Gate` upstream job coverage (inspecting
`scripts/ci/evaluate-ci-gate.sh` from workspace or staged index blobs), `edited` trigger and fail-closed
`git merge-tree --write-tree` parity on `conflict-check.yml`, `pull_request` + `merge_group` workflow parity, and the
absence of `GITHUB_TOKEN` workflow merges (`pnpm cadence rulesets --dry-run` also validates workflow coverage when
`.github/rulesets` is absent). Maintainers preview and reconcile rulesets with admin credentials via
`pnpm cadence rulesets --dry-run` and `pnpm cadence rulesets` (`gh api` sync; fails non-zero on API or permission
errors): `--profile paused-actions` (the default when hosted runners are paused) applies deletion, non-fast-forward,
pull-request review, `pull_request` branch bypass, and release-admin tag rules while omitting `required_status_checks`
and `merge_queue` so paused runners do not deadlock PRs, whereas `--profile active-actions` reconciles the full
declarative ruleset payload including status checks and merge queue enforcement.

`native-aot-build` in `ci.yml` along with `production-pipeline.yml` and `deploy-docs.yml` cache `./bin/cadence` via
`actions/cache` (keyed on global MSBuild files, `packages/cli/src/**`, and all `Cadence.Cli` `ProjectReference` trees),
while downstream CLI jobs in `ci.yml` (`static-and-lint`, `repo-quality`, `dotnet-quality`, `docs-build`, `security`,
and `compliance`) download the run-scoped `cadence-cli-${{ github.run_id }}-${{ github.run_attempt }}` artifact
produced by `native-aot-build`. Every `actions/setup-dotnet` step in a job that restores NuGet packages hashes
`global.json`, `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props`, `NuGet.Config`, and
`**/*.csproj` (`native-aot-build` guards `Setup .NET SDK` on `steps.cadence-cli-cache.outputs.cache-hit != 'true'`,
while non-restoring CLI artifact consumers omit `cache: true` so `Post Setup .NET SDK` never fails on an unpopulated
`~/.nuget/packages/` directory).

Both `production-pipeline.yml` and `deploy-docs.yml` accept `on: workflow_call` only from `ci.yml` on pushes or
ref-guarded `workflow_dispatch` runs (where `cancel-in-progress` is disabled so release evidence runs complete):
`release-and-archive` (`production-pipeline.yml`, on `main`, `release/*`, and `v*` tags, gated on all validation jobs
and forwarding `gxp-unit-test-evidence`, `gxp-test-evidence`, `gxp-browser-test-evidence`, and `cadence-cli` artifacts
into `gxp snapshot --results-dir TestResults/gxp`, 400-day evidence archiving, GHCR digest-pinned container publishing,
and immutable GitHub Releases on `v*` tags) and `deploy-docs` (`deploy-docs.yml`, on `main`, gated on all validation
jobs independently of `release-and-archive` so documentation publishing and release archiving run in parallel).

Verify container and Compose changes locally before pushing (or when hosted runners are paused) with
`pnpm cadence check hadolint`, `pnpm cadence check arch-drift`, `docker compose -f docker/docker-compose.yml config -q`,
`docker build -t cadence-gateway:latest -f docker/Dockerfile.dotnet --target runtime --build-arg APP_NAME=gateway .`
(or any target `APP_NAME`), and `pnpm cadence ci --job container-security` (which builds the active container matrix
images and runs `trivy image --exit-code 1 --ignore-unfixed --pkg-types os,library --severity CRITICAL,HIGH` on each
image; `docker compose -f docker/docker-compose.yml config -q` runs in `static-and-lint`). Verify dependency and
container pin alignment across MSBuild properties (`Directory.Build.props`, `Directory.Packages.props`, and
`CADDEP001`–`CADDEP004` in `Directory.Build.targets`), `xunit.v3` / `TngTech.ArchUnitNET.xUnitV3` test assets, the
`pnpm-workspace.yaml` `catalog:`, `.config/dotnet-tools.json`, statistical Dockerfiles, `PostgresTestImage.cs`
`@sha256` digest parity (`docker/docker-compose.yml`, `.github/workflows/ci.yml`,
`.github/workflows/production-pipeline.yml`, `apps/apphost/src/Program.cs`), and `.github/dependabot.yml` (ADR-2527,
ADR-2528, ADR-2533, ADR-TOOLING-20261228-let-dependabot-updates-run-to-completion) with:

```bash
dotnet restore Cadence.slnx && dotnet build Cadence.slnx
pnpm install --frozen-lockfile && pnpm cadence check dependencies
dotnet test tests/Cadence.UnitTests/Cadence.UnitTests.csproj \
  --filter "FullyQualifiedName~ContainerImagePinTests|FullyQualifiedName~PostgresVersionPinTests"
```

> [!IMPORTANT]
> GitHub Actions runs `.github/workflows/ci.yml` and `.github/workflows/conflict-check.yml` on pull requests,
> `merge_group` runs, and pushes (`main`, `release/*`, and `v*` tags). Before pushing or merging, run
> `pnpm cadence ci` (or `make ci`) locally: it fails closed on `merge-readiness` when staged, unstaged, or untracked
> edits exist unless `--include-uncommitted` synthesizes an ephemeral snapshot commit via a temporary Git index without
> mutating your checkout, fetches `--base <ref>` into `refs/remotes/<remote>/<branch>` (resolving commit SHAs,
> `HEAD~1`, and local tags directly without `git fetch`, or skipping fetch under `--offline`), synthesizes a merged
> commit via `git merge-tree --write-tree` (failing immediately with conflicted file paths on conflict), pins
> synthesized commits under `refs/cadence-ci/<runId>`, and runs the pull-request jobs above inside a disposable
> detached worktree under `Path.GetTempPath()` while reusing read-only `.cadence` toolchains from your checkout without
> mutating it. It requires `actionlint`, `hadolint`, and `shellcheck` (in `.cadence/bin` or on `PATH`), `bash` on
> `PATH`, `docker` (with a running Docker daemon) and `trivy` when container or dependency files change (or with
> `--job container-security`), plus PostgreSQL 18 (`*.database.txt` evidence and full database test execution) for
> `.NET` tests and `compliance`, and fails when any required binary, daemon, or database evidence is missing unless
> `--allow-missing-tools` or `--allow-db-skip` (or `--allow-skip` for both) is passed ([cli.md](cli.md#cadence-ci)). A
> full run takes about 20 minutes: `CADENCE_TEST_POSTGRES=<connection string> pnpm cadence ci`. Without a terminal (an
> AI agent, a script, a pipe, a git hook) the CLI prints plain text, so its output can be redirected to a file as it is.

### CodeQL Advanced Setup (`codeql.yml`) cutover and rollback

Static security analysis is managed in-repo by `.github/workflows/codeql.yml` (CodeQL Advanced Setup) rather than
out-of-repo GitHub CodeQL Default Setup (`event: dynamic`). CodeQL remains non-blocking in `.github/rulesets/main.json`
and `.github/rulesets/release_branches.json` (which require only `CI Gate` and `Check for Merge Conflicts`) so
language-scoped pull-request skips never stall mergeability.

GitHub Code Scanning enforces mutual exclusion between Default Setup and an Advanced Setup workflow to prevent
duplicate SARIF uploads. Maintainers must follow this ordered sequence:

1. **Pre-merge cutover (Default Setup -> Advanced Setup):**
   - In GitHub **Repository Settings -> Code security & analysis -> Code scanning**, disable **CodeQL default setup**
     before merging the pull request that introduces `.github/workflows/codeql.yml`.
   - Merge the pull request introducing `.github/workflows/codeql.yml` to `main`.
   - Verify that the subsequent `push` run of `CodeQL` on `main` completes all three matrix languages (`csharp`,
     `javascript-typescript`, `actions`) and uploads SARIF results to **Security -> Code scanning** with zero
     duplicate-setup errors and no new `event: dynamic` runs.
2. **Rollback (Advanced Setup -> Default Setup):**
   - Remove `.github/workflows/codeql.yml` and merge the deletion to `main` first.
   - Only after `.github/workflows/codeql.yml` is absent from `main`, re-enable **CodeQL default setup** in
     **Repository Settings -> Code security & analysis**.

## Quality gates

The `.NET Quality & Sentinel Checks` job also runs `tests/architecture/Cadence.Architecture.Tests.csproj` on pull
requests. This suite checks module boundaries and ADR governance, including decision metadata, supersession, and
registry drift. The native `adrs` and `doc-index` gates continue to validate domain indexes and documentation
structure.

`pnpm cadence check` runs every gate in `packages/cli/src/Services/QualityGates.cs`, the one registry of quality gates.
Revision-scoped gates resolve staged, branch (`--base <ref>`), ancestor push (`--push-before <sha>`), new-branch push
(40-zero `BEFORE_SHA` on `refs/heads/*`), target-ref (`workflow_dispatch` and `refs/tags/v*` via `GITHUB_EVENT_NAME`
and `GITHUB_REF`, or `--event-name` / `--git-ref`), and full-repository (`git ls-files -z`) scopes in C# through
`GitRevisionScopeService` rather than shell pipelines. The pre-commit hook runs `pnpm cadence check --pre-commit`
(below), and CI partitions the registry across runtime jobs with `--exclude` (`actionlint`, `prettier`, `eslint`,
`typecheck`, `hadolint`, `shellcheck`, and `api-clients` run in `static-and-lint`; `vulnerabilities` alongside
`clean-secrets`, `security`, and `deid` runs in `security`; `public-bundle` runs in `docs-build` and `deploy-docs.yml`
after static bundle compilation; `architecture-tests` and `unit-tests` run in `dotnet-test-unit`; `dotnet-format`,
`dotnet-format-style`, `openapi`, and `schema-doc` run in `dotnet-quality`; and the always-on `repo-quality` job runs
all remaining gates with `--base "origin/$BASE_REF"` on pull requests and `merge_group` runs and
`--push-before "$BEFORE_SHA"` on pushes).

Run one gate with `pnpm cadence check <gate>`; an unknown gate name (or unknown `--exclude` gate) fails. Contributors
running pre-commit hooks, `pnpm cadence check`, or `pnpm cadence ci` locally must restore `Cadence.sln`
(`dotnet restore Cadence.sln`), provision local guardrails via `pnpm cadence doctor --auto-fix --minimal` (or
`./scripts/setup_wizard.sh --minimal` / `pwsh scripts/setup_wizard.ps1 -Minimal`, which runs `dotnet tool restore`,
installs `pnpm` workspace dependencies, and installs SHA-256-verified `actionlint` v1.7.12, `hadolint` v2.17.0, and
`shellcheck` v0.12.0 into `.cadence/bin`), and build the static bundles
(`pnpm --filter ui build && pnpm docs:build && pnpm docs:stage-demos`) before running `check public-bundle` directly
(unscoped `cadence check` skips `public-bundle` only when all three `dist/` directories are absent and fails closed on
partial `dist/` output, while direct `check public-bundle` always fails closed), because `prettier`, `eslint`,
`typecheck`, `actionlint`, `hadolint`, `shellcheck`, `vulnerabilities`, and `public-bundle` all fail closed whenever
their toolchains or inputs are missing. The table is generated from the registry by `pnpm cadence generate-cli-docs`,
and the `cli-docs` gate fails when it is stale. [cli.md](cli.md#cadence-check) lists each gate's other names and what
the pre-commit hook does with it. `QualityGateRegistryTests` runs every gate against a fixture that must make it fail,
so a gate that cannot fail does not get in.

<!-- quality-gates:begin (generated from packages/cli/src/Services/QualityGates.cs by `pnpm cadence generate-cli-docs`; do not edit) -->

_Synthesized at docs build time by `pnpm docs:build` (`cadence generate-cli-docs --output-dir docs/.generated`). Run
`pnpm cadence check --help` or `pnpm cadence generate-cli-docs --output-dir docs/.generated` to inspect the live table._

<!-- quality-gates:end -->

`pnpm cadence check rtm` (or `gxp-rtm-validate`) validates the requirement tags and integrity stamps without
regenerating the matrix; it requires the matrix's test mapping to be current only with `CADENCE_GXP_SNAPSHOT=1`.
`pnpm cadence check gxp-snapshot` (or `gxp-snapshot-guard`) runs the snapshot guard.
`pnpm cadence check baseline-ratchet` (or `baselines`) runs the baseline ratchet
([docs/TESTING.md](TESTING.md#ratchet-baselines)); it runs inside `pnpm cadence check`, so CI's
`Run Cadence quality sentinels` step and `cadence ci` run it too.

### Dual-layer source and public bundle gates (ADR-2386, ADR-2497, ADR-2550)

- **Layer 1 (`deid` and `security` on tracked source):** `DeidComplianceService` scans application code, authored
  portal docs (`docs/`), staged root portal documents (`README.md`, `ARCHITECTURE.md`, `AGENTS.md`, `CONTEXT.md`,
  `CONTRIBUTING.md`, `SECURITY.md`, `SUPPORT.md`, `LICENSE`), `.vue` templates, and `stores/` (fulfilling ADR-2386).
  Only test suites (`tests/`), baseline shards (`baselines/`), tooling/infrastructure folders (`scripts/`, `docker/`,
  `packages/deid/`), vendored clinical standards (`docs/CDISC/`, `docs/NCI/`), generated OpenAPI/EF schema outputs
  (`docs/openapi/`, `docs/schema/`), and GxP qualification snapshots (`docs/SDLC/runs/`,
  `Requirements_Traceability_Matrix.md`, `IQ_OQ_PQ_Execution_Report.md`) are excluded from source DEID scans to protect
  snapshot integrity. `SecretScanner` (`check security`) scans source files including `.vue` templates and `scripts/`
  (such as `scripts/build-docs.js` and `scripts/stage-portal-demos.js`), and `baselines/secrets/config.json`
  (`clean-secrets`) does not exclude `dist/`.
- **Layer 2 (`public-bundle` on built static outputs):** `PublicBundleValidatorService`
  (`pnpm cadence check public-bundle` / `validate-public-bundle`) scans every generated text file in
  `docs/.vitepress/dist` (including co-hosted `/demo/` and `/subject-portal/` subpaths), `apps/web/dist`, and
  `apps/subject-portal/dist` with **zero comment or pragma exemptions** (`deid-ignore`, `deid: ignore`, and
  `pragma: allowlist` are ignored), failing closed if any bundle is missing or contains national identifiers,
  unapproved emails, secrets, external assets, executable local backend URLs (`localhost`, `127.0.0.1`, `0.0.0.0`), or
  missing/permissive `Content-Security-Policy` `<meta>` directives.

## Pre-commit hook

`pnpm cadence doctor --auto-fix` (invoked by `make setup`, `make doctor`, `scripts/setup_wizard.sh`, and
`scripts/setup_wizard.ps1`) and `pnpm install` (`scripts/setup-git-hooks.js`) point git at `.githooks/`
(`git config core.hooksPath .githooks`), and `cadence doctor --auto-fix` provisions local `.NET` tools
(`dotnet tool restore`), `pnpm` workspace dependencies, and SHA-256-verified `actionlint` (`1.7.12`), `hadolint`
(`2.17.0`), and `shellcheck` (`0.12.0`) binaries in `.cadence/bin` before enabling `.githooks/pre-commit`. On Linux,
macOS, and Windows (via Git for Windows `sh`), `.githooks/pre-commit` is a fail-closed POSIX launcher that sources
`scripts/resolve_dotnet_env.sh` to verify `node` and a `global.json`-compatible `.NET 11` SDK are active (retaining
`$HOME/.dotnet/tools` on `PATH` and promoting `$DOTNET_ROOT`, `$HOME/.dotnet`, or `%LOCALAPPDATA%\Microsoft\dotnet`
only when `PATH` lacks `.NET 11` and `dotnet`, `host/fxr`, and `sdk/11.*` all exist) before delegating to
`node scripts/run-cli.js check --pre-commit`.

`cadence check --pre-commit` executes every gate in `QualityGates.cs` fail-closed against staged Git index blobs
(`GitIndexReader` via `git cat-file --batch`, without acquiring `.git/index.lock` or mutating working-tree files),
stopping at the first failing gate by default (`--fail-fast`) and treating deletion-only and clean merge commits
(`TargetFiles = []`) as a no-op across file-scoped gates (with the quick variants listed in
[cli.md](cli.md#cadence-check)):

- `dotnet-format` validates materialized staged C# and `.editorconfig` blobs, and `dotnet-format-style` checks staged
  C# files while failing closed if `dotnet` is missing or unstaged edits overlap MSBuild inputs.
- `prettier` and `eslint` stream staged JS, TS, Vue, CSS, JSON, Markdown, and YAML blobs over `stdin`, and `typecheck`
  runs `pnpm -r typecheck` when staged JS, TS, Vue, JSON, or YAML files are present (all failing closed if `pnpm` or
  `node_modules` is missing).
- `actionlint`, `hadolint`, and `shellcheck` validate materialized staged `.github/workflows`, `.github/actions`,
  `Dockerfile*`, `*.sh`, and `.githooks/*` blobs using `.cadence/bin` or `PATH` (failing closed when missing).
- `workflow-security` (also `action-pinning`), `rulesets`, `yaml`, `trailing-whitespace`, `end-of-file`, `sanitizer`
  (read-only error reporting on lowercase `@req:prd-…` tags), and `security` (alias `detect-secrets`) validate staged
  index blobs (40-char commit SHAs, `sha256:` container digests, `persist-credentials: false`, least-privilege
  permissions, ref-guarded typed `workflow_dispatch` inputs, declarative `.github/rulesets/*.json` presence,
  `pull_request`-only branch bypasses, `merge_queue` policy, and `CI Gate` / `merge_group` workflow parity, YAML
  syntax, whitespace/EOF hygiene, and secrets against `baselines/secrets/` SHA-1 shards natively in C#) without
  touching unstaged working-tree edits.
- `schema-doc` runs the drift check when staged files include Entity Framework entities, migrations, configurations, or
  `docs/schema`; `openapi` walks reverse `<ProjectReference>` edges so staged C# edits boot only dependent OpenAPI
  hosts (triggering full 17-service export only on global MSBuild changes, and failing closed if unstaged edits overlap
  MSBuild/spec inputs); `api-clients` runs `generate:api --check` and `pnpm -r typecheck` when staged files touch
  `docs/openapi` or frontend inputs; `vulnerabilities` validates `docs/SDLC/vulnerability_exclusions_ledger.json`
  offline and runs only ecosystem scanners whose manifests, lockfiles, or ledger entries are staged; `dependencies`
  validates staged `package.json`, `.config/dotnet-tools.json`, `Directory.Build.props`, `Directory.Packages.props`,
  `Cadence.AppHost.csproj`, `pnpm-workspace.yaml`, `.github/dependabot.yml`, and `PostgresTestImage.cs` / Compose / CI
  / AppHost `@sha256` digest parity via `GitIndexReader` whenever staged files touch dependency, container, or workflow
  inputs; `demo-manifest` validates materialized staged seed and fixture blobs only when staged files touch
  `packages/demo-fixtures`, `DevelopmentDemoData.cs`, `ExecutionDbSeeder.cs`, or `docker/cadence-realm.json`; `adrs`
  checks staged files for architectural changes while accepting ADRs already added on the branch; `imports` and
  `permission-matrix` check staged C# and baseline index blobs against cross-service isolation and RBAC grant ratchets;
  `architecture-tests` runs `tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj` when staged files touch
  backend C#/MSBuild, architecture baselines, or test files (skipping docs-only and non-test frontend asset commits);
  and `gxp-snapshot` and `baseline-ratchet` check the staged copies against `HEAD` (`baseline-ratchet` admits staged
  growth when `CADENCE_BASELINE_GROWTH="<path> +<count> - <reason>"` is set, requiring a matching
  `Baseline-Growth: <path> +<count> - <reason>` trailer on the commit). `merge-readiness`, `public-bundle`,
  `branch-freshness`, and `unit-tests` are skipped on commit so local commits stay fast and offline;
  `pnpm cadence check`, `make verify`, and CI run every gate in full.

There is no pre-push hook. Requirement tags and test results are checked in CI by the compliance job; run
`pnpm cadence gxp sync` before pushing test changes, and commit nothing it generates.

```bash
# Verify environment readiness and run all guardrails without committing
pnpm cadence doctor
pnpm cadence check

# Enable the hooks by hand if setup was skipped
git config core.hooksPath .githooks
```

Don't bypass the hook with `--no-verify`; fix the failing gate instead.

## CI failure runbook

CI runs in `.github/workflows/ci.yml`. `pnpm cadence ci` reproduces the whole workflow; each check can also be
reproduced on its own with the command in the last column.

| Failing job or step                                    | Usual cause                                                                                                                                                                 | Reproduce and fix locally                                                                                                                                                                                                                                                                                                                                                       |
| ------------------------------------------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Workflow Action Pinning & Actionlint Gate              | Action not pinned, persisted checkout creds, unscoped permissions, or actionlint YAML error                                                                                 | `pnpm cadence check workflow-security`, `pnpm cadence check yaml`, `actionlint`, or `pnpm cadence ci --job actionlint`                                                                                                                                                                                                                                                          |
| Lint and Static › Build frontend workspace             | Vite or Rollup build failure in `packages/ui`, `apps/web` or `apps/subject-portal`                                                                                          | `pnpm build`                                                                                                                                                                                                                                                                                                                                                                    |
| Lint and Static › Run frontend style and lint          | Prettier, ESLint, or `vue-tsc`/`tsc` type findings across `apps/web`, `packages/ui`, `packages/usdm-schemas`, `packages/demo-fixtures`, `apps/subject-portal` or `scripts/` | `pnpm format`, `pnpm lint` (`pnpm cadence check eslint`), and `pnpm -r typecheck`                                                                                                                                                                                                                                                                                               |
| Lint and Static › Validate web API clients             | Stale generated OpenAPI TypeScript types or workspace type error                                                                                                            | `pnpm --filter web run generate:api` and `pnpm cadence check api-clients`                                                                                                                                                                                                                                                                                                       |
| Lint and Static › Run Hadolint or ShellCheck           | Dockerfile or shell script findings                                                                                                                                         | `pnpm cadence check hadolint` (`find docker -type f -name "Dockerfile*" -exec hadolint --failure-threshold warning {} +`), `pnpm cadence check shellcheck` (`shellcheck -x <script>`)                                                                                                                                                                                           |
| Lint and Static › Run installer checksum tests         | SHA-256 verification regression in `setup_dotnet_env.sh` or `setup_dotnet_wizard.sh`                                                                                        | `bash scripts/test_installer_checksums.sh`                                                                                                                                                                                                                                                                                                                                      |
| .NET Quality › Run Cadence quality sentinels           | A quality gate (`dotnet-format`, `workflow-security`, `rulesets`, `openapi`, `adrs`, etc.) failed                                                                           | `pnpm cadence check <gate>` (for formatting: `dotnet format Cadence.sln`, for workflow security: `pnpm cadence check workflow-security`, for rulesets: `pnpm cadence check rulesets` and `pnpm cadence rulesets --dry-run`, for OpenAPI: `pnpm cadence sync-openapi-spec && pnpm cadence generate-api-docs`, for ADRs: `pnpm cadence scaffold adr --domain <domain> "<title>"`) |
| .NET Quality › Run architecture tests                  | A layer dependency rule was broken                                                                                                                                          | `dotnet test tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj`                                                                                                                                                                                                                                                                                                  |
| Native AOT Compilation › Publish the CLI as Native AOT | The CLI, or code it calls, raised a trim or AOT warning (IL2xxx/IL3xxx)                                                                                                     | `dotnet publish packages/cli/src/Cadence.Cli.csproj -c Release -r linux-x64`; fix the call, never add `NoWarn`                                                                                                                                                                                                                                                                  |
| Documentation Compilation                              | Broken Markdown link, VitePress/demo build error, or `public-bundle` violation in `dist/`                                                                                   | `pnpm --filter ui build && pnpm docs:build && pnpm docs:stage-demos && pnpm cadence check public-bundle` and `pnpm cadence check markdown`                                                                                                                                                                                                                                      |
| Container Build & Vulnerability Scan                   | Broken Dockerfile build, stopped Docker daemon, missing Trivy, or fixable `CRITICAL`/`HIGH` CVE                                                                             | `pnpm cadence ci --job container-security` (or `docker build -t cadence-gateway:latest -f docker/Dockerfile.dotnet --target runtime --build-arg APP_NAME=gateway .` and `trivy image --exit-code 1 --ignore-unfixed --pkg-types os,library --severity CRITICAL,HIGH cadence-gateway:latest`)                                                                                    |
| Security › Run dependency audit                        | A vulnerable NuGet or pnpm package, an un-restored `Cadence.sln`, or missing `pnpm-lock.yaml`                                                                               | Run `dotnet restore Cadence.sln` and `pnpm install --frozen-lockfile`, then `pnpm cadence check vulnerabilities`; upgrade in `Directory.Packages.props`, `package.json` or `pnpm-workspace.yaml`                                                                                                                                                                                |
| Frontend Unit Tests                                    | A workspace or VitePress navigation Vitest failure                                                                                                                          | `pnpm test` (`pnpm -r test && pnpm exec vitest run --config vitest.config.mjs`)                                                                                                                                                                                                                                                                                                 |
| .NET 11 C# xUnit Verification                          | A build warning, xUnit failure, missing TRX or skipped PostgreSQL test                                                                                                      | `dotnet build Cadence.sln`, `dotnet test Cadence.sln`, and `bash scripts/check-database-test-results.sh`                                                                                                                                                                                                                                                                        |
| Parallel E2E Accessibility › Playwright E2E Suites     | Documentation Portal, Subject Portal, or Web accessibility/workflow E2E failure                                                                                             | `pnpm docs:build && pnpm --filter subject-portal test:e2e:docs-portal`, `pnpm --filter subject-portal test:e2e`, `pnpm --filter web test:e2e`, and `DEMO_MODE=false pnpm --filter web test:e2e:workflows`                                                                                                                                                                       |
| Parallel E2E Accessibility › Browser-to-Database Test  | Browser observation correction failed against PostgreSQL 18                                                                                                                 | `CADENCE_TEST_POSTGRES=<conn> CADENCE_TEST_BROWSER=1 dotnet test tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj --filter FullyQualifiedName~BrowserCorrectionReachesTheDatabaseWithItsReason`                                                                                                                                                                   |
| GxP Compliance › Generate Compliance Reports           | An unknown requirement ID, a failing tagged test or a skipped database test                                                                                                 | `pnpm cadence gxp sync` (or `--results-dir TestResults/gxp`) with PostgreSQL; fix the tag or test                                                                                                                                                                                                                                                                               |
| GxP Compliance › Check GxP Snapshot Policy             | The branch changed the generated RTM, IQ/OQ/PQ report or `docs/SDLC/runs/`                                                                                                  | `git checkout origin/main -- docs/SDLC/Requirements_Traceability_Matrix.md docs/SDLC/IQ_OQ_PQ_Execution_Report.md docs/SDLC/runs`; never commit them on a feature branch                                                                                                                                                                                                        |
| CI Gate                                                | One of the upstream pull-request validation jobs failed, cancelled, or skipped                                                                                              | Reproduce the failing upstream job above, and run `pnpm cadence check rulesets` to verify `CI Gate` upstream job coverage and ruleset parity                                                                                                                                                                                                                                    |
| Check for Merge Conflicts                              | `git merge-tree --write-tree` failed between `origin/<base>` and `refs/pull/<number>/head`                                                                                  | `git fetch origin <base> && git merge origin/<base>` (or rebase onto the target `main` or `release/*` branch) and resolve                                                                                                                                                                                                                                                       |
