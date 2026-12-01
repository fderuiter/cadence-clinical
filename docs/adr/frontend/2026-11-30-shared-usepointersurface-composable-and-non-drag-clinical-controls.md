# ADR-FRONTEND-20261130-shared-usepointersurface-composable-and-non-drag-clinical-controls: Shared usePointerSurface composable and non-drag clinical controls

- **Status:** Accepted
- **Date:** 2026-11-30
- **Authors:** @fderuiter
- **Deciders:** @fderuiter

---

## 1. Context & Problem Statement

Clinical coordinator workspaces (`apps/web`) and shared clinical UI components (`packages/ui`) previously combined mouse-only interaction listeners, drag-only controls, and overly aggressive touch CSS policies across six regulated workflows:

1. eTMF artifact taxonomy editing (`DocumentGrid.vue`, `useDocumentGridState.js`) gated inline reclassification behind `@dblclick`, leaving tablet and touch coordinators unable to open `<select aria-label="Reclassify DIA TMF taxonomy">`.
2. Regulated image inspection (`MediaPlayer.vue`, `MediaPreviewModal.vue`) bound mouse-only `mousedown` / `mousemove` / `mouseup` listeners with horizontal-only pan buttons, bypassed `MediaPlayer` for `image/*` previews in `MediaPreviewModal.vue`, and kept a side-by-side `320px` `.metadata-sidebar` below `768px` that crushed `.viewer-workspace` on mobile screens.
3. Schedule of Activities bulk editing (`SoAMatrixEditor.vue`) applied static `touch-action: none` and `@pointerdown.prevent` with unconditional `setPointerCapture`, freezing single-finger two-axis scrolling at `0px` on `/digitization`.
4. DICOM multi-planar reconstruction (`DicomMprViewer.vue`) bound `@touchstart.prevent`, `@touchmove.prevent`, and `@touchend.prevent` across all three `380x380` canvases while `OncologyCalipers.vue` offered zero non-dragging button or keyboard controls to place and adjust calibrated lesion calipers.
5. Five slide-over drawers (`TicketDetailDrawer.vue`, `EhrReconciliationDrawer.vue`, `ShareDrawer.vue`, and the metadata and audit drawers in `DocumentManagerView.vue`) plus `MdrView.vue` declared `touch-action: pan-y` on scroll ancestors, blocking horizontal panning inside descendant containers such as `.json-viewer` and preventing 200% browser pinch-zoom.
6. Anatomical symptom pin entry (`BodyMapWidget.vue`) bound `@keydown.enter` directly to pointer `clientX` / `clientY` math, emitting `NaN%` coordinates on keyboard activation.

This ADR establishes a shared `usePointerSurface` composable in `packages/ui`, non-dragging single-tap and keyboard clinical controls, and static ESLint plus coarse-pointer Playwright guardrails to satisfy `PRD-SYS-001`, `ADR-2309`, WCAG 2.2 SC 2.5.7 (Dragging Movements), and WCAG 2.2 SC 2.1.1 (Keyboard).

## 2. Decision Drivers & Constraints

- **WCAG 2.2 SC 2.5.7 & SC 2.1.1 Operability (`PRD-SYS-001`):** Every dragging interaction (caliper drawing, multi-cell SoA range painting, zoomed media panning) must provide an equivalent single-pointer tap/button path and bounded finite keyboard step path without requiring drag gestures.
- **Native Two-Axis Touch Scrolling & 200% Pinch-Zoom:** Idle scroll containers, matrices, MPR navigation canvases, and slide-over drawers must preserve browser-composited scrolling and pinch-zoom instead of trapping touches via `@touch*.prevent`, unconditional `touch-action: none`, or ancestor `touch-action: pan-y`.
- **Coarse-Pointer Target Floor & Zero-Emoji Iconography:** Interactive clinical controls must provide `>= 44px` hit areas on coarse pointers, `tabular-nums` alignment on clinical measurements, and `16px` `1.75px`-stroke `lucide-vue-next` vector icons with WCAG 2.2 SC 2.5.3 compliant labels.
- **Zero External Gesture Dependencies & Desktop Bundle Budget:** Pointer normalization must ship natively in `packages/ui` without third-party gesture libraries while keeping the initial desktop bundle below `256,000` B and preserving clean drag-handle boundaries in `clinical-fields.js` and `CanvasFieldWidget.vue`.

## 3. Options Considered

### Option 1: Shared `usePointerSurface` Composable in `packages/ui` + Mode-Scoped Non-Drag Controls + Static ESLint & Playwright Guardrails (Selected)

