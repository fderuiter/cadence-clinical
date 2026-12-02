# ADR-FRONTEND-20261201-centralize-live-region-primitives-and-ast-accessibility-gates: Centralize Live-Region Primitives and AST Accessibility Gates

- **ID:** ADR-FRONTEND-20261201-centralize-live-region-primitives-and-ast-accessibility-gates
- **Date:** 2026-12-01
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace, Beacon
- **GxP-Impact:** 21 CFR Part 11, Data Integrity
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2656, ADR-FRONTEND-20261128-shared-governance-banners-and-single-surface-new-form-entry, ADR-FRONTEND-20261130-shared-fragment-anchor-primitive-and-sequential-heading-lint-gates, ADR-FRONTEND-20261201-vue-frontend-constitution
- **Enforced-By:** scripts/eslint/rules/live-region-gates.mjs, packages/ui/tests/ClinicalLiveRegion.test.js, packages/ui/tests/live_region_eslint_rules.test.js, apps/web/tests/e2e/web-accessibility.spec.ts, apps/subject-portal/tests/e2e/portal-accessibility.spec.js
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Across `packages/ui`, `apps/web`, and `apps/subject-portal`, asynchronous loading indicators, search/filter result counts, GxP governance outcomes, and form or modal error banners relied on fragmented, ad-hoc ARIA live-region markup (`WCAG 2.2 SC 4.1.3`, `W3C ARIA22`, `W3C ARIA19`, `W3C F103`, `PRD-SYS-001`). Specifically:

1. Thirteen-plus clinical hubs and workspaces (including `DocumentsHubView`, `KnowledgeView`, `TicketsView`, `OverviewView`, `AuditView`, `AuditorView`, `NotificationsView`, `ForbiddenView`, `UnavailableView`, `CtmsLiveWorkspace`, `RulesView`, `MdrView`, `QualityCockpitView`, `ImagingView`, `LaySummaryPortal`, `ProtocolDigitizationView`, and participant `InboxView` / `ComplianceView`) mutated visible result counts, loading skeletons, or failure states silently without polite or assertive announcements, or lacked debounced re-announcement when identical status strings repeated.
2. Shared primitives in `packages/ui` mounted or detached live containers conditionally (`v-if` on `.clinical-dropzone-selected` in `ClinicalDropzone.vue`, `v-if` on `#validation-error-${id}` in `ClinicalFieldLayout.vue` with conflicting `role="alert"` + `aria-live="polite"`, unannounced single-page / empty counts in `ClinicalDataTable.vue`, and static-only `EmptyState.vue`). Dynamically inserted live containers (`W3C F103`) fail to announce reliably across NVDA, JAWS, and VoiceOver because the live container is not registered in the accessibility tree prior to content mutation.
3. Six GxP governance outcome surfaces (`ExportsSection`, `LocksSection`, `ParticipantRecord` `#record-lock-outcome`, `QueriesSection` `#study-queries-outcome`, `ScopeLockControls`, and `EcrfSdvToolbar`) and twelve error banners across ten staff and participant components either downgraded `role="alert"` with `aria-live="polite"`, used `role="status"` on error banners, mounted `role="alert"` conditionally via `v-if`, or nested interactive retry/dismiss `<button>` controls inside `aria-atomic="true"` containers.
4. `eslint.config.mjs` lacked Vue template AST rules to block conflicting `role`/`aria-live` combinations, `role="status"` on error banners, or newly introduced `v-if` conditional live-region mounts.

## 2. Decision Drivers & Constraints

- **Pre-Mounted Live-Region Registration (`WCAG 2.2 SC 4.1.3`, `W3C F103`):** Every polite (`role="status"`, `aria-live="polite"`) and assertive (`role="alert"`, `aria-live="assertive"`) live container must remain unconditionally mounted in the DOM while its text content mutates inside it, without stealing `document.activeElement` from active search inputs or filter controls.
- **Strict Politeness Separation (`W3C ARIA22`, `W3C ARIA19`, `ADR-2656`):** Loading progress, filter/pagination summaries, file selection/removal feedback, and completed operational outcomes must announce politely (`role="status"`), whereas validation errors, failed GxP governance actions (21 CFR Part 11 signatures, study/record/scope locks, SDV, query transitions, export failures), and load/retry errors must announce assertively (`role="alert"`) without `aria-live="polite"` overrides.
- **Sibling Action Controls Outside Atomic Regions:** Retry, dismiss, and navigation buttons paired with status or alert banners must render in a sibling `#actions` container outside the `aria-atomic="true"` live text node so screen readers do not re-read interactive button labels as raw status strings or lose focus stability.
- **Debounced & Consecutive Duplicate Announcements:** Rapid keystroke filtering must debounce polite announcements (~300 ms) to prevent speech-queue chatter while clearing and re-applying identical consecutive status messages across ticks when an explicit user refresh or repeated action produces the same summary text.
- **Cold-Boot Bundle Discipline & Two-Profile Design System (`clinical-ui-design-system`):** Shared primitives in `packages/ui` must add zero third-party dependencies, preserve `apps/web` and `apps/subject-portal` cold-boot and route incremental closure budgets, use `1.75px` `ClinicalIcon` (`lucide-vue-next`) with `tabular-nums` counts, and preserve participant-portal reading-level copy and `48px` touch targets.

## 3. Options Considered

### Option 1: Centralize `ClinicalLiveRegion` + `useStatusAnnouncer` in `packages/ui`, Upgrade Shared Primitives & Views, and Enforce Vue AST Lint Gates (Selected)

