# ADR-TOOLING-20261201-prune-unused-npm-packages-and-deduplicate-pnpm-lockfile: Prune Unused npm Packages and Deduplicate pnpm Lockfile

- **Status:** Accepted
- **Date:** 2026-12-01
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Amends:** [ADR-2527](../2026-11-21-enforce-dependency-alignment-with-msbuild-and-pnpm-catalogs.md), [ADR-TOOLING-20261130-extend-dependency-reachability-lockfile-and-bundle-sentinels](2026-11-30-extend-dependency-reachability-lockfile-and-bundle-sentinels.md)
- **Requirements:** PRD-SYS-001 (Deterministic supply-chain hygiene, Native AOT quality gates, and client bundle minimization)

---

## 1. Context & Problem Statement

Following `ADR-2527` and `ADR-TOOLING-20261130-extend-dependency-reachability-lockfile-and-bundle-sentinels`, workspace `package.json` manifests, `pnpm-workspace.yaml`, and `pnpm-lock.yaml` still retained residual declarations, redundant overrides, and unaligned AST tooling:

1. **Residual `@babel/parser` dependency and undeclared test import:** Root `package.json` declared `@babel/parser` solely for `scripts/check_duplicate_identifiers.js` (which already includes the zero-dependency `tokenizeJsModule` lexical scanner) and `packages/ui/tests/design_system_harmony.test.js` (which dynamically imported undeclared `@babel/parser` even though `packages/ui/package.json` already declares `typescript`).
2. **Duplicate TypeScript ESLint catalog and root manifest entries:** Root `package.json` and `pnpm-workspace.yaml` (`catalog:`) declared `@typescript-eslint/eslint-plugin` and `@typescript-eslint/parser` alongside unified `typescript-eslint`, even though `eslint.config.mjs` imports only `typescript-eslint` (`tseslint.parser` and `tseslint.plugin`).
3. **Unused member `devDependencies` edges:** `packages/ui/package.json` declared `pinia` in `devDependencies` with zero imports in `packages/ui` (while Rollup externalization in `packages/ui/vite.config.js` requires only the string identifier), and `apps/web/package.json` declared `eslint-plugin-vue` and `fake-indexeddb` in `devDependencies` with zero local imports.
4. **Redundant overrides and `rollup>@types/estree` version split:** `pnpm-workspace.yaml` carried obsolete `js-yaml` (`^4.1.0`) and `undici` (`>=8.11.2`) overrides already superseded by upstream consumer floors (`js-yaml@4.3.2` and `undici@8.12.4`), while `rollup@4.62.3` pinned exact `@types/estree@1.0.9` alongside `@types/estree@1.0.10`.

## 2. Decision Drivers & Constraints

- **Single source of version truth (`PRD-SYS-001`):** Each tool cohort in `pnpm-workspace.yaml` (`catalog:`) should declare only packages directly consumed by workspace manifests, while preserving `.github/dependabot.yml` lockstep group patterns.
- **Zero undeclared package imports in workspace tests:** `packages/ui/tests/design_system_harmony.test.js` must parse `.js`, `.ts`, and `.vue` `<script>` blocks using `typescript` (`ts.createSourceFile` with `ts.ScriptKind.TSX`), which `packages/ui/package.json` explicitly declares.
- **Fail-closed dependency validation and shrink-only lockfile baseline:** Removing unused packages and collapsing `@types/estree` must tighten `DependencyValidatorService` and prune `baselines/dependencies/pnpm-multi-version-families.baseline.txt` without affecting runtime bundles, `packages/ui/vite.config.js` Rollup externals, `apps/subject-portal` IndexedDB tests, or VitePress Mermaid rendering.

## 3. Options Considered

### Option 1: Prune Residual Declarations, Standardize on `tokenizeJsModule` and `ts.createSourceFile`, and Deduplicate `pnpm-lock.yaml` (Selected)

