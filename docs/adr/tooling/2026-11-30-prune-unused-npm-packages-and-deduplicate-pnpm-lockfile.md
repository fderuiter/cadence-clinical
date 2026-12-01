# ADR-TOOLING-20261130-prune-unused-npm-packages-and-deduplicate-pnpm-lockfile: Prune Unused npm Packages and Deduplicate pnpm Lockfile

- **Status:** Accepted
- **Date:** 2026-11-30
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Following the transition to the Native AOT `packages/cli` orchestrator ([ADR-2379](../2026-08-16-parallel-ci-workflows-and-local-concurrent-execution.md)), the build-time VitePress `mermaidFencePlugin` renderer ([ADR-2383](../2026-08-17-interactive-mermaid-diagrams-and-zoom-pan-controls.md)), and centralized `pnpm` catalog dependency cohorts ([ADR-2527](../2026-11-21-enforce-dependency-alignment-with-msbuild-and-pnpm-catalogs.md)), the workspace manifests and lockfile retained obsolete declarations and duplicate transitive resolutions (PRD-SYS-001):

1. **Unused root declarations:** Root `package.json` still declared `concurrently`, `vitepress-plugin-mermaid`, and `@babel/parser`, plus separate `@typescript-eslint/eslint-plugin` and `@typescript-eslint/parser` entries alongside unified `typescript-eslint`.
2. **Residual `@babel/parser` references:** `scripts/check_duplicate_identifiers.js` maintained an optional `@babel/parser` branch in front of its `tokenizeJsModule` scanner even though root `package.json` and `apps/web/package.json` already declare `typescript`, while `packages/ui/tests/design_system_harmony.test.js` dynamically imported undeclared `@babel/parser` even though `packages/ui/package.json` declares `typescript`.
3. **Unused workspace member edges and redundant overrides:** `packages/ui/package.json` declared unused `pinia` (needed only as a Rollup external in `packages/ui/vite.config.js`), `apps/web/package.json` declared unused `eslint-plugin-vue` and `fake-indexeddb`, and `pnpm-workspace.yaml` carried duplicate `@typescript-eslint/*` catalog keys alongside redundant `js-yaml` and `undici` overrides whose upstream consumers already resolve `4.3.2` and `8.12.4`.
4. **Stale `pnpm-lock.yaml` patch splits:** `pnpm-lock.yaml` retained 8 stale patch splits across `@vue/shared`, `@vue/compiler-core`, `@vue/compiler-dom`, `@vue/compiler-sfc`, `@vue/compiler-ssr`, `@babel/types`, `source-map-js`, and `@types/estree` (held at `1.0.9` by `rollup@4.62.3` alongside `1.0.10`).

## 2. Decision Drivers & Constraints

- **Deterministic Supply-Chain Hygiene (PRD-SYS-001):** Workspace manifests and lockfiles must contain only active build, lint, test, and runtime dependencies without orphaned transitive subtrees or split patch versions.
- **Single Cohort Source of Truth ([ADR-2527](../2026-11-21-enforce-dependency-alignment-with-msbuild-and-pnpm-catalogs.md)):** Root `eslint.config.mjs` imports unified `typescript-eslint`, so catalog and root `devDependencies` should govern `typescript-eslint` once while `.github/dependabot.yml` keeps lockstep group patterns.
- **Zero Undeclared Test Imports:** Package test suites must parse TypeScript and JSX sources through declared workspace dependencies (`typescript` `ts.createSourceFile`) rather than hoisted transitive packages.
- **Zero Runtime Bundle Impact:** Pruning unused `devDependencies` and deduplicating `pnpm-lock.yaml` must leave production bundles, demo bundles, Rollup externals, `apps/subject-portal` `fake-indexeddb` tests, and VitePress Mermaid rendering unchanged.

## 3. Options Considered

### Option 1: Prune Unused Manifest Edges, Migrate AST Callers to `typescript` with Escape-Decoding Fallback, and Deduplicate `pnpm-lock.yaml` (Selected)