- **Overview:** Export `ClinicalLiveRegion.vue` (supporting compact bordered `strip`, `banner`, `inline`, and visually hidden `sr-only` variants with persistent live host mounting and a sibling `#actions` slot outside `aria-atomic="true"`) and `useStatusAnnouncer.js` (debounced polite announcer with duplicate-message tick cycling and synchronous clear) from `packages/ui`. Upgrade `ClinicalDataTable`, `EmptyState`, `ClinicalDropzone`, `ClinicalFieldLayout`, and `ModalErrorAlert`; migrate all silent views, GxP governance outcome banners, and staff/participant error banners across `apps/web` and `apps/subject-portal`; and enforce three custom Vue AST ESLint rules (`custom-vue/no-conflicting-live-region`, `custom-vue/no-status-role-on-error-banner`, and `custom-vue/no-conditional-live-region-mount`) across all three frontend workspaces.
- **Pros:**
  - Guarantees pre-mounted live-region containers across shared tables, dropzones, field layouts, empty states, governance banners, modals, and hub views (`WCAG 2.2 SC 4.1.3`, `W3C ARIA19`, `W3C ARIA22`).
  - Eliminates conflicting `role="alert"` + `aria-live="polite"` attributes and `role="status"` error banners workspace-wide (`0` violations across `packages/ui`, `apps/web`, and `apps/subject-portal`).
  - Keeps sibling `#actions` controls outside atomic live text containers while preserving keyboard focus on active search and filter inputs.
  - Prevents regressions statically at lint time across `packages/ui`, `apps/web`, and `apps/subject-portal` with a shrink-only legacy allowlist for untouched pre-existing conditional mounts.
- **Cons:**
  - Increases `packages/ui` shared component surface (`EXPECTED_SHARED_COMPONENTS` from `29` to `30`) and requires lazy overlay splitting (`ScopeLockControls` -> `SignatureCaptureModal`, `SoaMatrixCell` -> `SoaCellPopover`) plus decoupled constant imports (`MINIMUM_CHANGE_REASON_LENGTH` from `changeReason.ts`) to stay strictly within route incremental closure byte caps.

### Option 2: Patch Individual Views Inline Without Shared Primitives or AST Lint Gates

- **Overview:** Add inline `<div role="status">` and `<div role="alert">` wrappers in affected views and modals without introducing `ClinicalLiveRegion`, `useStatusAnnouncer`, or custom ESLint AST rules.
- **Pros:**
  - Avoids updating `packages/ui` exports and type declarations.
- **Cons:**
  - Duplicates debounce, duplicate-message cycling, and sibling-action layout boilerplate across dozens of views; leaves `ClinicalDataTable`, `EmptyState`, `ClinicalDropzone`, and `ClinicalFieldLayout` consumers inconsistent; and provides no CI lint guard against future `v-if` live mounts or downgraded `role="alert"` overrides.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Centralizing live-region DOM persistence, politeness switching, debouncing, and sibling action layout in `packages/ui` while enforcing template AST rules in `eslint.config.mjs` resolves `WCAG 2.2 SC 4.1.3` (`ARIA19`, `ARIA22`, `F103`) defects systematically across both clinical profiles (`ADR-2656`, `PRD-SYS-001`) and prevents regressions permanently.

## 5. Consequences & Trade-offs

- **Positive Impact:** Screen-reader users receive reliable polite status updates during table filtering, pagination, file attachment/removal, and hub search without losing input focus, and immediate assertive alerts when validation errors, network failures, or GxP lock/signature/SDV/export failures occur.
- **Negative Impact / Technical Debt:** Untouched legacy components with pre-existing `v-if` live mounts remain enumerated in `scripts/eslint/allowlists/live-regions.mjs` (`0` entries in `packages/ui`) until migrated.
- **Mitigation Strategy:** `packages/ui/tests/live_region_eslint_rules.test.js` enforces shrink-only allowlist invariants (sorted, existing paths, zero `packages/ui` entries), while Playwright E2E accessibility suites assert runtime live-region DOM mutations and browser accessibility-tree `live: "assertive"` / `live: "polite"` properties.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui` (`ClinicalLiveRegion.vue`, `useStatusAnnouncer.js`, `ClinicalDataTable.vue`, `EmptyState.vue`, `ClinicalDropzone.vue`, `ClinicalFieldLayout.vue`, `ModalErrorAlert.vue`, `ClinicalExplanation.vue`, `ClinicalLookupInput.vue`, `index.js`, `index.d.ts`), `apps/web` (hub/console views, GxP governance banners, modal/panel error banners), `apps/subject-portal` (`InboxView.vue`, `ComplianceView.vue`, `UnavailableView.vue`, PIN/reconsent/signature modals), `scripts/eslint/rules/live-region-gates.mjs`, `scripts/eslint/allowlists/live-regions.mjs`, `eslint.config.mjs`, and `docs/components/`.
- **Verification Plan:** Verified via `packages/ui/tests/ClinicalLiveRegion.test.js`, `packages/ui/tests/live_region_eslint_rules.test.js`, `packages/ui/tests/shared_components.test.js`, `packages/ui/tests/design_system_harmony.test.js`, `packages/ui/tests/ui_consumer_reachability.test.js`, `apps/web` and `apps/subject-portal` Vitest unit and cold-boot bundle suites, `pnpm lint`, `pnpm typecheck`, `pnpm cadence check adrs`, and Playwright `web-accessibility.spec.ts` / `portal-accessibility.spec.js` suites.
