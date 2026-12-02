# ADR-TOOLING-20261130-extend-dependency-reachability-lockfile-and-bundle-sentinels: Extend Dependency Reachability Lockfile and Bundle Sentinels

- **ID:** ADR-TOOLING-20261130-extend-dependency-reachability-lockfile-and-bundle-sentinels
- **Date:** 2026-11-30
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** tooling
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-2527, ADR-2537, ADR-2679, ADR-2692
- **Related-ADRs:** None
- **Enforced-By:** tests/Cadence.UnitTests/Testing/ContainerImagePinTests.cs, tests/Cadence.UnitTests/Packages/PublicBundleValidatorServiceTests.cs, apps/web/tests/cold_boot_bundle.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001 (Deterministic supply-chain hygiene, Native AOT quality gates, and client bundle minimization)

---

## 1. Context & Problem Statement

Under `ADR-2527`, `ADR-2537`, `ADR-2680`, and `ADR-2692`, Cadence enforces MSBuild and `pnpm` cohort alignment, centralized Lucide iconography, and build-time stripping of unbacked demo views. Four static governance gaps remained across NuGet, `pnpm`, and Vite bundle verification:

1. **Unverified NuGet pin reachability and unused `<PackageReference>` items:** `DependencyValidatorService` checked version cohorts in `Directory.Packages.props` without verifying that every `<PackageVersion>` pin backed an active `<PackageReference>` or transitive override parent, leaving dead central pins (`OpenTelemetry.Exporter.Prometheus.AspNetCore` with a cohort exemption and `nClam`) and 57 unused `<PackageReference>` declarations across 30 `.csproj` files (such as scaffolded `FluentValidation.DependencyInjectionExtensions` and `Microsoft.AspNetCore.OpenApi` on health-probe-only worker hosts).
2. **Unverified `package.json` consumption and `pnpm-lock.yaml` peer splits:** Root `package.json` retained unreferenced `concurrently` and `vitepress-plugin-mermaid` entries, `apps/subject-portal/package.json` omitted `"typescript": "catalog:"` so `pnpm-lock.yaml` resolved a duplicate `typescript@7.0.2` peer snapshot alongside `typescript@6.0.3`, and multi-version package families in `pnpm-lock.yaml` had no shrink-only ratchet baseline.
3. **Eager Lucide icon coupling and residual non-demo route imports:** `packages/ui/src/icons/renderClinicalIconSvg.js` imported `resolveClinicalIcon` from `clinicalIcons.js` (which re-exports `ROUTE_CLINICAL_ICONS` from `routeIcons.js`), pulling 28.3 KiB of `lucide-vue-next` route icons into `apps/subject-portal` cold boot even though `tasks.js` and `clinical-fields.js` render only three icons (`AlertTriangle`, `CheckCircle2`, `MessageSquare`). Meanwhile, `apps/web/src/router/availability.js` retained `DEMO_AVAILABLE_SCREENS` in non-demo builds and `CtmsDemoWorkspace.vue` / pre-release route dynamic imports remained reachable in Rollup's graph, leaving 25 virtual `_virtual_demo-view-prod-stub_*.js` chunks in non-demo `apps/web` builds.
4. **Partial Vitest and CLI bundle budget coverage:** `apps/web/tests/cold_boot_bundle.spec.ts` checked cold-boot totals and three banned vendors without per-chunk caps, full 13-route / 22-overlay closure budgets, or `node_modules` byte limits; `apps/subject-portal` had no in-memory cold-boot byte budget spec; and `PublicBundleValidatorService` enforced cold-boot byte caps only on staged `docs/.vitepress/dist/demo` and `docs/.vitepress/dist/subject-portal`, leaving standalone `apps/web/dist` and `apps/subject-portal/dist` unchecked.

## 2. Decision Drivers & Constraints

