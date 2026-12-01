# ADR-TOOLING-20261130-extend-static-dependency-usage-lockfile-ratchet-and-bundle-budget-sentinels: Extend Static Dependency Usage, Lockfile Ratchet, and Bundle Budget Sentinels

- **Status:** Accepted
- **Date:** 2026-11-30
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Central package management (`Directory.Packages.props`, `Directory.Build.targets`) and `pnpm` workspace catalogs (`pnpm-workspace.yaml`) enforced version syntax and cohort lockstep ([ADR-2527](../2026-11-21-enforce-dependency-alignment-with-msbuild-and-pnpm-catalogs.md)), while internal UI exports enforced comment-safe reachability ([ADR-2677](../2026-11-24-retire-dead-ui-exports-and-enforce-consumer-guard.md)) and Lucide icon splits ([ADR-2679](../2026-11-25-centralize-lucide-icons-and-cli-emoji-gate.md)). However, static gates still left four blind spots impacting GxP reproducibility and client transfer budgets (PRD-SYS-001):

1. **Zero-consumer NuGet pins and unused `.csproj` references:** `Directory.Packages.props` retained dead `OpenTelemetry.Exporter.Prometheus.AspNetCore` (masked by a hardcoded validator exemption) and `nClam` pins, while 23 `.csproj` files carried 57 unreferenced `<PackageReference>` items (including `Microsoft.AspNetCore.OpenApi` on non-endpoint hosts).
2. **Unused npm devDependencies and `pnpm-lock.yaml` peer splits:** Root `package.json` retained unused `concurrently`, and `apps/subject-portal/package.json` omitted `"typescript": "catalog:"`, causing `pnpm-lock.yaml` to resolve `typescript@7.0.2` peer snapshots alongside catalog `typescript@6.0.3` and leaving multi-version package families unratcheted.
3. **Eager `routeIcons.js` chain in `apps/subject-portal` and demo route leakage in `apps/web`:** `packages/ui/src/icons/renderClinicalIconSvg.js` imported `clinicalIcons.js` (`shellIcons` + `routeIcons`), pulling `routeIcons.js` into `apps/subject-portal` cold boot via `tasks.js` and `clinical-fields.js`, while `apps/web/src/router/availability.js` retained `DEMO_AVAILABLE_SCREENS` set literals in non-demo live builds.
4. **Incomplete Vitest and post-build `dist/` bundle budgets:** `apps/web/tests/cold_boot_bundle.spec.ts` budgeted only `index.html` and three route closures without per-chunk or `node_modules` caps across lazy chunks, `apps/subject-portal` lacked an in-memory cold-boot budget test, and `PublicBundleValidatorService` enforced byte caps only under `docs/.vitepress/dist/` rather than standalone `apps/web/dist` and `apps/subject-portal/dist`.

## 2. Decision Drivers & Constraints

- **Offline Native AOT execution (`< 5s`):** `packages/tooling_core` and `packages/cli` must remain 100% Native AOT clean with zero reflection warnings, keeping partial service slice files at or below 500 non-empty lines (`PackageFileSizeSentinelTests`) and running against both working-tree and staged `--pre-commit` Git index blobs.
- **Preserved transitive cohort overrides:** `Directory.Packages.props` must preserve all five `CentralPackageTransitivePinningEnabled=true` cohort overrides (`Microsoft.Extensions.Options`, `Microsoft.Extensions.Options.ConfigurationExtensions`, `Microsoft.IdentityModel.Protocols.OpenIdConnect`, `SSH.NET`, and `Microsoft.Extensions.AI.Abstractions`) while verifying each retains at least one active parent `<PackageReference>` consumer.
- **Comment-safe symbol scanning and MSBuild classification:** C#, JS/TS, Vue, CSS, and HTML comments must be stripped before matching package consumers, while MSBuild analyzers/test runners (`Microsoft.CodeAnalysis.*`, `SonarAnalyzer.CSharp`, `Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`, `coverlet.collector`, `Aspire.Hosting.AppHost`) and OpenAPI/Minimal API endpoint hosts remain explicitly classified.
- **Shrink-only baseline governance:** Pre-existing `pnpm-lock.yaml` multi-version transitive families must be governed by `BaselineRatchetService` (`baselines/dependencies/pnpm-lock-multi-version.baseline.txt`).

## 3. Options Considered

### Option 1: Native AOT Static Manifest/Lockfile Sentinels + In-Memory Vitest & Standalone `public-bundle` Caps (Selected)

- **Overview:** Extend `DependencyValidatorService` across vertical partial slices (`DotNetUsage`, `NpmUsage`, `PnpmLock`, `CommentStripping`) to enforce NuGet pin reachability, comment-safe `.csproj` and `package.json` consumer checks, and `pnpm-lock.yaml` peer-split + multi-version ratchets; decouple `renderClinicalIconSvg.js` to accept explicit Lucide icon components; gate `DEMO_AVAILABLE_SCREENS` behind `!IS_PRODUCTION_LIVE_BUILD`; and enforce comprehensive chunk, route-closure, `node_modules`, and standalone `dist/` byte budgets in Vitest and `PublicBundleValidatorService`.
- **Pros:**
  - Runs deterministically offline in milliseconds inside `cadence check dependencies` (including `--pre-commit` staged index blobs) with zero external process dependencies.
  - Eliminates dead NuGet/npm dependencies, `typescript@7.0.2` lockfile splits, and `apps/subject-portal` cold-boot `routeIcons.js` bloat in one cohesive guardrail layer.
  - Enforces fail-closed budgets across every `apps/web` chunk/view, `apps/subject-portal` cold boot, and standalone `apps/web/dist` and `apps/subject-portal/dist` builds.
