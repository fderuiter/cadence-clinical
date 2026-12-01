# ADR-FRONTEND-20261130-upgrade-overlay-primitives-dvh-tiers-and-zero-raw-dialogs: Upgrade Overlay Primitives, dvh Tiers, and Zero Raw Dialogs

- **ID:** ADR-FRONTEND-20261130-upgrade-overlay-primitives-dvh-tiers-and-zero-raw-dialogs
- **Date:** 2026-11-30
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace, Beacon
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** None
- **Enforced-By:** scripts/eslint/rules/no-raw-overlays.mjs
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001, PRD-CRF-015, PRD-REG-011

---

## 1. Context & Problem Statement

Across `apps/web` and `apps/subject-portal`, modal dialogs, slide-over drawers, and viewport-height layouts exhibited four recurring ergonomics and accessibility defects on mobile phones, clinical tablets with an open software keyboard, and wide desktop monitors:

1. **Static `vh` Clipping & Missing Safe-Area Insets:** Entry HTML files (`apps/web/index.html` and `apps/subject-portal/index.html`) omitted `viewport-fit=cover`, while overlay containers and full-height layouts relied on static `100vh`/`90vh` units that overflowed dynamic browser chrome or notched home-indicator safe areas on `320px`-`480px` mobile screens and `1024x416` tablet landscape keyboards.
2. **Modal Focus Lock on Desktop Reference Inspectors:** Reference drawers such as `ContextualHelpDrawer.vue` and `EntityPeekDrawerHost.vue` locked background siblings with `inert` and `aria-modal="true"` even when docked beside workspace content on `>= 1280px` viewports, preventing clinicians from reading guidance while editing or invoking `Ctrl+K`.
3. **Fragmented Raw Overlay Markup Across Both Frontends:** Twenty legacy `.vue` surfaces in `apps/web` and seven overlays in `apps/subject-portal` (`SignatureModal.vue`, `ReconsentModal.vue`, `PinSetupModal.vue`, `PinUnlockModal.vue`, `SyncDrawer.vue`, `WalletDisburseModal.vue`, and `QuestionnaireView.vue` exit alert) rendered ad-hoc `.modal-overlay`, `.modal-backdrop`, or `.drawer-overlay` containers with inconsistent scroll regions, touch targets, and Unicode close glyphs.
4. **Permissive ESLint Overlay Exemptions:** `scripts/eslint/rules/no-raw-overlays.mjs` exempted raw overlays whenever a file imported `useFocusTrap` or appeared in `LEGACY_WEB_RAW_MODAL_OVERLAY_ALLOWLIST` or `scripts/eslint-drawer-overlay-guard.mjs`.

## 2. Decision Drivers & Constraints

- **Dynamic Viewport & Safe-Area Resilience (`PRD-SYS-001`, `PRD-CRF-015`):** Overlays must size to `dvh` (`90dvh` mobile bottom sheets on `320px`-`480px`, `90dvh` scrollable dialogs on `481px+` with `calc(100dvh - 16px)` short-landscape fallback, and `100dvh` tablet slide-overs on `481px`-`1279px`) with preceding `vh` fallbacks and `env(safe-area-inset-*)` padding.
- **21 CFR Part 11 Electronic Signature Integrity (`PRD-REG-011`):** Migrating `ReAuthModal`, `SignatureModal`, `ReconsentModal`, and clinical console signing dialogs onto `ClinicalModal` must preserve step-up payloads, single-use `X-Sig-Token` and `X-Change-Reason` headers, immediate password clearing, and `:dismissible="!busy"` in-flight lockouts while keeping `#btn-confirm-sig` and `#sig-error-msg` reachable via vertical scrolling on `320x640` and `1024x416` viewports.
- **WCAG 2.2 AA Focus & Touch Ergonomics (`ADR-2650`, `ADR-2676`, `ADR-2834`):** Desktop docked drawers (`>= 1280px`) must omit `aria-modal`, expose a non-dialog landmark role (`complementary` or `region`), keep background siblings interactive without `inert`, and never block `Ctrl+K`, while modal overlays trap `Tab` focus, restore trigger focus on `Escape`, use `lucide-vue-next` vector icons (`aria-hidden="true"`), enforce `>= 44px` staff / `>= 48px` participant touch targets, and keep touch inputs at `>= 16px`.

## 3. Options Considered

### Option 1: Upgrade Shared `packages/ui` Overlay Primitives (`ClinicalModal`, `ClinicalDrawer`, `ClinicalPopover`, `useFocusTrap`), Migrate All `apps/web` and `apps/subject-portal` Overlays, and Remove All ESLint Exemptions (Selected)