- **Overview:** Export `usePointerSurface` from `packages/ui` to centralize Pointer Events normalization (`pointerdown`, `pointermove`, `pointerup`, `pointercancel`, conditional `setPointerCapture` / `releasePointerCapture`), reactive mode-scoped `touch-action` resolution, two-tap anchor/endpoint completion, and bounded finite 1D/2D keyboard step helpers. Upgrade `MediaPlayer.vue` (four-way vector pan controls, keyboard arrow pan, zoomed pointer drag) and route `image/*` in `MediaPreviewModal.vue` through `MediaPlayer` with `< 768px` vertical layout stacking. Replace `@dblclick` in `DocumentGrid.vue` with a `>= 44px` `Edit taxonomy` button and `handoffFocus` restoration; gate SoA pointer capture behind an explicit `Paint Range` mode and two-tap bounds; set `touch-action: pan-y` on `DicomMprViewer.vue` canvases in `POINTER` mode while adding two-tap calipers, `Place at Crosshair`, and `1.0 mm` endpoint nudge controls in `OncologyCalipers.vue`; remove ancestor `touch-action: pan-y` across drawers and `MdrView.vue`; add bounded keyboard cursor math and anatomical region buttons in `BodyMapWidget.vue`; and enforce `custom-vue/no-pointer-scroll-traps` in ESLint alongside coarse-pointer Playwright E2E verification.
- **Pros:**
  - Eliminates duplicated pointer-capture, two-tap, and finite coordinate clamping logic across `packages/ui` and `apps/web`.
  - Restores native two-axis touch scrolling and 200% pinch-zoom across `/digitization`, `/imaging`, `/tickets`, `/documents`, and `/mdr` while keeping initial bundle size minimal.
  - Satisfies `PRD-SYS-001`, WCAG 2.2 SC 2.5.7, SC 2.1.1, SC 2.5.3, and coarse-pointer `>= 44px` target sizing with zero third-party runtime dependencies.
  - Prevents regressions at lint time (`custom-vue/no-pointer-scroll-traps`) and in CI (`pointer-touch-controls.spec.ts`).
- **Cons:**
  - Requires explicit mode toggles (`Paint Range` on SoA matrices, `CALIPER_*` vs `POINTER` on MPR canvases) when switching a touch surface from native scrolling into continuous drag capture.

### Option 2: Per-Component Touch Listeners + Third-Party Gesture Library

- **Overview:** Add a gesture library (such as Hammer.js or `@vueuse/gesture`) and patch custom touch handlers individually inside each Vue view and modal.
- **Pros:**
  - Provides prebuilt gesture recognizers out of the box.
- **Cons:**
  - Increases initial bundle weight, duplicates `touch-action` and keyboard-nudge state across components, risks interfering with native browser pinch-zoom and `ClinicalDrawer` scrolling, and lacks static AST lint enforcement against future `@dblclick` or `touch-action: pan-y` regressions.

## 4. Decision Outcome

- **Chosen Option:** Option 1
- **Justification:** Centralizing Pointer Events lifecycle, mode-scoped `touch-action`, two-tap range/endpoint selection, and bounded finite keyboard step math in `packages/ui`'s `usePointerSurface` satisfies `PRD-SYS-001`, WCAG 2.2 SC 2.5.7, and WCAG 2.2 SC 2.1.1 across all affected clinical surfaces with zero external dependencies and automated lint/E2E enforcement.

## 5. Consequences & Trade-offs

- **Positive Impact:** Full tablet, mobile, keyboard, and desktop parity across `/etmf`, `/digitization`, `/imaging`, `/documents`, `/tickets`, `/mdr`, and eCRF body maps; unbroken horizontal child scrolling and 200% pinch-zoom inside drawers; and deterministic finite coordinates on keyboard and single-tap actions.
- **Negative Impact / Technical Debt:** Components that legitimately require dedicated drag handles (such as `.field-drag-handle` in `CanvasFieldWidget.vue` and `.section-drag-handle` in `FormSectionContainer.vue`) must scope `touch-action: none` strictly to the handle element rather than the scroll container.
- **Mitigation Strategy:** Enforced via `custom-vue/no-pointer-scroll-traps`, `design_system_harmony.test.js`, `ui_consumer_reachability.test.js`, and multi-viewport coarse-pointer Playwright tests (`390x844`, `768x1024`, `1024x768`).

## 6. Implementation & Verification

- **Affected Repositories / Services:** `packages/ui` (`src/composables/usePointerSurface.js`, `src/components/MediaPlayer.vue`, `src/index.js`, `index.d.ts`, `README.md`, `tests/`), `apps/web` (`DocumentGrid.vue`, `useDocumentGridState.js`, `documentGrid.css`, `SoAMatrixEditor.vue`, `DicomMprViewer.vue`, `OncologyCalipers.vue`, `ImagingView.vue`, `MediaPreviewModal.vue`, `TicketDetailDrawer.vue`, `EhrReconciliationDrawer.vue`, `ShareDrawer.vue`, `DocumentManagerView.vue`, `MdrView.vue`, `BodyMapWidget.vue`, `tests/`), and `scripts/eslint/rules/no-pointer-scroll-traps.mjs`.
- **Verification Plan:** Verified via `packages/ui/tests/usePointerSurface.test.js`, `packages/ui/tests/design_system_harmony.test.js`, `packages/ui/tests/ui_consumer_reachability.test.js`, `apps/web` Vitest suites, `node scripts/run-cli.js check eslint`, `node scripts/run-cli.js check adrs`, and `apps/web/tests/e2e/pointer-touch-controls.spec.ts` across `390x844`, `768x1024`, and `1024x768`.
