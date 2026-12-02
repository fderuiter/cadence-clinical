# ADR-FRONTEND-20261201-inline-curated-vector-icons-and-decouple-route-barrels: Inline Curated Vector Icons, Decouple Route Barrels, and Align TypeScript Catalog

- **ID:** ADR-FRONTEND-20261201-inline-curated-vector-icons-and-decouple-route-barrels
- **Date:** 2026-12-01
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace, Beacon
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** ADR-2679
- **Related-ADRs:** ADR-2527, ADR-2658, ADR-TOOLING-20261130-extend-dependency-reachability-lockfile-and-bundle-sentinels
- **Enforced-By:** packages/ui/tests/clinical_vector_icons.test.js, apps/web/tests/cold_boot_bundle.spec.ts, apps/subject-portal/tests/cold_boot_bundle.spec.js
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-CRF-015, PRD-SYS-001

---

## 1. Context & Problem Statement

Following `ADR-2679` and `ADR-TOOLING-20261130-extend-dependency-reachability-lockfile-and-bundle-sentinels`, clinical web surfaces standardized on `16px`/`20px` `1.75px`-stroke SVG iconography, but four residual packaging and bundle-coupling defects remained across `packages/ui`, `apps/web`, and `apps/subject-portal`:

1. **Third-Party Icon Package Overhead:** Retaining `lucide-vue-next` (`1,705` icon modules) in `pnpm-workspace.yaml` and workspace `package.json` manifests shipped external wrapper boilerplate across `apps/web` and `apps/subject-portal` when the entire monorepo uses only `107` curated canonical vector icon definitions (`108` named specifiers).
2. **Peer-Resolution Lockfile Sensitivity (`typescript` Catalog Alignment):** Omitting `"typescript": "catalog:"` from any Vue consumer manifest splits peer snapshots across `typescript@6.0.3` and `typescript@7.0.2` (`@typescript/typescript-*`), duplicating peer-dependent Vue packages in `pnpm-lock.yaml`.
3. **Static Root Barrel Coupling & Silenced Rollup Dynamic-Import Warnings:** `packages/ui/src/index.js` and `packages/ui/src/icons/clinicalIcons.js` statically imported and merged `CLINICAL_ROUTE_ICONS` from `routeIcons.js` while `ClinicalIcon.vue` dynamically imported `routeIcons.js`, forcing `packages/ui/vite.config.js` to suppress `INEFFECTIVE_DYNAMIC_IMPORT` warnings via `rollupOptions.onwarn`.
4. **Unfolded `NODE_ENV` Browser Guard:** `shouldThrowOnUnknownIcon()` in `packages/ui/src/icons/iconNames.js` inspected `globalThis.process?.env?.NODE_ENV` without reading Vite's statically folded `import.meta.env` flags first, preventing compile-time constant folding of dev-only route-icon preloads in browser bundles.

## 2. Decision Drivers & Constraints

- **Pixel-Identical `1.75px` Clinical Iconography & Attribution (`PRD-CRF-015`, `ADR-2679`):** Preserve `16px` and `20px` SVG geometry, `stroke-width="1.75"`, `aria-hidden="true"`, `focusable="false"`, `clinical-icon`, and `lucide` / `lucide-<name>-icon` / `lucide-<name>` classes with full ISC and MIT license attribution (Cole Bemis and Lucide Contributors).
- **Zero-Emoji & Cold-Boot Bundle Discipline (`PRD-SYS-001`, `ADR-2537`):** Keep `EmojiValidatorService`, `PublicBundleValidatorService`, `cold_boot_bundle.spec.ts`, and `cold_boot_bundle.spec.js` passing with zero `lucide-vue-next` modules and zero `routeIcons.js` modules in entry closures.
- **Single Catalog TypeScript Resolution (`ADR-2527`):** Keep every frontend workspace package pinned to `"typescript": "catalog:"` so `pnpm-lock.yaml` materializes zero `typescript@7.0.2` or `@typescript/typescript-*@7.0.2` peer splits and passes `ContainerImagePinTests` and `DependencyValidatorService`.

## 3. Options Considered

### Option 1: Inline Curated Per-Icon Vector Modules in `packages/ui`, Decouple Lazy `routeIcons.js` via `routeIconLoader.js`, Read `import.meta.env` First in `shouldThrowOnUnknownIcon`, and Remove `lucide-vue-next` Workspace-Wide (Selected)

