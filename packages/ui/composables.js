export { use2DGrid } from "./src/composables/use2DGrid.js";
export { useEscapeClose } from "./src/composables/useEscapeClose.js";
export {
  useFloatingPosition,
  useViewportMaxHeight,
} from "./src/composables/useFloatingPosition.js";
export {
  computeFloatingPosition,
  getVisualViewportBounds,
  observeVisualViewport,
} from "./src/utils/floatingGeometry.js";
export {
  getFocusableElements,
  getTopActiveModalContainer,
  hasActiveModalFocusTrap,
  trapTabFocus,
  useFocusTrap,
} from "./src/composables/useFocusTrap.js";
export {
  handoffFocus,
  useInlineFocusHandoff,
} from "./src/composables/useInlineFocusHandoff.js";
export {
  handoffRetryFocus,
  useRetryFocusHandoff,
} from "./src/composables/useRetryFocusHandoff.js";
export {
  flushRegisteredDraftSources,
  flushRegisteredDraftSourcesSync,
  hasRegisteredUnsavedDrafts,
  registerDraftSource,
  resetDraftSourcesForTests,
  useSignOutGuard,
} from "./src/composables/useSignOutGuard.js";
export {
  PREFERS_DARK_MEDIA_QUERY,
  THEME_CHANGE_EVENT,
  THEME_MODES,
  THEME_STORAGE_KEY,
  applyThemeToDocument,
  bootstrapTheme,
  cycleThemePreference,
  detectSystemDarkPreference,
  normalizeThemePreference,
  readStoredThemePreference,
  resolveEffectiveTheme,
  subscribeThemeSync,
  useTheme,
  writeStoredThemePreference,
} from "./src/composables/useTheme.js";
