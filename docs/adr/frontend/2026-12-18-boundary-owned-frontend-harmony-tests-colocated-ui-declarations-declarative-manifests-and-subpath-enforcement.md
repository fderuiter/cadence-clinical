# ADR-FRONTEND-20261218-boundary-owned-frontend-harmony-tests-colocated-ui-declarations-declarative-manifests-and-subpath-enforcement: Boundary-Owned Frontend Harmony Tests, Colocated UI Declarations, Declarative Manifests, and Subpath Enforcement

- **ID:** ADR-FRONTEND-20261218-boundary-owned-frontend-harmony-tests-colocated-ui-declarations-declarative-manifests-and-subpath-enforcement
- **Status:** Accepted
- **Date:** 2026-12-18
- **Last-Revised:** 2026-12-18
- **Category:** frontend
- **Scope:** Workspace
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-FRONTEND-20261201-vue-frontend-constitution, ADR-FRONTEND-20261216-router-autodiscovery-and-ui-domain-subpath-exports
- **Enforced-By:** packages/ui/tests/design_system_harmony.test.js, packages/ui/tests/subpath_exports_parity.test.ts, apps/web/tests/design_harmony/, apps/web/tests/cold_boot_bundle.spec.ts, apps/subject-portal/tests/design_harmony/design_harmony.spec.js, scripts/eslint/rules/no-ui-root-barrel-imports.mjs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Following `ADR-FRONTEND-20261216-router-autodiscovery-and-ui-domain-subpath-exports`, `packages/ui` exposed cohesive domain subpath entry points (`ui/components`, `ui/composables`, `ui/icons`, `ui/signing`, `ui/session`, `ui/scope`, `ui/transport`, `ui/econsent`, `ui/builders`, `ui/accessibility-matcher`), but four remaining architectural bottlenecks still caused cross-boundary coupling, merge hotspots, and drift:

1. **Monolithic cross-app design harmony test:** A single test file asserted design-system harmony across `packages/ui`, `apps/web`, and `apps/subject-portal` simultaneously, coupling package boundaries and making parallel edits collide.
2. **Centralized UI type declarations:** `packages/ui` still maintained large centralized `.d.ts` files rather than colocating component and clinical domain types next to their source modules (such as `packages/ui/src/components/clinical/types.ts`).
3. **Inline imperative bundle-budget maps:** Cold-boot bundle caps and chunk overrides were embedded inline in test code rather than declared in structured, auditable JSON manifests (`apps/web/bundle-budgets.json`, `apps/subject-portal/bundle-budgets.json`).
4. **Unenforced root `"ui"` barrel imports:** Consumer applications could still introduce new imports from the root `"ui"` barrel instead of domain subpaths (`ui/<subpath>`), eroding tree-shaking and module boundary clarity.

## 2. Decision Drivers & Constraints

- **Driver 1 (Boundary-Owned Test Suites):** Each workspace package (`packages/ui`, `apps/web`, `apps/subject-portal`) must own its own design-harmony assertions while sharing reusable, linear-time static analysis helpers via `ui/accessibility-matcher` (`packages/ui/src/testing/harmonyHelpers.js`).
- **Driver 2 (Colocated Type Declarations):** Domain types and component declarations in `packages/ui` must be colocated with their owning source modules so parallel PRs do not collide on a single central declaration file.
- **Driver 3 (Declarative, DEID-Safe Bundle Manifests):** Bundle budgets for `apps/web` and `apps/subject-portal` must live in declarative JSON manifests with explicit byte units (`maxBytes`) and zero loosening of existing cold-boot caps.
- **Driver 4 (Automated Subpath Enforcement):** ESLint must prevent new root `"ui"` barrel imports across consumer apps via `no-ui-root-barrel-imports` while maintaining 100% backward compatibility on the `packages/ui` export surface (`PRD-SYS-001`).

## 3. Options Considered

### Option 1: Boundary-owned harmony suites, colocated UI declarations, declarative manifests, and ESLint subpath enforcement (Selected)

