# ADR-FRONTEND-20261201-standardize-focus-out-dismissal-and-focus-trap-fallbacks: Standardize Popover Focus-Out Dismissal and Focus-Trap Fallbacks

- **ID:** ADR-FRONTEND-20261201-standardize-focus-out-dismissal-and-focus-trap-fallbacks
- **Date:** 2026-12-01
- **Last-Revised:** 2026-12-01
- **Status:** Accepted
- **Category:** frontend
- **Scope:** Workspace, Beacon
- **GxP-Impact:** None
- **Supersedes:** None
- **Superseded-By:** None
- **Amends:** None
- **Related-ADRs:** ADR-2650, ADR-2652, ADR-2689, ADR-FRONTEND-20261130-upgrade-overlay-primitives-dvh-tiers-and-zero-raw-dialogs
- **Enforced-By:** packages/ui/tests/floating_primitives.test.js, packages/ui/tests/useFocusTrap.test.js, apps/web/tests/focus_containment_overlays.spec.js, apps/subject-portal/tests/accessibility-focus-tabs.test.js
- **Authors:** @fderuiter
- **Deciders:** @fderuiter
- **Requirements:** PRD-SYS-001, PRD-CRF-015, PRD-REG-011

---

## 1. Context & Problem Statement

Following the migration of application overlays onto `ClinicalModal`, `ClinicalDrawer`, and `ClinicalPopover` (`ADR-FRONTEND-20261130-upgrade-overlay-primitives-dvh-tiers-and-zero-raw-dialogs`), keyboard accessibility and focus-restoration audits across Cadence Workspace (`apps/web`) and Cadence Beacon (`apps/subject-portal`) identified five remaining interaction gaps under WCAG 2.2 AA (`2.1.1`, `2.1.2`, `2.4.3`, `2.4.11`, `4.1.2`):

1. **Non-Modal Popovers and Header Menus Remaining Open on Keyboard Focus Exit (`WCAG 2.4.11`):** `ClinicalPopover` and `useHeaderMenuCoordination` dismissed on `Escape` and outside `pointerdown` but stayed open when keyboard `Tab` / `Shift+Tab` moved focus out of `#mobile-nav-menu` or `#header-secondary-menu` into `<main>`, obscuring controls such as `#zoom-studies`, `#zoom-study`, `#btn-ai-assistance`, and `#stage-design`. Conversely, pressing `Escape` while focus already sat inside `<main>` stole focus back to the header menu toggle.
2. **Stale Trigger Restoration in `useFocusTrap` (`WCAG 2.4.3`):** When a modal action mutated or detached its originating table row (`CodingQueueTable`, `DeviceInvestigationConsole`, `LabGovernanceConsole`, `AmendmentDiffView`) or when `AppShellHeader.vue` closed `#header-secondary-menu` before opening an Account drawer or `<SignOutConfirmModal>`, `useFocusTrap` fell through to `#btn-open-palette` (`CommandPalette` trigger) instead of a contextual controller or `#main-content`.
3. **In-Flight Upload Dismissal in `BatchDicomDropzoneModal`:** Backdrop click dismissal needed to remain locked alongside `Escape` and header/footer close actions while `isUploading` is `true` so multi-part imaging uploads cannot be orphaned mid-transfer.
4. **Inline Combobox and Autocomplete Popover Containment:** `CanvasPalette.vue` referenced `#canvas-palette-list` via `aria-controls` before the `<ul>` mounted (`WCAG 4.1.2`), while `ShareDrawer.vue` rendered `.suggestions-dropdown` inline without `ClinicalPopover`, causing `Escape` to bubble and dismiss the parent `ShareDrawer`.
5. **Stacked PIN and Sign-Out Confirmation Focus Return in Cadence Beacon:** Pressing `Escape` inside `PinUnlockModal` while `#pin-reset-confirmation` is displayed needed to cancel only the reset confirmation (`cancelPINReset()`) without bypassing the PIN lock, and canceling a stacked `<SignOutConfirmModal>` over `PinSetupModal` or `PinUnlockModal` needed to return focus deterministically to `#btn-pin-setup-signout`, `#btn-pin-unlock-signout`, or `#btn-pin-reset-signout`.

## 2. Decision Drivers & Constraints

- **WCAG 2.2 AA Focus Not Obscured & Focus Order (`2.4.3`, `2.4.11`):** Non-modal floating menus and popovers must close automatically when keyboard focus leaves both anchor and overlay (unless explicitly configured as persistent coaching steps such as `OnboardingTour`), and `Escape` must restore toggle focus only when focus originated inside the menu.
- **Zero Third-Party Positioning or Focus Dependencies (`ADR-2689`):** Shared focus-containment helpers in `packages/ui` must add zero external runtime packages and keep `apps/web` cold-boot initial JavaScript within `<= 250 kB` raw and `<= 90 kB` gzip.
- **Regulatory & Security Lockout Preservation (`PRD-REG-011`):** Stacked sign-out and PIN reset flows in Cadence Beacon must preserve `>= 48px` touch targets, 6th-grade participant copy, PIN lockout counters, and 21 CFR Part 11 `X-Sig-Token` payloads.