- **Cons:**
  - Requires maintaining explicit token mappings for NuGet/npm packages whose runtime namespace or CLI binary differs from the package ID.

### Option 2: Subprocess Invocations of Third-Party Linters (`depcheck`, `dotnet-outdated`) and CI-Only Size Scripts

- **Overview:** Shell out to Node `depcheck` and `.NET` build graph tools during CI while leaving `cadence check --pre-commit` unchanged.
- **Pros:**
  - Avoids writing custom C#/JS comment-stripping and `pnpm-lock.yaml` parsers in `Cadence.ToolingCore`.
- **Cons:**
  - Violates the `< 5s` offline pre-commit budget, adds third-party npm supply-chain surface, and misses staged Git index blobs and `CentralPackageTransitivePinningEnabled` parent-consumer invariants.

## 4. Decision Outcome

- **Chosen Option:** Option 1.
- **Justification:** Native AOT sentinels inside `DependencyValidatorService` and `PublicBundleValidatorService` paired with in-memory Vite/Rollup closure assertions in Vitest enforce zero dead dependencies, zero catalog peer splits, and strict per-chunk/cold-boot transfer budgets both locally (`--pre-commit`) and in CI without external tooling overhead.

## 5. Consequences & Trade-offs

- **Positive Impact:**
  - Removed 2 dead central NuGet pins (`OpenTelemetry.Exporter.Prometheus.AspNetCore`, `nClam`), 57 unused `.csproj` `<PackageReference>` items, unused `concurrently` from root `package.json`, and all `typescript@7.0.2` peer splits in `pnpm-lock.yaml` (ratcheting remaining multi-version lockfile families down to 22 entries alongside the VitePress v2 upgrade in [ADR-TOOLING-20261130-compile-portal-svgs-internally-and-upgrade-vitepress-to-v2](2026-11-30-compile-portal-svgs-internally-and-upgrade-vitepress-to-v2.md)).
  - Decoupled `renderClinicalIconSvg` from `clinicalIcons.js`, dropping `routeIcons.js` from `apps/subject-portal` cold boot (`<= 465 KiB` raw / `<= 150 KiB` gzip JS, `<= 12 KiB` `lucide-vue-next`).
  - Budgeted all `apps/web` chunks, all 13 live views, 11 lazy Clinical Canvas sections, `node_modules` payloads, and standalone `apps/web/dist` (`360 KiB` raw / `120 KiB` gzip) and `apps/subject-portal/dist` (`620 KiB` raw / `180 KiB` gzip) cold-boot transfers.
- **Negative Impact / Technical Debt:**
  - Adding a NuGet package whose root C# namespace differs from its NuGet package ID may require registering its symbol token in `KnownNugetSymbolTokens`, and adding a new live `apps/web/src/views/*.vue` view requires declaring an explicit closure budget in `LIVE_VIEW_CLOSURE_BUDGETS`.
- **Mitigation Strategy:**
  - Violation messages print exact remediation instructions (including `Baseline-Growth:` trailer syntax for `baselines/dependencies/pnpm-lock-multi-version.baseline.txt` and `CADENCE_UPDATE_BASELINE=1` for shrinking resolved entries).

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `Directory.Packages.props`, `package.json`, `apps/subject-portal/package.json`, `pnpm-lock.yaml`, `baselines/dependencies/pnpm-lock-multi-version.baseline.txt`, and 23 `.csproj` manifests.
  - `packages/tooling_core/src/Services/DependencyValidatorService*.cs`, `PublicBundleValidatorService*.cs`, and `packages/cli/src/Services/QualityGates.cs`.
  - `packages/ui/src/icons/renderClinicalIconSvg.js`, `packages/ui/src/icons/clinicalIcons.js`, `apps/subject-portal/src/features/tasks.js`, `apps/subject-portal/src/widgets/clinical-fields.js`, and `apps/web/src/router/availability.js`.
  - `apps/web/tests/cold_boot_bundle.spec.ts`, `apps/subject-portal/tests/cold_boot_bundle.spec.js`, and `apps/subject-portal/tests/prod_bundle_stripping.test.js`.
- **Verification Plan:**
  - `tests/Cadence.UnitTests/Testing/DependencyUsageAndLockfileSentinelTests.cs` and `tests/Cadence.UnitTests/Packages/PublicBundleValidatorServiceTests.cs`.
  - `pnpm cadence check dependencies`, `pnpm cadence check public-bundle`, `pnpm test`, `dotnet build Cadence.sln`, and `tests/Cadence.ArchitectureTests` (`PackageFileSizeSentinelTests`).