- **Overview:**
  1. Extract shared design-harmony static-analysis utilities into `packages/ui/src/testing/harmonyHelpers.js` (with colocated `.d.ts` and linear-time HTML/CSS token scanners re-exported through `packages/ui/accessibility-matcher.js`), and split design-harmony assertions into boundary-owned suites under `packages/ui/tests/`, `apps/web/tests/design_harmony/`, and `apps/subject-portal/tests/design_harmony/`.
  2. Colocate clinical and UI component TypeScript declarations (including `packages/ui/src/components/clinical/types.ts`) alongside their implementing modules.
  3. Move cold-boot bundle caps into declarative JSON manifests (`apps/web/bundle-budgets.json` and `apps/subject-portal/bundle-budgets.json`) using explicit `maxBytes` properties for both readability and DEID compliance.
  4. Enforce domain subpath imports (`ui/<subpath>`) in `apps/web` and `apps/subject-portal` via a custom ESLint rule (`scripts/eslint/rules/no-ui-root-barrel-imports.mjs`).
- **Pros:**
  - ✅ Eliminates cross-package test coupling and central `.d.ts` merge hotspots.
  - ✅ Keeps bundle budgets declarative, reviewable, and strictly unchanged in byte limits.
  - ✅ Prevents regression back to root `"ui"` barrel imports automatically in CI.
  - ✅ Uses linear-time token/HTML parsers in shared harmony helpers to avoid ReDoS/CodeQL regex alerts.
- **Cons:**
  - ❌ Adds a small shared testing helper surface (`packages/ui/src/testing/harmonyHelpers.js`) that must stay typed and exported via `packages/ui/accessibility-matcher.js`.

### Option 2: Keep monolithic harmony tests, inline budget maps, and manual subpath review

- **Overview:** Leave design-harmony tests centralized, keep bundle caps hardcoded in Vitest specs, and rely on code review to catch root `"ui"` barrel imports.
- **Pros:**
  - ✅ Requires no ESLint rule or manifest schema maintenance.
- **Cons:**
  - ❌ Sustains cross-package merge conflicts and allows silent regressions to root barrel imports.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Option 1 completes the architectural boundary work started in `ADR-FRONTEND-20261216-router-autodiscovery-and-ui-domain-subpath-exports` by aligning test ownership, TypeScript declarations, bundle-budget governance, and ESLint enforcement with the `packages/ui` domain subpath architecture under `PRD-SYS-001`.

## 5. Consequences & Trade-offs

- **Positive Impact:** Clearer package ownership, lower PR merge-conflict rates, auditable declarative bundle-budget manifests, linear-time static analysis in harmony tests, and automated enforcement of `ui/<subpath>` imports.
- **Negative Impact / Technical Debt:** Future `packages/ui` domain subpaths must be registered in `packages/ui/package.json#exports`, workspace aliases, and `no-ui-root-barrel-imports` rule mappings.
- **Mitigation Strategy:** Automated parity and rule tests (`packages/ui/tests/subpath_exports_parity.test.ts`, `pnpm frontend:test-rules`, `pnpm frontend:policy`, and `pnpm frontend:bundle:check`) verify alignment on every PR.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui`, `apps/web`, `apps/subject-portal`, `scripts/eslint/rules/no-ui-root-barrel-imports.mjs`.
- **Verification Plan:**
  - `packages/ui/tests/design_system_harmony.test.js`, `apps/web/tests/design_harmony/`, and `apps/subject-portal/tests/design_harmony/design_harmony.spec.js`: verify design-system harmony per package boundary.
  - `packages/ui/tests/subpath_exports_parity.test.ts`: verifies subpath export and declaration parity.
  - `apps/web/tests/cold_boot_bundle.spec.ts` and `pnpm frontend:bundle:check`: verify declarative bundle-budget manifests and cold-boot caps.
  - `pnpm exec eslint --max-warnings 0 .`, `pnpm -r typecheck`, `pnpm frontend:policy`, `pnpm frontend:test-rules`, and `node scripts/run-cli.js check` (`adrs` and `deid` gates).
