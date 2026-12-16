export interface VisualViewportBounds {
  left: number;
  top: number;
  width: number;
  height: number;
  right: number;
  bottom: number;
}

export interface FloatingPositionInput {
  anchorRect?: {
    left?: number;
    top?: number;
    right?: number;
    bottom?: number;
    width?: number;
    height?: number;
  } | null;
  floatingSize?: {
    width?: number;
    height?: number;
  } | null;
  viewport?: Partial<VisualViewportBounds>;
  placement?: "bottom" | "top" | string;
  align?: "start" | "center" | "end" | string;
  offset?: number;
  margin?: number;
  flip?: boolean;
  preferredWidth?: number | null;
  minHeight?: number;
}

export interface FloatingPositionResult {
  left: number;
  top: number;
  maxWidth: number;
  maxHeight: number;
  placement: "bottom" | "top";
}

export function getVisualViewportBounds(): VisualViewportBounds;

export function observeVisualViewport(
  onUpdate: () => void,
  options?: { trackScroll?: boolean }
): () => void;

export function useViewportMaxHeight(options?: {
  shortViewportThreshold?: number;
  shortTopOffset?: number;
  maxTopOffset?: number;
  topOffsetRatio?: number;
  bottomMargin?: number;
  minHeight?: number;
}): {
  maxHeightPx: import("vue").Ref<number | null>;
  maxHeightStyle: import("vue").ComputedRef<{ maxHeight: string } | undefined>;
  syncViewportMaxHeight: () => void;
};

export function computeFloatingPosition(
  options?: FloatingPositionInput
): FloatingPositionResult;

export function useFloatingPosition(
  anchorRef:
    | import("vue").Ref<Element | null | undefined>
    | (() => Element | null | undefined)
    | Element
    | null
    | undefined,
  floatingRef:
    | import("vue").Ref<HTMLElement | null | undefined>
    | (() => HTMLElement | null | undefined),
  options?: {
    isOpen?: import("vue").Ref<boolean> | (() => boolean) | boolean;
    anchorRect?:
      | FloatingPositionInput["anchorRect"]
      | (() => FloatingPositionInput["anchorRect"]);
    placement?:
      import("vue").Ref<string> | (() => string) | "bottom" | "top" | string;
    align?:
      | import("vue").Ref<string>
      | (() => string)
      | "start"
      | "center"
      | "end"
      | string;
    offset?: import("vue").Ref<number> | (() => number) | number;
    margin?: import("vue").Ref<number> | (() => number) | number;
    flip?: import("vue").Ref<boolean> | (() => boolean) | boolean;
    preferredWidth?:
      import("vue").Ref<number | null> | (() => number | null) | number | null;
    minHeight?: import("vue").Ref<number> | (() => number) | number;
  }
): {
  coordinates: import("vue").Ref<FloatingPositionResult>;
  floatingStyle: import("vue").ComputedRef<Record<string, string>>;
  placement: import("vue").ComputedRef<"bottom" | "top">;
  updatePosition: () => FloatingPositionResult;
};

export interface FocusTrapOptions {
  isOpen?: import("vue").Ref<boolean> | (() => boolean) | boolean;
  modal?: import("vue").Ref<boolean> | (() => boolean) | boolean;
  onEscape?: (event: KeyboardEvent) => void;
  escapeDeactivates?: import("vue").Ref<boolean> | (() => boolean) | boolean;
  initialFocus?:
    import("vue").Ref<HTMLElement | null> | (() => HTMLElement | null) | string;
  restoreFocus?:
    | boolean
    | import("vue").Ref<HTMLElement | null>
    | (() => HTMLElement | null)
    | string;
  fallbackFocus?:
    | import("vue").Ref<HTMLElement | null>
    | (() => HTMLElement | null)
    | string
    | null;
}

export function useFocusTrap(
  targetRef: import("vue").Ref<HTMLElement | null> | (() => HTMLElement | null),
  optionsOrIsOpen?:
    FocusTrapOptions | import("vue").Ref<boolean> | (() => boolean) | boolean,
  options?: Omit<FocusTrapOptions, "isOpen">
): {
  activate: () => void;
  deactivate: () => void;
};

export function getFocusableElements(
  container: HTMLElement | null | undefined
): HTMLElement[];

export function getTopActiveModalContainer(): HTMLElement | null;

export function hasActiveModalFocusTrap(options?: {
  excludeId?: string | null;
  excludeElement?: HTMLElement | null;
}): boolean;

export function trapTabFocus(
  event: KeyboardEvent,
  container: HTMLElement | null | undefined
): boolean;