- **Sub-5-second Native AOT `--pre-commit` execution (`PRD-SYS-001`):** All new dependency, lockfile, and bundle checks in `packages/tooling_core` must run without reflection, external process spawning (`dotnet list package` or `pnpm why`), or `IL2xxx`/`IL3xxx` trim warnings, and must inspect staged Git index blobs via `GitIndexReader`.
- **Comment- and literal-safe usage verification:** C# and JS/TS/Vue package usage scanners must strip comments and prose string literals before matching namespaces, API tokens, or ESM/CJS specifiers so commented-out imports or prose words (such as `"concurrently"`) never mask dead dependencies.
- **Shrink-only multi-version lockfile governance:** Existing legitimate transitive multi-version families in `pnpm-lock.yaml` must be tracked via `BaselineRatchetService` (`baselines/dependencies/pnpm-multi-version-families.baseline.txt`) so new version splits require an explicit `Baseline-Growth:` commit trailer and resolved splits must be removed immediately.
- **Zero-regression cold-boot and route closure budgets:** Production and demo builds across `apps/web` and `apps/subject-portal` must enforce deterministic raw, gzip, CSS, per-chunk, route/overlay closure, and `node_modules` byte ceilings in both Vitest and `cadence check public-bundle`.

## 3. Options Considered

### Option 1: Static Native AOT Reachability & Lockfile Sentinels, Decoupled Icon Map Injection, and Full Closure Bundle Caps (Selected)

- **Overview:**
  - Extend `DependencyValidatorService` (`DependencyValidatorService.DotNetPackages.cs`, `DependencyValidatorService.PackageUsage.cs`, `DependencyValidatorService.NpmUsage.cs`, `DependencyValidatorService.Lockfile.cs`, `DependencyValidatorService.SourceStripping.cs`) to verify `Directory.Packages.props` pin reachability and preserved transitive parent consumers, forbid inline `<PackageVersion>` elements or `Version`/`VersionOverride` attributes inside `.csproj` and `Directory.Build.props` manifests, reject unused `<PackageReference>` items across comment- and string-stripped project C# sources (with explicit analyzer, test-runner, and Minimal API/OpenAPI rules), reject unused npm dependencies across comment-stripped workspace sources/configs/scripts, block unoverridden `pnpm-lock.yaml` catalog peer drift, and enforce shrink-only parity with `baselines/dependencies/pnpm-multi-version-families.baseline.txt` (wired into `QualityGates.cs` pre-commit trigger paths).
  - Prune `OpenTelemetry.Exporter.Prometheus.AspNetCore` (and its cohort exemption) plus `nClam` from `Directory.Packages.props`, remove all 57 unused `<PackageReference>` entries across 30 `.csproj` files, remove `concurrently` and `vitepress-plugin-mermaid` from root `package.json`, add `"typescript": "catalog:"` to `apps/subject-portal/package.json`, and refresh `pnpm-lock.yaml` (eliminating `typescript@7.0.2` and shrinking ratcheted multi-version package families to 22).
  - Decouple `packages/ui/src/icons/renderClinicalIconSvg.js` from `clinicalIcons.js` via direct Lucide icon component / `options.icons` injection (preserving route-icon registration when `clinicalIcons.js` is imported) so `apps/subject-portal` passes only its 3 referenced icons (`AlertTriangle`, `CheckCircle2`, `MessageSquare`) and excludes `routeIcons.js` from cold boot; gate `DEMO_AVAILABLE_SCREENS` and `CtmsDemoWorkspace.vue` behind demo build flags and rewrite stubbed route dynamic imports in `scripts/vite-strip-demo-fixtures.mjs`.
  - Extend `apps/web/tests/cold_boot_bundle.spec.ts`, add `apps/subject-portal/tests/cold_boot_bundle.spec.js`, and enforce standalone `apps/web/dist` and `apps/subject-portal/dist` cold-boot raw/gzip caps in `PublicBundleValidatorService`.
- **Pros:**
  - Runs in under 1 second in Native AOT `--pre-commit` mode with full `GitIndexReader` staged-blob support.
  - Eliminates 2 dead NuGet pins, 57 dead `.csproj` `<PackageReference>` items, 2 dead npm packages, `typescript@7.0.2` peer drift, 5 multi-version lockfile families, 25 virtual demo-stub chunks in `apps/web`, and ~18.9 KiB of `lucide-vue-next` icons from `apps/subject-portal` cold boot.
  - Covers 100% of `apps/web` chunks, all 13 live routes, all 22 lazy `StudyCanvasView` overlays, `apps/subject-portal` cold boot, and standalone `dist/` outputs.
