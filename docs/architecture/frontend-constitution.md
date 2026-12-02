# Frontend constitution charter

Normative summary of [ADR-FRONTEND-20261201-vue-frontend-constitution](../adr/frontend/2026-12-01-vue-frontend-constitution.md) for Cadence Workspace (`apps/web`, deployed as `Cadence.Workspace.Web`), Cadence Beacon Portal (`apps/subject-portal`, deployed as `Cadence.Beacon.Portal`), and shared UI primitives (`packages/ui`). Follow [DESIGN.md](../../DESIGN.md) for density, tokens, and product accents.

## 1. Strict Vue 3 subset

Enforced by `eslint.frontend.config.mjs` and `tools/eslint-plugin-cadence/`:

- **SFC & API:** `<script setup lang="ts">` and Composition API only; Options API is banned.
- **Typed contracts:** Explicit `defineProps<T>()` and `defineEmits<T>()` with strict TypeScript.
- **Size & complexity:** `max-lines <= 300` per file and cyclomatic `complexity <= 12`.
- **XSS & security:** `v-html` is banned (`vue/no-v-html`). Hardcoded role/permission checks are banned (`cadence/no-hardcoded-permissions`); authorization comes from server-evaluated capabilities.
- **Clinical display & inputs:** Raw internal identifiers (`NodeRef`, UUIDs) must not be rendered directly (`cadence/no-raw-identifier-display`). Raw `<input>`, `<select>`, and `<textarea>` elements are banned in clinical surfaces (`cadence/no-unapproved-form-control`); use `packages/ui` `Clinical*` primitives.
- **Storage restriction:** Direct `localStorage`, `sessionStorage`, and `indexedDB` access is banned outside the single Beacon offline-queue allowlist.

## 2. Canonical 2+8 module slices & perimeter isolation

Enforced by `.dependency-cruiser.frontend.cjs`:

- **Vertical slices (`apps/web/src/modules/`):** `blueprint`, `folio`, `atlas`, `beacon-admin`, and `assure`, modeled on the gold-standard reference slice `apps/web/src/modules/_reference/`.
- **Tier 3 freeze:** `allocate`, `vigil`, and `lens` contracts are frozen; no new Tier 3 UI until Tier 1 external pilot readiness.
- **Zero cross-module internals:** Slices import only another module's public barrel (`index.ts`), never internal files.
- **Zero circular dependencies** and **zero direct API calls inside `*/components/**`**.
- **Framework-free domain & workflows:** `*/domain/**` and `packages/ui/src/workflows/**` must not import Vue, Pinia, or Vue Router.
- **Physical perimeter isolation:** Zero cross-imports between `apps/web` and `apps/subject-portal`. Both consume only published contracts from `packages/ui`.

## 3. State ownership constitution

| State category                        | Authoritative owner                                               | Rule                                                                                |
| ------------------------------------- | ----------------------------------------------------------------- | ----------------------------------------------------------------------------------- |
| Clinical records, authority, audit    | .NET Backend (`Cadence.Platform.Host`)                            | Single source of clinical truth and authorization                                   |
| Server cache & queries                | TanStack Query                                                    | Server-derived data; never mirrored into Pinia (`cadence/no-server-state-in-pinia`) |
| Clinical form & e-signature workflows | Discriminated-union state machines (`packages/ui/src/workflows/`) | Pure, deterministic transitions with explicit states                                |
| Transient component UI state          | Local `ref()` / `computed()`                                      | Scoped to component or composable lifecycle                                         |
| Shared client preferences             | Pinia                                                             | Non-clinical UI preferences (density, sidebar, theme) only                          |
| Clinical navigation scope             | Vue Router                                                        | URL-first canonical study, site, and participant scope                              |
| Real-time updates                     | SignalR                                                           | Triggers query invalidation and live notifications                                  |

## 4. Explicit state machines

`packages/ui/src/workflows/` houses framework-independent, discriminated-union state machines verified by `packages/ui/tests/clinical-workflows.test.ts`:

- `ecrf-editing.ts`: Explicit eCRF lifecycle transitions (pristine, dirty, validating, saving, conflict, signed/locked) with optimistic concurrency handling.
- `electronic-signature.ts`: 21 CFR Part 11 step-up re-authentication, signing intent, credential hygiene, and exact revision binding.

## 5. Performance budgets

| Metric                            | Target     | Enforcement                               |
| --------------------------------- | ---------- | ----------------------------------------- |
| Input latency                     | `< 16 ms`  | Runtime / Phase 7 stress suite            |
| Conditional visibility evaluation | `< 50 ms`  | Runtime / Phase 7 stress suite            |
| Client edit-check evaluation      | `< 100 ms` | Runtime / Phase 7 stress suite            |
| Interaction to Next Paint (INP)   | `< 200 ms` | Web vitals / E2E                          |
| Cumulative Layout Shift (CLS)     | `< 0.1`    | Web vitals / E2E                          |
| Compressed initial JS bundle      | `< 250 KB` | `tools/frontend-checks/bundle-budget.mjs` |

Large-form stress benchmarks (500-field eCRF and 100k-record registry virtualization) are scheduled for Phase 7.

## 6. Beacon offline-queue exception

Participant offline consent and eCOA queuing is isolated exclusively to `apps/subject-portal/src/infrastructure/offline-queue.ts` behind `OfflineConsentQueuePort`. It is the sole repository path allowlisted for browser persistence in `eslint.frontend.config.mjs`. Queued submissions carry stable idempotency keys and re-verify participant scope on every server replay.

## 7. Shared `Clinical*` primitives & scaffolding

- **Primitives (`packages/ui/src/clinical/`):** `ClinicalTextField`, `ClinicalNumericField`, `ClinicalDateField`, `ClinicalCodedSelect`, `ClinicalSignatureDialog`, `ClinicalSaveIndicator`, `ClinicalDataGrid`, and `ClinicalAuditViewer`, backed by `contracts.ts` and verified with `axe-core` accessibility tests (`packages/ui/tests/clinical-primitives.test.ts`).
- **Generators (`tools/generators/scaffold.mjs`):** Always scaffold new artifacts with `gen:module`, `gen:component`, `gen:composable`, `gen:workflow`, `gen:form-field`, and `gen:api-adapter` so strict boundaries and tests are wired from creation.
- **Supply chain:** Third-party frontend packages must appear in `tools/approved-dependencies.json` (38 approved packages), enforced by `tools/frontend-checks/approved-dependencies.mjs`.

## 8. Ratchet-first CI discipline

`.github/workflows/web-ci.yml` runs `tools/frontend-checks/ratchet.mjs` against `tools/frontend-checks/legacy-ratchet-baseline.json`:

- **Strict paths** (`apps/web/src/modules/**`, `packages/ui/src/clinical/**`, `packages/ui/src/workflows/**`, `apps/subject-portal/src/infrastructure/**`): **0 violations allowed**.
- **Legacy paths:** Violation counts are locked to the committed baseline and may only decrease as views migrate in Phases 4–6.