export type InlineFocusCandidate =
  | HTMLElement
  | string
  | import("vue").Ref<HTMLElement | null | undefined>
  | (() =>
      | HTMLElement
      | string
      | Array<HTMLElement | string | null | undefined>
      | null
      | undefined)
  | null
  | undefined;

export interface HandoffFocusOptions {
  container?:
    | HTMLElement
    | import("vue").Ref<HTMLElement | null | undefined>
    | (() => HTMLElement | null | undefined)
    | null;
  fallback?: InlineFocusCandidate | InlineFocusCandidate[];
  scrollIfOffscreen?: boolean;
  preventScroll?: boolean;
  awaitNextTick?: boolean;
  includeDefaultFallbacks?: boolean;
  keepTrigger?: boolean;
  stickyOffset?: number;
  scrollTarget?: InlineFocusCandidate;
}

export function handoffFocus(
  targets: InlineFocusCandidate | InlineFocusCandidate[],
  options?: HandoffFocusOptions
): Promise<HTMLElement | null>;

export interface InlineFocusHandoffOptions {
  isOpen?: import("vue").Ref<boolean> | (() => boolean) | boolean;
  openTarget?: InlineFocusCandidate | InlineFocusCandidate[];
  closeFallback?: InlineFocusCandidate | InlineFocusCandidate[];
  fallback?: InlineFocusCandidate | InlineFocusCandidate[];
  container?:
    | HTMLElement
    | import("vue").Ref<HTMLElement | null | undefined>
    | (() => HTMLElement | null | undefined)
    | null;
  scrollIfOffscreen?: boolean;
  stickyOffset?: number;
  scrollTarget?: InlineFocusCandidate;
}

export interface InlineFocusHandoffControls {
  rememberTrigger: (
    explicitTrigger?: InlineFocusCandidate
  ) => HTMLElement | null;
  restoreTrigger: (
    fallbackTargets?: InlineFocusCandidate | InlineFocusCandidate[],
    options?: HandoffFocusOptions
  ) => Promise<HTMLElement | null>;
  clearTrigger: () => void;
  handoff: (
    targets: InlineFocusCandidate | InlineFocusCandidate[],
    options?: HandoffFocusOptions
  ) => Promise<HTMLElement | null>;
}

export function useInlineFocusHandoff(
  options?: InlineFocusHandoffOptions
): InlineFocusHandoffControls;

export interface HandoffRetryFocusOptions extends HandoffFocusOptions {
  retryScope?: InlineFocusCandidate;
  alertElement?:
    | HTMLElement
    | import("vue").Ref<HTMLElement | null | undefined>
    | (() => HTMLElement | null | undefined)
    | null;
  errorTargets?: InlineFocusCandidate | InlineFocusCandidate[];
  successTargets?: InlineFocusCandidate | InlineFocusCandidate[];
  recoveredTargets?: InlineFocusCandidate | InlineFocusCandidate[];
  isError?: () => boolean;
  hasError?: () => boolean;
}

export type RetryFocusHandoffOptions = HandoffRetryFocusOptions;

export function handoffRetryFocus(
  action?: (() => unknown | Promise<unknown>) | null,
  options?: HandoffRetryFocusOptions
): Promise<HTMLElement | null>;

export interface RetryFocusHandoffControls {
  retryWithFocus: (
    action?: (() => unknown | Promise<unknown>) | null,
    overrideOptions?: HandoffRetryFocusOptions
  ) => Promise<HTMLElement | null>;
}

export function useRetryFocusHandoff(
  defaultOptions?: HandoffRetryFocusOptions
): RetryFocusHandoffControls;

export interface Use2DGridOptions {
  containerRef?: import("vue").Ref<HTMLElement | null>;
  initialRow?: number;
  initialCol?: number;
  onSelectCell?: (rowIndex: number, colIndex: number) => void;
  onEditCell?: (rowIndex: number, colIndex: number) => void;
  onCopyCell?: (rowIndex: number, colIndex: number, extraData?: any) => void;
  onCellAction?: (
    rowIndex: number,
    colIndex: number,
    extraData?: any,
    event?: KeyboardEvent
  ) => boolean | void;
}