- **Overview:** Enable `viewport-fit=cover` in both HTML entry points; define `--safe-area-inset-*` and `100dvh`/`90dvh` overlay tokens (with `vh` fallbacks) in `packages/ui/tokens.css` and `packages/ui/responsive.css`; add `keepMounted`, `320px`-`480px` safe-area bottom sheets, short-landscape `calc(100dvh - 16px)` scrolling, and `desktopMode="docked"` (`>= 1280px` non-modal mode backed by reactive `modal` support in `useFocusTrap.js`) to `ClinicalModal.vue` and `ClinicalDrawer.vue`; migrate all remaining raw modal/drawer components across `apps/web` and `apps/subject-portal` (preserving non-modal anchored tour steps in `OnboardingTour.vue` via `ClinicalPopover`); pair static `vh` rules with `dvh`; and delete both `importsFocusTrap` and all legacy raw-overlay allowlists in `no-raw-overlays.mjs`.
- **Pros:**
  - Guarantees consistent dynamic-viewport scrolling, safe-area padding, Lucide iconography, and WCAG 2.2 AA focus containment from a single shared component layer across both frontends.
  - Allows `ContextualHelpDrawer` and top-level `EntityPeekDrawerHost` inspectors to coexist non-modally beside desktop workspaces at `>= 1280px` while automatically promoting to focus-trapped modal slide-overs or `90dvh` bottom sheets on narrower viewports.
  - Enforces zero raw modal/drawer containers or native `role="dialog"`/`role="alertdialog"` elements outside `packages/ui` at AST lint time.
- **Cons:**
  - Requires migrating 27 application components across `apps/web` and `apps/subject-portal` in a coordinated change.

### Option 2: Patch Individual Raw Modals in Place with CSS `dvh` Overrides and Retain `useFocusTrap` ESLint Bypass

- **Overview:** Add `max-height: 90dvh` CSS overrides to individual raw `.modal-overlay` components and keep the `importsFocusTrap` exemption in `no-raw-overlays.mjs`.
- **Pros:**
  - Smaller per-file template diff in legacy consoles.
- **Cons:**
  - Leaves duplicated backdrop/header/close-button implementations across 27 components, fails to deliver `320px`-`480px` safe-area bottom sheets or non-modal docked desktop drawers, and permits new raw overlays whenever `useFocusTrap` is imported.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Consolidating every modal, drawer, and anchored tour popover across `apps/web` and `apps/subject-portal` onto `ClinicalModal`, `ClinicalDrawer`, and `ClinicalPopover` eliminates viewport clipping on mobile and virtual-keyboard viewports, unlocks non-modal desktop reference drawers, preserves 21 CFR Part 11 step-up signing contracts, and enforces zero raw overlays permanently via AST lint rules.

## 5. Consequences & Trade-offs

- **Positive Impact:** Every dialog and drawer across staff and participant applications inherits `dvh` sizing with `vh` fallbacks, notched safe-area padding, `>= 44px`/`48px` touch targets, `16px` mobile input sizing, Lucide vector close buttons, `keepMounted` state preservation where required, and deterministic focus restoration; desktop `>= 1280px` docked drawers no longer mark `#main-content` `inert` or block `Ctrl+K`.
- **Negative Impact / Technical Debt:** Application components outside `packages/ui/src/components/` can no longer render native `<div|section|aside>` elements with modal/drawer backdrop classes or `role="dialog"` / `role="alertdialog"`, requiring all future overlays to compose `ClinicalModal`, `ClinicalDrawer`, or `ClinicalPopover`.
- **Mitigation Strategy:** `ClinicalModal` (`showHeader`, `showFooter`, `keepMounted`, `dialogClass`, `backdropClass`, `bodyClass`), `ClinicalDrawer` (`desktopMode="docked"`, `mobileBottomSheet`, `keepMounted`), and `ClinicalPopover` expose flexible slot and class hooks documented in `packages/ui/README.md` and `packages/ui/index.d.ts`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui`, `apps/web`, `apps/subject-portal`, `scripts/eslint/`, `docs/adr/frontend/`, `docs/DOCUMENTATION_INDEX.md`.
- **Verification Plan:** Verified via `pnpm --filter ui build`, `pnpm -r lint`, `pnpm -r typecheck`, `pnpm test` (`packages/ui`, `apps/web`, `apps/subject-portal`), `pnpm build`, multi-viewport headless Chromium verification across `320x640`, `390x844`, `1024x416`, and `1440x900`, and `pnpm cadence check`.
