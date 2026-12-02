# ADR-FRONTEND-20261201-vue-frontend-constitution: Vue Frontend Constitution

- **ID:** ADR-FRONTEND-20261201-vue-frontend-constitution
- **Date:** 2026-12-01
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace, Beacon, Blueprint, Folio, Atlas, Assure
- **GxP-Impact:** 21 CFR Part 11, ICH E6(R3), Data Integrity
- **Supersedes:** ADR-2424
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-PLATFORM-20261201-product-taxonomy-and-branding, ADR-2274, ADR-2372, ADR-254, ADR-2551, ADR-2651, ADR-2672, ADR-FRONTEND-20261130-share-transport-primitives-and-typed-api-slices, ADR-FRONTEND-20261130-upgrade-overlay-primitives-dvh-tiers-and-zero-raw-dialogs
- **Enforced-By:** eslint.frontend.config.mjs, tools/eslint-plugin-cadence/index.mjs, tools/eslint-plugin-cadence/rules.test.mjs, .dependency-cruiser.frontend.cjs, tools/frontend-checks/ratchet.mjs, tools/frontend-checks/approved-dependencies.mjs, tools/frontend-checks/bundle-budget.mjs, packages/ui/tests/clinical-workflows.test.ts, packages/ui/tests/clinical-primitives.test.ts, .github/workflows/web-ci.yml
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Cadence Clinical's Phase 1 foundation lock ([ADR-PLATFORM-20261201-product-taxonomy-and-branding](../platform/2026-12-01-product-taxonomy-and-branding.md)) established the 2+8 product taxonomy, two physically separated Vue 3 / Vite deployment surfaces (`Cadence.Workspace.Web` from `apps/web` and `Cadence.Beacon.Portal` from `apps/subject-portal`), and a shared UI package (`packages/ui`). Previously, [ADR-2424](../2026-08-30-vue-spa-foundation-tooling.md) documented the initial Vue 3 + Pinia + Vue Router + ESLint setup without enforceable boundaries for state ownership, module isolation, custom clinical controls, pure workflow state machines, dependency allowlisting, or bundle budgets.

As Tier 1 (Blueprint, Folio, Atlas, Beacon) and Tier 2 (Assure) clinical workflows scale under FDA 21 CFR Part 11, ICH E6(R3), and `PRD-SYS-001` / `PRD-CRF-015`, unconstrained Vue 3 patterns risk clinical data integrity: server-authoritative clinical records cached ad-hoc in Pinia stores, raw `<input>`/`<select>`/`<textarea>` elements bypassing audit and accessibility contracts, hardcoded role checks drifting from server authority, cross-module internal coupling, and unguarded browser storage leaking sensitive session or clinical state.

## 2. Decision Drivers & Constraints

- **Driver 1 (Clinical Data Integrity & 21 CFR Part 11):** The .NET backend is the single source of clinical truth and authorization; frontend workflows must bind e-signatures, optimistic concurrency, and audit metadata through deterministic state machines and approved `Clinical*` primitives (`PRD-SYS-001`, `PRD-CRF-015`).
- **Driver 2 (Physical Perimeter & Module Isolation):** `apps/web` (staff Workspace) and `apps/subject-portal` (public Beacon Portal) must never cross-import; product vertical slices (`blueprint`, `folio`, `atlas`, `beacon-admin`, `assure`) must communicate only through public barrels, while Tier 3 (`allocate`, `vigil`, `lens`) remains frozen pending Tier 1 external pilot readiness.
- **Driver 3 (Strict, Auditable Vue 3 Subset):** Restrict SFCs to `<script setup lang="ts">` and Composition API with complexity, file-size, XSS (`no-v-html`), and storage guardrails enforced in CI via a zero-regression ratchet.
- **Driver 4 (Predictable Performance & Accessibility):** Enforce WCAG 2.1 AA semantics in shared primitives (`axe-core`), a `< 250 KB` compressed initial JS bundle budget, and sub-frame interaction targets (`< 16ms` input, `< 50ms` conditional visibility, `< 100ms` edit check, INP `< 200ms`, CLS `< 0.1`), with 500-field/100k-record stress verification scheduled for Phase 7.

## 3. Options Considered

### Option 1: Enforceable Vue 3 Frontend Constitution with Ratchet-First CI Gates (Selected)

- **Overview:** Codify a strict Vue 3 + TypeScript architectural constitution backed by executable CI gates: `eslint.frontend.config.mjs` and `tools/eslint-plugin-cadence/`, `.dependency-cruiser.frontend.cjs`, `tools/frontend-checks/ratchet.mjs` (0 violations on strict paths, non-increasing baseline on legacy paths), `tools/frontend-checks/approved-dependencies.mjs` (41 approved packages), `tools/frontend-checks/bundle-budget.mjs`, `tools/generators/` scaffolding (`gen:*`), framework-free workflow state machines in `packages/ui/src/workflows/`, and accessible `Clinical*` primitives in `packages/ui/src/clinical/`.
- **Pros:**
  - ✅ Mechanically enforces GxP invariants (no hardcoded permissions, no server state in Pinia, no unapproved form controls, no raw identifier display, restricted browser storage).
  - ✅ Prevents circular dependencies, cross-module internal imports, framework coupling in domain/workflow layers, and staff/participant cross-imports.
  - ✅ Allows incremental migration of existing views via ratchet baselines while enforcing zero violations on all new vertical slices (modeled on `apps/web/src/modules/_reference/`).
  - ✅ Keeps offline participant consent/eCOA queuing isolated to the single allowlisted adapter `apps/subject-portal/src/infrastructure/offline-queue.ts` (`OfflineConsentQueuePort`).
