# ADR-FRONTEND-20261216-router-autodiscovery-and-ui-domain-subpath-exports: Convention-Based Frontend Router Autodiscovery and packages/ui Domain Subpath Exports

- **ID:** ADR-FRONTEND-20261216-router-autodiscovery-and-ui-domain-subpath-exports
- **Date:** 2026-12-16
- **Last-Revised:** 2026-12-16
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-FRONTEND-20261201-vue-frontend-constitution, ADR-2658, ADR-2677
- **Enforced-By:** apps/web/tests/router_equivalence.test.ts, packages/ui/tests/subpath_exports_parity.test.ts, apps/web/tests/ui_subpath_exports.spec.ts, apps/subject-portal/tests/ui_subpath_exports.spec.js, scripts/eslint/rules/no-unscoped-navigation.mjs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Under `PRD-SYS-001` and `ADR-FRONTEND-20261201-vue-frontend-constitution`, Cadence Workspace (`apps/web`), the Subject Portal (`apps/subject-portal`), and the shared UI design system (`packages/ui`) must support parallel feature delivery across Tier 1 and Tier 2 product lanes (Blueprint, Folio, Atlas, Beacon, and Assure) without creating merge bottlenecks or bundle-budget regressions.

Prior to this decision, two monolithic frontend files serialized parallel work across product lanes:

1. **Monolithic Workspace router and destination registry:** `apps/web/src/router/index.js` (1,015 lines) combined history creation, scroll behavior, RBAC guards, redirect helpers, and all 69 product/legacy route declarations in a single file, while `apps/web/src/router/workspaceDestinations.ts` centrally duplicated all 47 destination seeds. Every product route addition or navigation change collided on both files.
2. **Monolithic `packages/ui` root barrel and declaration file:** `packages/ui/index.js` and `packages/ui/index.d.ts` (1,858 hand-edited lines) funneled all 158 shared UI exports through a single root entry point, and `packages/ui/index.js` executed a top-level `initHoverDetection()` DOM side effect on import. Adding or typing a new UI primitive or composable forced edits to the same central barrel and declaration file, preventing conflict-free parallel PRs and clean domain-scoped imports.

## 2. Decision Drivers & Constraints

- **Driver 1 (Parallel Delivery Without Merge Conflicts):** Product lanes must be able to add routes, destination seeds, and shared UI primitives in isolated, domain-owned modules without editing shared central lists.
- **Driver 2 (Strict Behavioral & Export-Surface Equivalence):** All 69 existing Workspace routes (order, paths, names, aliases, metadata, redirects, and RBAC guards), all 47 admitted destination seeds, and all 158 existing `"ui"` root exports must remain 100% backward-compatible.
- **Driver 3 (Bundle Budget & Chunk Isolation):** Both `apps/web` and `apps/subject-portal` must remain strictly under the `< 250 kB` gzip cold-boot bundle budget (`pnpm frontend:bundle`), and `workspaceDestinations.ts` must not pull dynamic route view loaders into the shared `destinationRegistry` chunk.
- **Driver 4 (Zero Top-Level Import Side Effects):** Importing `"ui"` or any `ui/<subpath>` entry point must not mutate DOM globals at module evaluation time.

## 3. Options Considered

### Option 1: Keep central router and `packages/ui` root barrel with manual section comments

- **Overview:** Retain monolithic `apps/web/src/router/index.js` and `packages/ui/index.d.ts`, relying on contributor conventions and rebase resolution to manage concurrent edits.
- **Pros:**
  - Zero build-config or alias-resolution changes.
- **Cons:**
  - Every parallel product-lane PR still collides on `router/index.js`, `workspaceDestinations.ts`, and `packages/ui/index.d.ts`.
  - Preserves the top-level `initHoverDetection()` import side effect in `packages/ui/index.js`.

### Option 2: Convention-based `import.meta.glob` router autodiscovery + cohesive `packages/ui` domain subpath exports (Selected)

