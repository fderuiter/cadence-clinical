# ADR-FRONTEND-20261201-replace-zod-vue-i18n-and-vuedraggable-with-native-modules: Replace zod, vue-i18n, and vuedraggable with Native Modules

- **ID:** ADR-FRONTEND-20261201-replace-zod-vue-i18n-and-vuedraggable-with-native-modules
- **Date:** 2026-12-01
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace, Blueprint, Beacon
- **GxP-Impact:** 21 CFR Part 11, USDM/DDF, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2476, ADR-2498, ADR-2527, ADR-2537, ADR-2692, ADR-FRONTEND-20261201-vue-frontend-constitution
- **Enforced-By:** tools/frontend-checks/approved-dependencies.mjs, tools/approved-dependencies.json, apps/web/tests/cold_boot_bundle.spec.ts, apps/web/tests/api/chunkSplitAndBoot.spec.ts, packages/usdm-schemas/tests/wrapper-schema.test.ts, apps/web/tests/i18n/i18n.spec.ts, apps/web/tests/components/CrfAuthoringCanvas.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

After route-module stripping in `ADR-2692`, non-demo production builds of `apps/web` emitted `0 B` of `zod`, `vue-i18n`, `@intlify/*`, `vuedraggable`, and `sortablejs`, because live protocol imports validate synchronously on the server (`ADR-2476`) and live casebook conduct runs directly on `StudyCanvasView.vue` (`ADR-2606`). However, staged demo builds produced via `scripts/stage-portal-demos.js` (`pnpm --filter web build:demo`) still shipped `379.70 KiB` across those external runtime packages (`167.28 KiB` `zod`, `129.83 KiB` `vue-i18n` and `@intlify/*`, and `82.59 KiB` `vuedraggable` and `sortablejs`) and retained seven exclusive transitive package entries in `pnpm-lock.yaml`, three allowlist entries in `tools/approved-dependencies.json`, a custom Rollup source alias (`node_modules/vuedraggable/src/vuedraggable.js`), and a dedicated `vendor-vuedraggable` manual chunk rule in `apps/web/vite.config.js` (`PRD-SYS-001`).

Specifically:

1. **Client-Side USDM & ePRO Validation (`packages/usdm-schemas`):** `packages/usdm-schemas/src/index.ts` and `packages/usdm-schemas/src/epro.ts` imported `zod` (`z.config({ jitless: true })` to satisfy strict CSP) even though `packages/usdm-schemas/src/epro-validator.ts` already implemented zero-dependency TypeScript validation and `USDMStudySchema` was only exercised by demo-mode MDR and SoA stores.
2. **Flat Demo Localization Catalogs (`apps/web/src/i18n`):** `apps/web/src/i18n/index.js` pulled in `vue-i18n` and four `@intlify/*` compiler/runtime packages solely to resolve flat dot-path keys and `{token}` placeholders across four lazy JSON locale dictionaries (`en`, `es`, `fr`, `de`) with zero pluralization or AST message compilation requirements.
3. **eCRF Section & Field Drag Reordering (`apps/web/src/components/crf`):** `CrfAuthoringCanvas.vue` and `FormSectionContainer.vue` wrapped section and field lists in `vuedraggable` (`4.1.0` + `sortablejs`) alongside accessible Up/Down reorder buttons, requiring a fragile deep `node_modules/vuedraggable/src/vuedraggable.js` Vite alias and `vi.mock("vuedraggable")` test stubs.

## 2. Decision Drivers & Constraints

- **Strict Content Security Policy (`PRD-SYS-001`, `ADR-2498`):** All schema validation and string interpolation must execute under `script-src 'self'` with zero `eval` or `new Function` code generation and without requiring library-specific `jitless` runtime flags.
- **API, Functional & Visual Parity:** USDM v3/v4 and ePRO schemas must preserve `.safeParse`, `.parse`, cloned default values, integer checks, and `.passthrough()` unknown property retention; localization must preserve lazy locale loading, dot-path lookup, `{token}` interpolation, English fallback, `localStorage` persistence, `$t`, `i18n.global`, `ensureI18nInstalled`, and `setGlobalLocale`; and eCRF authoring must preserve handle-gated intra-section and cross-section drag moves alongside identical Up/Down keyboard controls.
- **Dependency Hygiene & Bundle Governance (`ADR-2527`, `ADR-2537`):** Eliminate `zod` from `packages/usdm-schemas/package.json` and `vue-i18n` + `vuedraggable` from `apps/web/package.json`, narrow `"vue-*"` to `"vue-router"` in `.github/dependabot.yml` while keeping `"vue-tsc"` in `vue-vite`, and enforce `0 B` of all replaced vendors in both production and demo bundle sentinels.

## 3. Options Considered

### Option 1: Replace `zod`, `vue-i18n`, and `vuedraggable` with Zero-Dependency Native Modules (Selected)