- **Cons:**
  - Adding a NuGet package whose root C# namespace differs from its NuGet package ID requires registering its consumed type/extension identifiers in `DependencyValidatorService.PackageUsage.cs`.

### Option 2: Shell Out to `dotnet list package`, `depcheck`, and Post-Build Playwright Network Traces

- **Overview:** Invoke external CLI processes (`dotnet list package --include-transitive`, `npx depcheck`) during `cadence check dependencies` and measure bundle sizes only in end-to-end Playwright runs.
- **Pros:**
  - Reuses third-party CLI metadata resolvers.
- **Cons:**
  - Violates the `< 5s` pre-commit budget, cannot validate staged Git index blobs independently of the working tree, introduces Node/MSBuild subprocess nondeterminism, and misses lazy route/overlay chunk regressions not visited by a specific E2E test.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Implementing zero-reflection XML, C#/JS/Vue lexical stripping, YAML lockfile state-machine parsing, and static ESM closure walks directly in `Cadence.ToolingCore` + in-memory Rollup Vitest suites provides deterministic fail-closed enforcement in both `--pre-commit` and CI while cutting real dependency and cold-boot weight.

## 5. Consequences & Trade-offs

- **Positive Impact:**
  - `Directory.Packages.props`, all 53 `.csproj` files, all 6 workspace `package.json` manifests, and `pnpm-lock.yaml` are continuously verified against dead pins, unused references, catalog peer drift, and unratcheted multi-version splits.
  - `apps/subject-portal` cold-boot JS drops to `440.04 KiB` raw (`139.49 KiB` gzip) with `routeIcons.js` completely absent and `lucide-vue-next` cold-boot bytes reduced from `28.3 KiB` to `9.40 KiB`.
  - Non-demo `apps/web` builds drop from 184 chunks to 159 chunks with zero `_virtual_demo-view-prod-stub_*.js` artifacts.
- **Negative Impact / Technical Debt:**
  - Promoting a pre-release screen to `AVAILABLE_SCREENS` or introducing a new transitive multi-version npm family requires updating the route closure budget table or recording a `Baseline-Growth:` justification trailer.
- **Mitigation Strategy:**
  - Actionable violation diagnostics name the exact manifest, package, lockfile snapshot, chunk, or route budget and remediations are verified by synthetic fail-closed xUnit and Vitest suites.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `Directory.Packages.props`, 30 `.csproj` manifests across `apps/`, `packages/`, and `tests/`, `package.json`, `apps/subject-portal/package.json`, `pnpm-lock.yaml`, `baselines/dependencies/pnpm-multi-version-families.baseline.txt`
  - `packages/tooling_core/src/Services/DependencyValidatorService*.cs`, `packages/tooling_core/src/Services/PublicBundleValidatorService*.cs`, `packages/cli/src/Services/QualityGates.cs`
  - `packages/ui/src/icons/`, `packages/ui/src/builders.js`, `packages/ui/index.d.ts`, `apps/subject-portal/src/features/tasks.js`, `apps/subject-portal/src/widgets/clinical-fields.js`
  - `apps/web/src/router/availability.js`, `scripts/vite-strip-demo-fixtures.mjs`
  - `apps/web/tests/cold_boot_bundle.spec.ts`, `apps/subject-portal/tests/cold_boot_bundle.spec.js`, `apps/subject-portal/tests/prod_bundle_stripping.test.js`, `tests/Cadence.UnitTests/`
- **Verification Plan:**
  - Build `Cadence.sln` with `-warnaserror` and publish `Cadence.Cli` with Native AOT (`linux-x64`) confirming zero `IL2xxx`/`IL3xxx` warnings and `< 5s` `cadence check dependencies --pre-commit` runtime.
  - Execute `ContainerImagePinTests`, `PublicBundleValidatorServiceTests`, `Cadence.UnitTests`, `Cadence.ArchitectureTests`, `apps/web/tests/cold_boot_bundle.spec.ts`, `apps/subject-portal/tests/cold_boot_bundle.spec.js`, `pnpm typecheck`, `pnpm lint`, `pnpm test`, and `cadence check public-bundle`.