- **Overview:** Inline the `107` canonical `[tag, attrs]` SVG vector definitions (`108` exported PascalCase specifiers) under `packages/ui/src/icons/vectors/<slug>.js` backed by `createClinicalVectorIcon.js` and `packages/ui/src/icons/LICENSE.md` (ISC + MIT); serialize `iconNode` tuples directly in `renderClinicalIconSvg.js`; isolate dynamic `import("./routeIcons.js")` in `routeIconLoader.js` and drop static `CLINICAL_ROUTE_ICONS` / `CLINICAL_ICONS` root exports and `INEFFECTIVE_DYNAMIC_IMPORT` suppression; read `import.meta.env` before `globalThis.process` in `shouldThrowOnUnknownIcon()`; migrate all `packages/ui`, `apps/web`, and `apps/subject-portal` imports to `packages/ui`; remove `lucide-vue-next` from `pnpm-workspace.yaml` and all `package.json` files while keeping `"typescript": "catalog:"` in `apps/subject-portal/package.json`.
- **Pros:**
  - Eliminates `lucide-vue-next` from workspace manifests, `pnpm-lock.yaml`, and production/demo bundles while preserving byte-for-byte identical SSR and DOM SVG output.
  - Restores genuine Rollup/Rolldown code-splitting of `routeIcons.js` in `packages/ui`, `apps/web`, and `apps/subject-portal` without `onwarn` workarounds, and tree-shakes individual named icons (`Wallet`, `AlertTriangle`, `CheckCircle2`, `MessageSquare`) cleanly via `"sideEffects": ["*.css"]`.
  - Constant-folds `shouldThrowOnUnknownIcon()` to `false` in Vite production and demo builds and safely returns `false` in browser contexts lacking `globalThis.process`.
- **Cons:**
  - Adopting an additional icon in future screens requires adding a concise curated module in `packages/ui/src/icons/vectors/` and exporting its type in `packages/ui/index.d.ts`.

### Option 2: Retain External `lucide-vue-next` Dependency and Rewrite All Consumer Imports to Deep Subpaths

- **Overview:** Keep `lucide-vue-next` in `pnpm-workspace.yaml` and rewrite consumer imports to `lucide-vue-next/dist/esm/icons/<slug>.js`.
- **Pros:**
  - Avoids maintaining curated vector modules in `packages/ui`.
- **Cons:**
  - Couples 43 application and UI files to internal `dist/esm/` package layout, retains 1,700+ unused icon files in `node_modules`, and keeps third-party wrapper overhead in shipped chunks.

### Option 3: Consolidate All 107 Vector Tuples Into One Monolithic `vectors.js` Map

- **Overview:** Inline all icon tuples into a single object literal in `packages/ui/src/icons/vectors.js`.
- **Pros:**
  - Fewer files in `packages/ui/src/icons/`.
- **Cons:**
  - Defeats module-level tree-shaking when `preserveModules: true` or dynamic property access is used, pulling unreferenced staff authoring icons into participant portal entry chunks.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Inlining pure per-icon vector modules (`/* @__PURE__ */ createClinicalVectorIcon(...)`) inside `packages/ui` with verbatim ISC and MIT license attribution removes an entire third-party UI runtime dependency, eliminates nested functional VNode wrapper overhead, allows `routeIcons.js` to lazy-split cleanly without Rollup warning suppression, and guarantees strict `typescript` catalog alignment across the workspace.

## 5. Consequences & Trade-offs

- **Positive Impact:** `pnpm-workspace.yaml`, workspace `package.json` manifests, and `pnpm-lock.yaml` contain zero `lucide-vue-next` entries and zero `typescript@7.0.2` peer splits; `packages/ui` builds cleanly without `INEFFECTIVE_DYNAMIC_IMPORT` filters; `shouldThrowOnUnknownIcon()` returns `false` in production browser contexts while throwing on invalid names in dev/test; and `apps/web` and `apps/subject-portal` bundle only referenced vector paths while keeping `routeIcons.js` outside cold-boot closures.
- **Negative Impact / Technical Debt:** `CLINICAL_ROUTE_ICONS` and `CLINICAL_ICONS` are no longer statically exported from the root `ui` barrel; callers render icons via `<ClinicalIcon name="..." />`, `renderClinicalIconSvg(...)`, or named PascalCase exports from `ui`.
- **Mitigation Strategy:** `packages/ui/tests/clinical_vector_icons.test.js`, `packages/ui/tests/design_system_harmony.test.js`, `apps/web/tests/cold_boot_bundle.spec.ts`, `apps/subject-portal/tests/cold_boot_bundle.spec.js`, and `apps/subject-portal/tests/prod_bundle_stripping.test.js` continuously enforce 1:1 SVG output, TypeScript declarations, zero `lucide-vue-next` modules, and lazy `routeIcons.js` isolation.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui`, `apps/web`, `apps/subject-portal`, `pnpm-workspace.yaml`, `pnpm-lock.yaml`, `scripts/eslint/rules/no-unicode-sort-glyphs.mjs`, `docs/adr/`, `docs/components/data-table.md`, `docs/DOCUMENTATION_INDEX.md`.
- **Verification Plan:** Verified via `pnpm --filter ui build`, `pnpm --filter ui test`, `pnpm --filter subject-portal test`, `pnpm --filter web test`, `pnpm typecheck`, `pnpm lint`, `pnpm build`, `pnpm build:demo`, `dotnet test tests/architecture/Cadence.Architecture.Tests.csproj`, `dotnet test tests/Cadence.UnitTests/Cadence.UnitTests.csproj --filter ContainerImagePinTests`, `pnpm cadence check`, and headless browser visual verification of `apps/web` and `apps/subject-portal`.