- **Overview:** Implement a typed zero-dependency schema combinator core (`packages/usdm-schemas/src/validator.ts`) backing `packages/usdm-schemas/src/index.ts` and `packages/usdm-schemas/src/epro.ts`; replace `vue-i18n` in `apps/web/src/i18n/index.js` with a reactive Vue 3 plugin backed by `ref` and `reactive` from `vue`; replace `vuedraggable` in `CrfAuthoringCanvas.vue` and `FormSectionContainer.vue` with handle-gated HTML5 drag-and-drop events coordinated via `crfDragState.ts`; remove the three manifest dependencies, Vite alias, and `vendor-vuedraggable` chunk rule; and narrow `.github/dependabot.yml`.
- **Pros:**
  - Removes `379.70 KiB` of third-party vendor code from staged demo builds, shrinks `tools/approved-dependencies.json` from 41 to 38 approved packages, and prunes seven exclusive lockfile snapshots (`zod`, `vue-i18n`, `@intlify/core-base`, `@intlify/devtools-types`, `@intlify/message-compiler`, `@intlify/shared`, and `vuedraggable`).
  - Eliminates `jitless` configuration workarounds, deep `node_modules` source aliasing, and `vi.mock("vuedraggable")` test shims while guaranteeing `script-src 'self'` compliance by construction.
  - Preserves 100% of existing schema exports, localization APIs, handle-gated drag interactions, and accessible Up/Down button controls (`PRD-SYS-001`).
- **Cons:**
  - Maintains small in-repo modules for USDM schema combinators, flat `{token}` dictionary lookup, and HTML5 drag payload coordination.

### Option 2: Retain External `zod`, `vue-i18n`, and `vuedraggable` Packages for Demo Builds Only

- **Overview:** Keep all three external dependencies in `package.json` and `pnpm-lock.yaml`, relying on `scripts/vite-strip-demo-fixtures.mjs` to strip them from non-demo production builds while continuing to ship them in staged demo bundles.
- **Pros:**
  - Requires no refactoring of existing demo-mode schema, localization, or eCRF drag wrappers.
- **Cons:**
  - Continues shipping `379.70 KiB` of unnecessary vendor JavaScript in staged portal demos, retains seven exclusive lockfile packages and Dependabot surface area, and preserves the fragile `vuedraggable` internal path alias.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Native TypeScript and Vue 3 modules satisfy every USDM validation, demo localization, and eCRF drag-and-drop requirement in a fraction of the footprint, eliminate three external runtime dependencies (`tools/approved-dependencies.json`) and seven exclusive lockfile entries, remove the `vuedraggable` source alias, and uphold `PRD-SYS-001` and strict CSP invariants across both production and demo builds.

## 5. Consequences & Trade-offs

- **Positive Impact:** Both production and demo builds of `apps/web` emit `0 B` of `zod`, `vue-i18n`, `@intlify/*`, `vuedraggable`, and `sortablejs`; `packages/usdm-schemas` has zero runtime dependencies; component tests exercise real handle-gated HTML5 drag events without module mocks; and `.github/dependabot.yml` tracks `"vue-router"` and `"vue-tsc"` explicitly without wildcard `"vue-*"` drift.
- **Negative Impact / Technical Debt:** Future additions to `packages/usdm-schemas` or `apps/web/src/i18n` must use the native validator combinators and `{token}` interpolation contract rather than external schema or ICU pluralization DSLs.
- **Mitigation Strategy:** `packages/usdm-schemas/tests/wrapper-schema.test.ts`, `packages/usdm-schemas/tests/epro.test.ts`, `apps/web/tests/i18n/i18n.spec.ts`, `apps/web/tests/components/CrfAuthoringCanvas.spec.ts`, and `apps/web/tests/cold_boot_bundle.spec.ts` continuously verify schema parity, reactive locale switching, handle-gated intra/cross-section drag moves, and zero-byte vendor sentinels.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/usdm-schemas`, `apps/web`, `apps/subject-portal/tests`, `tools/approved-dependencies.json`, `docs/architecture/frontend-constitution.md`, `scripts/vite-strip-demo-fixtures.mjs`, `.github/dependabot.yml`, `pnpm-lock.yaml`, `docs/adr/`, `docs/DOCUMENTATION_INDEX.md`.
- **Verification Plan:** Verified via `pnpm --filter usdm-schemas test`, `pnpm --filter subject-portal test`, `apps/web` Vitest suites (`usdm_validation`, `i18n`, `CrfAuthoringCanvas`, `RuleSimulationTracer`, `chunkSplitAndBoot`, `cold_boot_bundle`), `pnpm -r typecheck`, `pnpm docs:build && pnpm build:demo && node scripts/stage-portal-demos.js`, `dotnet test` (`ContainerImagePinTests`), and `pnpm cadence check` (`dependencies`, `adrs`, `doc-index`, `public-bundle`, `typecheck`, `eslint`, `prettier`, `markdown`, `readmes`, `no-emojis`, and `deid`).
