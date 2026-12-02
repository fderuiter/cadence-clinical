# ADR-FRONTEND-20261202-restore-web-and-portal-bundle-budgets-with-a-vendor-openapi-chunk: Restore web and portal bundle budgets with a vendor-openapi chunk

- **ID:** ADR-FRONTEND-20261202-restore-web-and-portal-bundle-budgets-with-a-vendor-openapi-chunk
- **Date:** 2026-12-02
- **Last-Revised:** 2026-12-02
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Cross-Cutting
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-FRONTEND-20261130-share-transport-primitives-and-typed-api-slices, ADR-FRONTEND-20261201-vue-frontend-constitution
- **Enforced-By:** apps/web/tests/cold_boot_bundle.spec.ts, apps/subject-portal/tests/cold_boot_bundle.spec.js, tools/frontend-checks/bundle-budget.mjs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

The cold-boot and per-route bundle budgets in `apps/subject-portal/tests/cold_boot_bundle.spec.js` and
`apps/web/tests/cold_boot_bundle.spec.ts` had been red on `main` since before Phase 2. The portal demo entry chunk was
369,298 B against a 360 KiB cap, and because `pnpm -r test` stops at the first failing workspace, the web budgets behind
it were never reported. A clean `main` build exceeded eight web route or overlay closure budgets, and `openapi-fetch`, the
typed client every API slice shares since `ADR-FRONTEND-20261130-share-transport-primitives-and-typed-api-slices`, sat in a
shared application chunk whose third-party payload is capped at 6 KiB. The participant portal's cold boot matters on the
low-end BYOD devices it serves offline (`PRD-DCT-001`).

## 2. Decision Drivers & Constraints

- **Driver 1:** Keep every existing cap. The budgets are the frontend constitution's executable control and may only move
  through a recorded decision.
- **Driver 2:** Fix the cause of each overrun (what a route loads statically), not the measurement.
- **Driver 3:** No visible change to clinical workflows: on-demand pieces load when they are first opened.

## 3. Options Considered

### Option 1: Split what routes load eagerly, and give openapi-fetch its own vendor chunk (Selected)

- **Overview:** Remove accidental static closure: the demo camera-check frames move from `demo-fixtures/mocks` to the
  package root so the MSW-only helpers stay in the lazy worker chunk; modules import palette scope helpers from
  `canvas/paletteScope`, the training authority from `canvas/authority/etmfTraining`, and
  `MINIMUM_CHANGE_REASON_LENGTH` from `ui` instead of through barrels and `useEcrfForm`; inspector participant details,
  the Schedule of Activities cell popover and the curriculum authoring modal load on first use from module-scope
  `defineLazyOverlay` definitions; Trial setup loads the kernel API on submit. `openapi-fetch` goes to a
  `vendor-openapi` manual chunk with an explicit 14 KiB node_modules cap, the same pattern as `vendor-vue` and
  `vendor-auth`.
- **Pros:**
  - ✅ Every pre-existing cap is unchanged; the single new cap is named, narrow and sized to one approved package.
  - ✅ Routes stop downloading code they never run (for example 9.6 KB of MSW helpers at portal boot).
- **Cons:**
  - ❌ A first open of participant details, a SoA cell popover or the authoring modal waits for one small chunk.

### Option 2: Raise the failing caps

- **Overview:** Move each budget to its current measurement.
- **Pros:**
  - ✅ No code changes.
- **Cons:**
  - ❌ Hides the regressions the budgets exist to catch and weakens the constitution's control.

### Option 3: Replace openapi-fetch with the in-house gateway transport

- **Overview:** Rewrite the 22 typed API slices on `requestGatewayJson`.
- **Pros:**
  - ✅ No third-party client code at all.
- **Cons:**
  - ❌ A feature-sized refactor of every API slice, out of proportion to a 12.6 KB, already approved dependency.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** It restores every budget without loosening any existing one, and records the only new cap as a
  decision tied to one approved dependency.

## 5. Consequences & Trade-offs

- **Positive Impact:** Both bundle specs pass with all view and overlay closures within budget, and the subject-portal
  boot chunk sheds the MSW mock helpers.
- **Negative Impact / Technical Debt:** A few on-demand chunks add one request on first use; `vendor-openapi` is a new
  name the budget spec must keep recognising.
- **Mitigation Strategy:** Lazy components are defined once per module so they are shared and preloaded under Vitest;
  any new third-party package still lands under the 6 KiB default cap unless another decision names it.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/web` (Vite manual chunks, canvas inspector, SoA matrix, training console,
  eCRF query components, Overview and Trial setup routes), `apps/subject-portal` (consent feature),
  `packages/demo-fixtures`, `scripts/vite-strip-demo-fixtures.mjs`.
- **Verification Plan:** `pnpm --filter web exec vitest run tests/cold_boot_bundle.spec.ts`,
  `pnpm --filter subject-portal exec vitest run tests/cold_boot_bundle.spec.js`, `pnpm frontend:bundle`, and the full
  `pnpm test` suite.
