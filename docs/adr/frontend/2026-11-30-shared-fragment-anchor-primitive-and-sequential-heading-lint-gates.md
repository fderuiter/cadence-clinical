# ADR-FRONTEND-20261130-shared-fragment-anchor-primitive-and-sequential-heading-lint-gates: Shared fragment anchor primitive and sequential heading lint gates

- **ID:** ADR-FRONTEND-20261130-shared-fragment-anchor-primitive-and-sequential-heading-lint-gates
- **Date:** 2026-11-30
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** scripts/eslint/rules/heading-and-anchor-gates.mjs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Interactive static demo deployments co-hosted under GitHub Pages subpaths (`ADR-2550`) rely on Vue Router `createWebHashHistory`, where the URL hash owns active route resolution (for example `#/questionnaire` in `apps/subject-portal` and `#/plans` in `apps/web`). Raw `<a href="#fragment">` skip and jump links in `apps/subject-portal/src/App.vue`, `apps/web/src/views/PlansView.vue`, and `apps/web/src/views/StudyCanvasView.vue` did not intercept browser fragment navigation, overwriting the active hash route and ejecting participants or workspace evaluators out of active forms (`WCAG 2.2 SC 2.4.1`, `SC 2.4.3`). In addition, `#scoped-upgrade-intake` on `/plans` (`ADR-2604`) rendered exclusively for `Sponsor Admin` callers without `tabindex="-1"`, leaving non-admin trial evaluators without a focusable target when following expired-trial or countdown upgrade links. Simultaneously, persistent `<h1>` brand labels in `AppShellHeader.vue` and `PortalHeader.vue` created duplicate `<h1>` headings on 11 staff routes while masking 31 staff views and 7 participant views that lacked a primary `<main>` `<h1>` (`WCAG 2.2 SC 1.3.1`, `SC 2.4.6`, `CLINICAL_CANVAS UX-1`), alongside skipped heading levels across document trees, training modules, knowledge guidance, protocol digitization, eConsent authoring, and open drawers/modals (PRD-SYS-001).

## 2. Decision Drivers & Constraints

- **Hash-History Route Preservation (`ADR-2550`):** In-page `#fragment` skip and jump links must never mutate `window.location.hash` under `createWebHashHistory`, preserving active routes and unsaved participant or coordinator form state.
- **Strict Skip-Link Markup & Sticky Chrome Clearance (`ADR-2162`, `WCAG 2.2 SC 2.4.1`, `SC 2.4.11`):** Skip links must continue rendering `<a class="skip-link" href="#main-content">` in the DOM for `packages/ui/accessibility-matcher.js` while delegating `tabindex="-1"`, `--sticky-chrome-offset` scroll clearance, and reduced-motion-safe scrolling to `handoffFocus`.
- **Role-Inclusive Upgrade Scoping Target (`ADR-2604`):** `/plans#scoped-upgrade-intake` must remain mounted and programmatically focusable (`tabindex="-1"`) for every authenticated non-onboarding workspace role, rendering `#form-scoped-activation` for `Sponsor Admin` users and role guidance otherwise.
- **Single `<main>` `<h1>` & Sequential Outline (`CLINICAL_CANVAS UX-1`, `WCAG 2.2 SC 1.3.1`, `SC 2.4.6`):** Persistent header chrome must render `<span class="brand-title">` rather than `<h1>`, every staff route and participant view must render one visible `<h1>` inside `<main>`, and all views, consoles, drawers, and modals must step sequentially (`h1 -> h2 -> h3 -> h4`) without skipping levels.
- **Isolated Unit-Test Compatibility & Automated CI Gates:** `packages/ui/accessibility-matcher.js` must keep `page-has-heading-one` disabled by default for isolated component unit tests while supporting opt-in `strictLayoutMode` enforcement, paired with custom AST ESLint rules and Playwright `axe-core` gates (`page-has-heading-one`, `heading-order`).

## 3. Options Considered

### Option 1: Shared `ClinicalAnchorLink` Primitive + View-Owned `<main>` `<h1>` Normalization + AST Lint & E2E Gates (Selected)

