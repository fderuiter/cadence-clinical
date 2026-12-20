# ADR-FRONTEND-20261220-kernel-authoritative-collectionspecification-assurance-and-shared-ui-validation-bounds: Kernel-Authoritative CollectionSpecification Assurance and Shared UI Validation Bounds

- **ID:** ADR-FRONTEND-20261220-kernel-authoritative-collectionspecification-assurance-and-shared-ui-validation-bounds
- **Date:** 2026-12-20
- **Last-Revised:** 2026-12-20
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace, Blueprint
- **GxP-Impact:** USDM/DDF, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-FRONTEND-20261201-vue-frontend-constitution
- **Enforced-By:** tests/Cadence.UnitTests/Kernel/CollectionSpecificationAssuranceTests.cs, tests/Cadence.UnitTests/Blueprint/BlueprintAssuranceEndpointsTests.cs, apps/web/tests/views/MdrViewAssurance.spec.ts, apps/web/tests/views/RulesViewAssurance.spec.ts, apps/web/tests/cold_boot_bundle.spec.ts
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Blueprint form and rule authoring (`/blueprint/mdr` and `/blueprint/rules`) previously allowed malformed JSON edits to overwrite active visual SoA state, accepted inverted numeric bounds (`min > max`) in shared field validation (`packages/ui/signing.js` and `packages/ui/src/builders.js`), silently coerced unresolved visibility targets to visible, missed multi-hop circular dependencies in derived fields, and fell back to fabricated NCI concept codes (`C25406`/`C49645`) when terminology lookup failed.

To close parity items `WORK-FEAT-720`, `WORK-FEAT-726`, `WORK-FEAT-728`, `WORK-FEAT-729`, and `WORK-FEAT-732`, shared UI validation primitives in `packages/ui` and Blueprint authoring views in `apps/web` must align fail-closed with the Kernel-authoritative `FormAssuranceValidator` contract in `Cadence.Kernel.Abstractions`.

## 2. Decision Drivers & Constraints

- **Kernel Authority (K-TRUTH-1 / K-XS-2, `PRD-MDR-001`):** Validation semantics for visibility references, numeric bounds, calculated-answer DAG acyclicity, and terminology compatibility must be authoritative in `Cadence.Kernel.Abstractions` and enforced by Blueprint endpoints without cross-module persistence coupling.
- **Shared Frontend Validation Parity (`PRD-SYS-001`):** `packages/ui/signing.js` (`validateNumericBounds`, `validateField`) and `packages/ui/src/builders.js` must reject invalid numeric bounds (`min > max`, non-finite bounds) and support `derived_field` authoring consistently across all Vue workspaces.
- **Bundle Budget & Lazy Isolation:** `apps/web` route closure and aggregate demo bundle budgets (`apps/web/bundle-budgets.json`) must remain strictly enforced; heavy tab-only authoring surfaces (`CrfAuthoringCanvas.vue`) stay lazy-loaded behind `defineLazyOverlay`.

## 3. Options Considered

### Option 1: Kernel-Authoritative Assurance Contract with Fail-Closed Shared UI Primitives (Selected)

- **Overview:** Place pure deterministic assurance validators in `Cadence.Kernel.Abstractions/Standards/FormAssuranceValidator.cs`, expose capability-guarded `/api/v1/blueprint/*` assurance endpoints, mirror fail-closed numeric bounds validation (`validateNumericBounds`) and `derived_field` builder support in `packages/ui/signing.js` and `packages/ui/src/builders.js`, and decouple pending JSON edits from applied visual SoA revisions in `MdrView.vue`.
- **Pros:**
  - Enforces identical fail-closed semantics across Kernel instantiation, Blueprint APIs, shared UI helpers, and Workspace views.
  - Preserves applied visual SoA revisions and active rule sets when pending edits fail assurance checks or terminology lookup is unavailable.
  - Keeps `MdrView.vue` and `RulesView.vue` within route closure budgets via `defineLazyOverlay` and direct pure-module imports (`assuranceEvaluator.js`).
- **Cons:**
  - Introduces new shared exports in `packages/ui/signing.js` and `packages/ui/src/builders.js` that must stay synchronized with `FormAssuranceValidator`.

### Option 2: View-Local Validation Only in `apps/web`

- **Overview:** Keep validation ad-hoc inside `MdrView.vue` and `RulesView.vue` without updating `packages/ui` or `Cadence.Kernel.Abstractions`.
- **Pros:**
  - Avoids modifying shared `packages/ui` exports.
- **Cons:**
  - Fails K-TRUTH-1 by allowing invalid `CollectionSpecification` payloads to pass server-side instantiation and leaves `packages/ui/signing.js` accepting inverted numeric bounds.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Centralizing deterministic assurance rules in `Cadence.Kernel.Abstractions` and mirroring fail-closed bounds/builder checks in `packages/ui` eliminates drift between client authoring and server instantiation while preserving applied clinical definitions on any error.

## 5. Consequences & Trade-offs

- **Positive Impact:** Authors receive immediate, line-indexed Kernel assurance diagnostics; inverted numeric bounds, unresolved visibility targets, multi-hop DAG cycles, and unavailable terminology services fail closed without corrupting applied state.
- **Negative Impact / Technical Debt:** Changes to numeric bounds or rule-type validation rules require updating both `FormAssuranceValidator.cs` and `packages/ui/signing.js`.
- **Mitigation Strategy:** Covered by paired xUnit (`CollectionSpecificationAssuranceTests`, `BlueprintAssuranceEndpointsTests`) and Vitest (`MdrViewAssurance.spec.ts`, `RulesViewAssurance.spec.ts`, `evaluator.test.js`, `cold_boot_bundle.spec.ts`) suites.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/kernel/src/Cadence.Kernel.Abstractions`, `packages/kernel/src/Cadence.Standards`, `products/blueprint/Cadence.Products.Blueprint*`, `packages/ui`, `apps/web`.
- **Verification Plan:** Verify with `dotnet test` (unit + architecture), `pnpm --filter web exec vitest run` (including `cold_boot_bundle.spec.ts`), `node scripts/generate-adr-register.mjs --dry-run`, and `node scripts/run-cli.js check`.