- **Overview:**
  - Remove `@babel/parser`, `@typescript-eslint/eslint-plugin`, and `@typescript-eslint/parser` from root `package.json`; remove `@typescript-eslint/eslint-plugin` and `@typescript-eslint/parser` from `pnpm-workspace.yaml` `catalog:`; remove unused `pinia` from `packages/ui/package.json` (and `packages/ui/README.md`); and remove unused `eslint-plugin-vue` and `fake-indexeddb` from `apps/web/package.json`.
  - Simplify `scripts/check_duplicate_identifiers.js` to run `tokenizeJsModule` directly without `require("@babel/parser")`, and migrate the native dialog AST check in `packages/ui/tests/design_system_harmony.test.js` from `@babel/parser` to `ts.createSourceFile` (`ts.ScriptKind.TSX`) with local function, variable, destructuring, and import binding tracking plus `getLineAndCharacterOfPosition` line reporting.
  - Remove redundant `js-yaml` and `undici` overrides from `pnpm-workspace.yaml`, add `"rollup>@types/estree": "^1.0.10"` to collapse `@types/estree` to `1.0.10`, remove the legacy `@typescript-eslint/*` implicit-usage exemption in `DependencyValidatorService.NpmUsage.cs`, run `pnpm install` and `pnpm dedupe`, and ratchet `baselines/dependencies/pnpm-multi-version-families.baseline.txt` downward.
- **Pros:**
  - Eliminates undeclared test imports, redundant root/member dependency edges, obsolete workspace overrides, and the `@types/estree` version split.
  - Preserves Rollup `external` isolation in `packages/ui/vite.config.js`, `fake-indexeddb` offline queue tests in `apps/subject-portal`, unified `typescript-eslint` flat config linting, and Dependabot lockstep grouping.
- **Cons:**
  - Custom AST walkers in `packages/ui/tests/` use the TypeScript Compiler API syntax tree instead of ESTree/Babel node shapes.

### Option 2: Retain `@babel/parser` and Declare It Across Member Manifests

- **Overview:** Keep `@babel/parser` in root `package.json`, add `"@babel/parser"` to `pnpm-workspace.yaml` `catalog:` and `packages/ui/package.json`, and leave member `devDependencies` untouched.
- **Pros:**
  - Avoids rewriting the native dialog AST walker in `design_system_harmony.test.js`.
- **Cons:**
  - Expands workspace dependencies for a parser duplicated by `typescript` and `tokenizeJsModule`, and retains dead member manifest edges and lockfile splits.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Standardizing `scripts/check_duplicate_identifiers.js` on `tokenizeJsModule` and `design_system_harmony.test.js` on `typescript` (`ts.createSourceFile`) removes the last direct `@babel/parser` consumer while pruning unused workspace edges, tightening `DependencyValidatorService`, and shrinking `pnpm-lock.yaml`.

## 5. Consequences & Trade-offs

- **Positive Impact:**
  - Root `package.json`, `packages/ui/package.json`, `apps/web/package.json`, and `pnpm-workspace.yaml` declare only actively consumed packages and overrides.
  - `DependencyValidatorService` now rejects unimported `@typescript-eslint/eslint-plugin` and `@typescript-eslint/parser` declarations rather than exempting them implicitly.
  - `pnpm-lock.yaml` and `baselines/dependencies/pnpm-multi-version-families.baseline.txt` drop resolved multi-version splits.
- **Negative Impact / Technical Debt:**
  - Scoped `"rollup>@types/estree": "^1.0.10"` should be reviewed and removed once upstream `rollup` updates its `@types/estree` range to `^1.0.10`.
- **Mitigation Strategy:**
  - `ContainerImagePinTests`, `design_system_harmony.test.js`, `PreCommitGuardrailsTests`, and `cadence check dependencies` continuously verify catalog keys, native dialog AST enforcement, duplicate eCRF identifier scanning, and lockfile multi-version baselines.

## 6. Implementation & Verification

- **Affected Repositories / Services:**
  - `package.json`, `pnpm-workspace.yaml`, `pnpm-lock.yaml`, `baselines/dependencies/pnpm-multi-version-families.baseline.txt`
  - `packages/ui/package.json`, `packages/ui/README.md`, `packages/ui/tests/design_system_harmony.test.js`
  - `apps/web/package.json`, `scripts/check_duplicate_identifiers.js`
  - `packages/tooling_core/src/Services/DependencyValidatorService.NpmUsage.cs`, `tests/Cadence.UnitTests/Testing/ContainerImagePinTests.cs`
  - `docs/adr/tooling/index.md`, `docs/DOC_INDEX.md`, `docs/adr/DOC_INDEX.md`, `docs/adr/tooling/DOC_INDEX.md`
- **Verification Plan:**
  - Run `node scripts/check_duplicate_identifiers.js`, `pnpm --filter ui test`, `pnpm lint`, `pnpm typecheck`, `pnpm build`, and `pnpm test`.
  - Run `dotnet build Cadence.sln`, `ContainerImagePinTests`, `Cadence.UnitTests`, `Cadence.ArchitectureTests`, `pnpm cadence check adrs`, and `pnpm cadence check dependencies`.