- **Cons:**
  - ❌ Adds upfront discipline and scaffolding steps (`gen:module`, `gen:component`, `gen:workflow`, etc.) when adding new clinical surfaces or third-party packages.

### Option 2: Advisory Style Guide Without Mechanical Enforcement

- **Overview:** Document Vue 3 conventions in prose and rely on PR reviews without custom ESLint rules, dependency-cruiser boundaries, or ratchet baselines.
- **Pros:**
  - ✅ Zero CI configuration or baseline maintenance overhead.
- **Cons:**
  - ❌ Fails to prevent architectural drift, raw form controls, Pinia server-state duplication, or staff/participant boundary leaks across concurrent contributors and agents.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Mechanical enforcement through ESLint, custom Cadence AST rules, dependency-cruiser, ratchet baselines, dependency allowlisting, and tested `packages/ui` primitives directly satisfies 21 CFR Part 11, ICH E6(R3), and Data Integrity drivers without blocking incremental modernization of legacy views.

The complete normative operational summary is published in the [Frontend Constitution Charter](../../architecture/frontend-constitution.md) and governs:

1. **Strict Vue 3 Subset:** `<script setup lang="ts">` and Composition API only, explicit typed props/emits, `no-v-html`, `max-lines <= 300`, cyclomatic `complexity <= 12`, and restricted `localStorage`/`sessionStorage`/`indexedDB` access (allowlisted exclusively for `apps/subject-portal/src/infrastructure/offline-queue.ts`).
2. **Canonical 2+8 Module Slices:** Vertical slices under `apps/web/src/modules/` for `blueprint`, `folio`, `atlas`, `beacon-admin`, and `assure` (following `apps/web/src/modules/_reference/`); Tier 3 frozen; zero cross-imports between `apps/web` and `apps/subject-portal`.
3. **State Ownership Constitution:** .NET backend is authoritative; TanStack Query owns server cache; pure discriminated-union state machines (`packages/ui/src/workflows/`) own clinical form and e-signature workflows; local `ref()`/`computed()` own transient component state; Pinia owns shared client UI preferences only; Vue Router owns URL scope; SignalR owns live invalidation/events.
4. **Shared Clinical Primitives & Generators:** Clinical inputs and regulatory chrome use `packages/ui/src/clinical/` (`ClinicalTextField`, `ClinicalNumericField`, `ClinicalDateField`, `ClinicalCodedSelect`, `ClinicalSignatureDialog`, `ClinicalSaveIndicator`, `ClinicalDataGrid`, `ClinicalAuditViewer`) and `tools/generators/scaffold.mjs` (`gen:module`, `gen:component`, `gen:composable`, `gen:workflow`, `gen:form-field`, `gen:api-adapter`).
5. **Ratchet-First CI Discipline:** Strict paths require zero violations; legacy paths are locked to `tools/frontend-checks/legacy-ratchet-baseline.json` and may only decrease.

## 5. Consequences & Trade-offs

- **Positive Impact:** Deterministic eCRF editing and Part 11 signature state machines tested independently of Vue; zero cross-boundary coupling between Workspace and Beacon Portal; auditable package supply chain (41 approved dependencies); measurable bundle-size and accessibility gates in `.github/workflows/web-ci.yml`.
- **Negative Impact / Technical Debt:** Legacy views outside strict module paths remain tracked in `tools/frontend-checks/legacy-ratchet-baseline.json` until migrated in Phases 4–6; 500-field/100k-record stress benchmarks remain scheduled for Phase 7.
- **Mitigation Strategy:** CI rejects any net increase in legacy ratchet counts, enforces zero violations on all newly scaffolded slices, and validates every custom ESLint rule (`tools/eslint-plugin-cadence/rules.test.mjs`) and clinical primitive (`packages/ui/tests/clinical-primitives.test.ts`, `packages/ui/tests/clinical-workflows.test.ts`) on every PR.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `apps/web`, `apps/subject-portal`, `packages/ui`, `tools/eslint-plugin-cadence`, `tools/frontend-checks`, `tools/generators`, `.github/workflows/web-ci.yml`.
- **Verification Plan:**
  - Custom ESLint rules: `tools/eslint-plugin-cadence/rules.test.mjs` (35 tests).
  - Pure workflow state machines & accessible clinical primitives: `packages/ui/tests/clinical-workflows.test.ts` (13 tests) and `packages/ui/tests/clinical-primitives.test.ts` (15 tests including `axe-core` a11y checks).
  - Architecture & supply-chain gates: `eslint.frontend.config.mjs`, `.dependency-cruiser.frontend.cjs`, `tools/frontend-checks/ratchet.mjs`, `tools/frontend-checks/approved-dependencies.mjs`, `tools/frontend-checks/bundle-budget.mjs`, and `.github/workflows/web-ci.yml`.
  - Governance & register checks: `dotnet test tests/architecture/Cadence.Architecture.Tests.csproj` and `pnpm cadence check adrs`.