export interface Use2DGridReturn {
  containerRef: import("vue").Ref<HTMLElement | null>;
  activeRowIndex: import("vue").Ref<number>;
  activeColIndex: import("vue").Ref<number>;
  isEditing: import("vue").Ref<boolean>;
  isCellActive: (rowIndex: number, colIndex: number) => boolean;
  getCellTabindex: (rowIndex: number, colIndex: number) => 0 | -1;
  selectCell: (rowIndex: number, colIndex: number, focus?: boolean) => void;
  focusActiveCell: () => Promise<void>;
  startEditing: (rowIndex?: number, colIndex?: number) => Promise<void>;
  exitEditing: () => Promise<void>;
  handleCellKeyDown: (
    event: KeyboardEvent,
    rowIndex?: number,
    colIndex?: number,
    extraData?: any
  ) => void;
  clampCoordinates: () => void;
}

export function use2DGrid(
  rowCount:
    | import("vue").Ref<number>
    | import("vue").ComputedRef<number>
    | (() => number)
    | number,
  colCount:
    | import("vue").Ref<number>
    | import("vue").ComputedRef<number>
    | (() => number)
    | number,
  options?: Use2DGridOptions
): Use2DGridReturn;

export function useEscapeClose(
  onCloseCallback: (event: KeyboardEvent) => void,
  options?: {
    isOpen?: import("vue").Ref<boolean> | (() => boolean) | boolean;
    target?: EventTarget | null;
  }
): {
  stop: () => void;
};

export function registerDraftSource(source: {
  flush?: () => void | Promise<void>;
  hasDrafts?: () => boolean;
}): () => void;
export function flushRegisteredDraftSources(): Promise<void>;
export function flushRegisteredDraftSourcesSync(): void;
export function hasRegisteredUnsavedDrafts(): boolean;
export function resetDraftSourcesForTests(): void;
export function useSignOutGuard(options?: {
  onConfirmSignOut?: () => void | Promise<void>;
  flushExternalDrafts?: () => void | Promise<void>;
  hasExternalDrafts?: () => boolean;
}): {
  isConfirmOpen: import("vue").Ref<boolean>;
  isFlushing: import("vue").Ref<boolean>;
  requestSignOut: () => Promise<{ prompted: boolean; signedOut: boolean }>;
  confirmSignOut: () => Promise<void>;
  cancelSignOut: () => void;
};

export type {
  AppliedThemeState,
  ResolvedTheme,
  ThemeControllerOptions,
  ThemePreference,
  ThemeSyncState,
} from "./theme.js";

export const THEME_STORAGE_KEY: "vitepress-theme-appearance";
export const THEME_MODES: readonly ["light", "dark", "auto"];
export const PREFERS_DARK_MEDIA_QUERY: "(prefers-color-scheme: dark)";
export const THEME_CHANGE_EVENT: "cadence:theme-change";

export function normalizeThemePreference(
  rawValue: unknown
): import("./theme.js").ThemePreference;
export function readStoredThemePreference(
  options?: import("./theme.js").ThemeControllerOptions
): import("./theme.js").ThemePreference;
export function writeStoredThemePreference(
  preference: unknown,
  options?: import("./theme.js").ThemeControllerOptions
): import("./theme.js").ThemePreference;
export function detectSystemDarkPreference(win?: Window | null): boolean;
export function resolveEffectiveTheme(
  preference: unknown,
  systemPrefersDark?: boolean
): import("./theme.js").ResolvedTheme;
export function cycleThemePreference(
  currentPreference: unknown
): import("./theme.js").ThemePreference;
export function applyThemeToDocument(
  preference: unknown,
  options?: {
    doc?: Document | null;
    win?: Window | null;
    systemPrefersDark?: boolean;
    emit?: boolean;
  }
): import("./theme.js").AppliedThemeState;
export function bootstrapTheme(
  options?: import("./theme.js").ThemeControllerOptions
): import("./theme.js").AppliedThemeState;
export function subscribeThemeSync(
  onUpdate?: (state: import("./theme.js").ThemeSyncState) => void,
  options?: import("./theme.js").ThemeControllerOptions
): () => void;

export function useTheme(
  options?: import("./theme.js").ThemeControllerOptions
): {
  preference: import("vue").WritableComputedRef<
    import("./theme.js").ThemePreference
  >;
  theme: import("vue").WritableComputedRef<
    import("./theme.js").ThemePreference
  >;
  resolvedTheme: import("vue").ComputedRef<import("./theme.js").ResolvedTheme>;
  isDark: import("vue").ComputedRef<boolean>;
  systemPrefersDark: import("vue").ComputedRef<boolean>;
  modes: readonly ["light", "dark", "auto"];
  setTheme: (nextPreference: unknown) => import("./theme.js").ThemePreference;
  cycleTheme: () => import("./theme.js").ThemePreference;
  syncTheme: () => import("./theme.js").AppliedThemeState;
  stop: () => void;
};