- **Overview:**
  1. Decompose `apps/web/src/router/` into a slim TypeScript shell (`index.ts`), focused helper modules (`routeTypes.ts`, `history.ts`, `scrollBehavior.ts`, `redirectHelpers.ts`, `guards.ts`), and 7 lexicographically ordered per-product route modules under `apps/web/src/router/routes/` (`00-core.ts`, `10-blueprint.ts`, `20-folio.ts`, `30-atlas.ts`, `40-beacon-admin.ts`, `50-assure.ts`, `90-legacy.ts`). Discover both `routes` and colocated `destinationSeeds` via `import.meta.glob("./routes/*.ts", { eager: true })`, paired with a build-only `createRouteSeedsIsolationPlugin()` in `apps/web/vite.config.js` so `workspaceDestinations.ts` strips dynamic view loaders when reading seeds.
  2. Expand `packages/ui/package.json#exports` with 9 cohesive domain subpaths (`./components`, `./composables`, `./icons`, `./signing`, `./session`, `./scope`, `./transport`, `./econsent`, `./builders`), each with colocated `.d.ts` declarations and multi-entry `preserveModules: true` Vite library outputs. Reduce `packages/ui/index.d.ts` to a thin re-export aggregator, keep `packages/ui/index.js` as a backward-compatible barrel without top-level `initHoverDetection()` execution (already called explicitly in app bootstraps), and wire workspace aliases in `scripts/vite-strip-demo-fixtures.mjs` and both app `tsconfig.json` files.
- **Pros:**
  - Eliminates central merge hotspots for both Workspace routing and shared UI primitives.
  - Preserves 100% compatibility with existing `"ui"` root imports, route precedence, and bundle budgets.
  - Removes top-level DOM side effects on `packages/ui` import and enforces strict TypeScript typing per domain subpath.
- **Cons:**
  - Requires maintaining lexicographic numeric prefixes (`00-` through `90-`) for deterministic route precedence and updating `createUiWorkspaceAliases` if future `packages/ui` subpaths are added.

## 4. Decision Outcome

- **Chosen Option:** Option 2
- **Justification:** Convention-based `import.meta.glob` autodiscovery and `packages/ui` domain subpaths eliminate the two primary frontend merge bottlenecks while proving exact behavioral, RBAC, bundle-budget, and export-surface parity through automated equivalence tests.

## 5. Consequences & Trade-offs

- **Positive Impact:** Product teams can add routes, destination seeds, and domain UI exports in isolated files with deterministic ordering, zero circular imports between views and router, cleaner tree-shaking, and zero top-level import side effects.
- **Negative Impact / Technical Debt:** Existing consumers still import predominantly from the root `"ui"` barrel; migrating existing call sites to `ui/<subpath>` imports is deferred to incremental follow-up work. Additionally, `apps/web/vite.config.js` carries a small build-only plugin (`createRouteSeedsIsolationPlugin`) to keep `destinationSeeds` chunk-isolated from lazy view chunks.
- **Mitigation Strategy:** Keep the root `"ui"` barrel backed directly by the domain subpaths so no duplicate export lists can drift, and enforce parity via `subpath_exports_parity.test.ts`, `router_equivalence.test.ts`, `cold_boot_bundle.spec.ts`, and `pnpm frontend:policy`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/web`, `apps/subject-portal`, `packages/ui`, `scripts/vite-strip-demo-fixtures.mjs`, `scripts/eslint/rules/no-unscoped-navigation.mjs`.
- **Verification Plan:**
  - `apps/web/tests/router_equivalence.test.ts`: verifies exact structural and behavioral equivalence across all 69 routes, 47 destination seeds, and RBAC/redirect guards.
  - `packages/ui/tests/subpath_exports_parity.test.ts`, `apps/web/tests/ui_subpath_exports.spec.ts`, and `apps/subject-portal/tests/ui_subpath_exports.spec.js`: verify all 158 root exports retain identical runtime identity, every `ui/<subpath>` resolves cleanly in both consumer apps, and `packages/ui/index.js` has no top-level `initHoverDetection()` side effect.
  - `pnpm -r typecheck`, `pnpm frontend:policy`, `pnpm frontend:bundle`, `apps/web/tests/cold_boot_bundle.spec.ts`, and `pnpm cadence check adrs`.