- **Overview:** Introduce `ClinicalAnchorLink.vue` in `packages/ui` rendering `<a :href="resolvedHref">`, intercepting unmodified primary clicks (`event.preventDefault()`), and delegating focus/scroll to `handoffFocus` (`useInlineFocusHandoff.js`). Adopt `ClinicalAnchorLink` across shell skip links, `/plans` scoping links, participant wallet W-9 banners, and eConsent readiness blockers; replace imperative `scrollIntoView({ behavior: "smooth" })` calls with `handoffFocus`; keep `#scoped-upgrade-intake` rendered for all authenticated non-onboarding roles on `/plans`; demote `AppShellHeader` and `PortalHeader` brand labels from `<h1>` to `<span class="brand-title">`; lift `DocumentsHubView` `<h1>` into a full-width header band above `<aside>` (`<h2>Clinical Document Tree</h2>`) and `<section>`; normalize `<h1>` through `<h4>` across all 42 audited `apps/web` routes, open overlays, and all 7 `apps/subject-portal` views; and enforce `custom-vue/no-unguarded-fragment-links`, `custom-vue/consistent-heading-hierarchy`, `strictLayoutMode` matcher rules, and Playwright `axe-core` `page-has-heading-one` + `heading-order` checks.
- **Pros:**
  - Eliminates hash-route ejection in `createWebHashHistory` builds while keeping native `<a href="#...">` semantics and `ADR-2162` skip-link DOM contracts intact.
  - Centralizes `--sticky-chrome-offset` and `prefers-reduced-motion` focus handoff through `handoffFocus`.
  - Gives screen-reader users a single accurate `<main>` `<h1>` and sequential heading hierarchy across every staff route, drawer/modal, and participant view.
  - Blocks future raw `#fragment` anchors, shell header `<h1>` tags, nested `<main>` landmarks, and skipped heading levels (including across mutually exclusive `v-if`/`v-else-if`/`v-else` chains, optional `v-if`/`v-show` branches, `v-for` loops, and shared modal/drawer/table/empty-state/media-player primitives when optional intermediate branches are absent) statically in ESLint and dynamically in Playwright CI.
- **Cons:**
  - Updates `packages/ui` sentinel counts (`EXPECTED_SHARED_COMPONENTS` from 28 to 29) and requires dual-mounted views (`DocumentManagerView`, `StudyTrainingView`) to switch between `<h1>` (standalone route) and `<h2>` (embedded `StudyCanvasView` section).

### Option 2: Ad-Hoc `@click.prevent` Handlers + Keep Site-Wide Header `<h1>`

- **Overview:** Patch individual `<a href="#...">` call sites with inline `@click.prevent` handlers while retaining `<h1>` brand titles in `AppShellHeader` and `PortalHeader` and leaving `page-has-heading-one` disabled in E2E suites.
- **Pros:**
  - Touches fewer view templates initially.
- **Cons:**
  - Leaves 38 clinical views without a page-topic `<main>` `<h1>`, retains duplicate `<h1>` landmarks on 11 routes, duplicates imperative scroll/focus boilerplate without `--sticky-chrome-offset` clearance, and provides no static guard against new raw `#fragment` links or skipped headings.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Centralizing fragment focus handoff in `ClinicalAnchorLink` and normalizing view-owned `<main>` `<h1>` headings with AST lint rules and `axe-core` E2E enforcement resolves both `ADR-2550` hash-routing collisions and `WCAG 2.2 AA` heading/focus violations permanently while satisfying PRD-SYS-001.

## 5. Consequences & Trade-offs

- **Positive Impact:** Keyboard users activating `.skip-link` on `#/questionnaire` or scoping jump links on `/plans` move focus cleanly without losing active routes or typed form answers; non-admin evaluators reaching `/plans#scoped-upgrade-intake` receive explicit role guidance; and every audited route and overlay exposes a valid `h1 -> h2 -> h3 -> h4` outline.
- **Negative Impact / Technical Debt:** Standalone views that also embed inside `StudyCanvasView` (`DocumentManagerView`, `StudyTrainingView`, `CtmsView`) must parameterize their root heading level based on embedded section props.
- **Mitigation Strategy:** Enforce heading hierarchy and fragment-anchor safety via `scripts/eslint/rules/`, `packages/ui/tests/design_system_harmony.test.js`, `apps/web/tests/e2e/web-accessibility.spec.ts`, and `apps/subject-portal/tests/e2e/portal-accessibility.spec.js`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui` (`ClinicalAnchorLink.vue`, `accessibility-matcher.js`, `index.js`, `index.d.ts`, `README.md`), `apps/web` (`AppShell.vue`, `AppShellHeader.vue`, `PlansView.vue`, `StudyCanvasView.vue`, `DocumentsHubView.vue`, clinical views, consoles, drawers, and modals), `apps/subject-portal` (`App.vue`, `PortalHeader.vue`, `ReconsentBanner.vue`, `WalletW9ComplianceBanners.vue`, `ConsentView.vue`, `features/consent.js`, `features/navigation.js`, `features/signature.js`, and participant views), `scripts/eslint/rules/`, and `docs/`.
- **Verification Plan:** Verified via `packages/ui/tests/ClinicalAnchorLink.test.js`, `packages/ui/tests/accessibility_matcher.test.js`, `packages/ui/tests/design_system_harmony.test.js`, `packages/ui/tests/ui_consumer_reachability.test.js`, `apps/web` and `apps/subject-portal` Vitest suites, `pnpm lint`, `pnpm typecheck`, `pnpm cadence check`, and Playwright `axe-core` E2E suites with `page-has-heading-one` and `heading-order` enabled.