## 3. Options Considered

### Option 1: Standardize Shared Boundary Helpers and Ancestor Trigger Snapshots in `packages/ui` and Wire Explicit `fallbackFocus` Contracts Across Applications (Selected)

- **Overview:** Export `isEventTargetWithinElements` and `hasFocusExitedOverlay` from `packages/ui/src/composables/useFloatingPosition.js`; add `closeOnFocusOut` (default `true`) to `ClinicalPopover.vue`; reuse the shared boundary helpers in `useHeaderMenuCoordination.js` for outside `focusout`/`focusin` dismissal and scoped `Escape` toggle restoration; snapshot trigger ancestor IDs at activation in `useFocusTrap.js` and prioritize `[aria-controls]` controllers and `#main-content` ahead of `#btn-open-palette`; forward `restoreFocus` and `fallbackFocus` on `SignOutConfirmModal.vue`; bind explicit `fallback-focus` selectors on Account overlays and row-mutating clinical dialogs; lock `:close-on-backdrop="!isUploading"` on `BatchDicomDropzoneModal.vue`; conditionally bind `aria-controls` in `CanvasPalette.vue` and migrate `ShareDrawer.vue` suggestions onto `ClinicalPopover`; and wire `#pin-reset-confirmation` `Escape` cancellation plus stacked sign-out focus restoration in `PinUnlockModal.vue` and `PinSetupModal.vue`.
- **Pros:**
  - Centralizes focus-boundary math and ancestor fallback resolution in `packages/ui` with zero external dependencies and negligible bundle impact.
  - Eliminates obscured `<main>` controls on `390x844`, `1024x768`, and `1280x800` viewports when tabbing past header menus.
  - Prevents surprise focus jumps to `#btn-open-palette` when row actions detach table triggers or Account menu items open drawers/modals.
- **Cons:**
  - Requires non-modal tour popovers (`OnboardingTour.vue`) that intentionally remain visible while clinicians interact with highlighted targets to pass `:close-on-focus-out="false"`.

### Option 2: Add Ad-Hoc `blur` Listeners and Manual `nextTick` Focus Queries in Individual Application Views

- **Overview:** Attach custom `@keydown.tab` / `@blur` handlers inside `AppShellHeader.vue` and `ShareDrawer.vue`, and manually call `.focus()` in each console `closeModal()` handler after row mutations.
- **Pros:**
  - Avoids touching `packages/ui` composables.
- **Cons:**
  - Races with `useFocusTrap` cleanup timers, duplicates Shadow DOM / `relatedTarget` null-handling logic across views, and leaves future `ClinicalPopover` and `ClinicalModal` consumers vulnerable to the same focus-obscuration and detached-trigger defects.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Encoding overlay focus-exit detection in `useFloatingPosition` / `ClinicalPopover` and ancestor-aware trigger fallback resolution in `useFocusTrap` fixes the root primitive contracts once across Cadence Workspace and Cadence Beacon while keeping `packages/ui` dependency-free.

## 5. Consequences & Trade-offs

- **Positive Impact:** Keyboard navigation out of `ClinicalPopover`, `#mobile-nav-menu`, `#header-secondary-menu`, and `ShareDrawer` recipient suggestions closes floating layers cleanly without obscuring workspace controls or bubbling `Escape` to parent drawers; row-mutating clinical dialogs and stacked PIN/sign-out modals restore focus predictably to surviving section controls or explicit trigger buttons.
- **Negative Impact / Technical Debt:** Persistent non-modal popovers that intentionally allow background focus without closing must explicitly set `:close-on-focus-out="false"`.
- **Mitigation Strategy:** Documented `closeOnFocusOut`, `isEventTargetWithinElements`, `hasFocusExitedOverlay`, and `SignOutConfirmModal` `restoreFocus`/`fallbackFocus` props in `packages/ui/README.md`, `packages/ui/index.d.ts`, and `docs/components/index.md`, with regression tests in `packages/ui`, `apps/web`, and `apps/subject-portal`.

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui`, `apps/web`, `apps/subject-portal`, `docs/components/index.md`, `docs/adr/frontend/`, `docs/DOCUMENTATION_INDEX.md`.
- **Verification Plan:** Verified via `pnpm --filter ui build`, `pnpm --filter ui test`, `pnpm --filter web test`, `pnpm --filter subject-portal test`, `pnpm typecheck`, `pnpm lint`, `.NET` `AdrGovernanceTests`, and multi-viewport headless Chromium focus-obscuration and focus-return checks at `390x844`, `1024x768`, and `1280x800`.