- **Overview:** Remove `concurrently`, `vitepress-plugin-mermaid`, `@babel/parser`, `@typescript-eslint/eslint-plugin`, and `@typescript-eslint/parser` from root `package.json`; remove `@typescript-eslint/*` catalog keys and redundant `js-yaml` / `undici` overrides from `pnpm-workspace.yaml`; remove unused `pinia` from `packages/ui/package.json` and unused `eslint-plugin-vue` / `fake-indexeddb` from `apps/web/package.json`; migrate `scripts/check_duplicate_identifiers.js` to `typescript` `ts.createSourceFile` with ECMAScript string-escape decoding in its `tokenizeJsModule` fallback; migrate native dialog AST scanning in `packages/ui/tests/design_system_harmony.test.js` to `ts.createSourceFile` (`ts.ScriptKind.TSX`); add `"rollup>@types/estree": "^1.0.10"` so `pnpm dedupe` collapses `@types/estree` to `1.0.10` and `cross-spawn: ">=7.1.0"` to satisfy `pnpm audit`; and update `ContainerImagePinTests.cs`.
- **Pros:**
  - Drops 5 unused root declarations, 3 unused member edges, 2 duplicate catalog entries, 2 redundant overrides, and 12 exclusive transitive packages while collapsing all 8 stale patch splits in `pnpm-lock.yaml`.
  - Eliminates undeclared `@babel/parser` usage in `packages/ui` tests in favor of declared `typescript` compiler AST APIs with accurate line mapping and local binding tracking.
  - Preserves all runtime clinical bundles, VitePress Mermaid diagrams, and Dependabot lockstep grouping for PRD-SYS-001.
- **Cons:**
  - Requires a targeted `"rollup>@types/estree": "^1.0.10"` override until upstream `rollup` widens its exact `1.0.9` dependency pin.

### Option 2: Run `pnpm dedupe` Only Without Pruning Manifests or Migrating `@babel/parser` Callers

- **Overview:** Keep existing `package.json` and `pnpm-workspace.yaml` declarations intact and run `pnpm dedupe` on the current dependency graph.
- **Pros:**
  - Avoids editing helper scripts or test assertions.
- **Cons:**
  - Retains unused `concurrently`, `vitepress-plugin-mermaid`, and `@babel/parser` subtrees, leaves undeclared `@babel/parser` coupling in `packages/ui` tests, keeps duplicate `@typescript-eslint/*` catalog keys, and fails to collapse `@vue/shared@3.5.40` (pulled by `vitepress-plugin-mermaid`) or `rollup`'s `@types/estree@1.0.9` split.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Removing unused declarations at their manifest source, standardizing AST checks on the declared `typescript` compiler API (with matching JavaScript escape decoding in the zero-dependency fallback scanner), and deduplicating `pnpm-lock.yaml` eliminates orphaned packages and stale patch splits cleanly while satisfying PRD-SYS-001.

## 5. Consequences & Trade-offs

- **Positive Impact:** Smaller, deterministic `pnpm-lock.yaml` graph with a single resolved version per shared `@vue/*`, `source-map-js`, and `@types/estree` package, aligned `pnpm-workspace.yaml` catalog keys, and syntax-aware eCRF duplicate-field scanning including escaped string literals.
- **Negative Impact / Technical Debt:** `"rollup>@types/estree": "^1.0.10"` and `cross-spawn: ">=7.1.0"` remain in `pnpm-workspace.yaml` `overrides:` while `rollup@4.62.3` specifies exact `1.0.9` and transitive CLI dependencies specify `<7.1.0`.
- **Mitigation Strategy:** Verified continuously by `ContainerImagePinTests`, `DependencyValidatorService` (`pnpm cadence check dependencies`), `design_system_harmony.test.js`, `pnpm lint`, and `pnpm -r typecheck`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `package.json`, `pnpm-workspace.yaml`, `pnpm-lock.yaml`, `apps/web/package.json`, `apps/web/tests/check_duplicate_identifiers.spec.ts`, `packages/ui/package.json`, `packages/ui/README.md`, `packages/ui/tests/design_system_harmony.test.js`, `scripts/check_duplicate_identifiers.js`, `tests/Cadence.UnitTests/Packages/PreCommitGuardrailsTests.cs`, and `tests/Cadence.UnitTests/Testing/ContainerImagePinTests.cs`.
- **Verification Plan:** Run `node scripts/check_duplicate_identifiers.js`, `pnpm install --frozen-lockfile`, `pnpm build`, `pnpm docs:build`, `pnpm -r typecheck`, `pnpm lint`, `pnpm test`, `dotnet test tests/Cadence.UnitTests/Cadence.UnitTests.csproj --filter FullyQualifiedName~ContainerImagePinTests`, `pnpm cadence check dependencies`, and `pnpm cadence check adrs`.
