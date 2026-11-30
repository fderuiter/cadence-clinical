import {
  computed,
  getCurrentInstance,
  getCurrentScope,
  isRef,
  onMounted,
  onScopeDispose,
  ref,
  shallowRef,
  unref,
  watch,
} from "vue";

export const SPLIT_WORKSPACE_COMPACT_BREAKPOINT = 1280;
export const SPLIT_WORKSPACE_SHEET_BREAKPOINT = 640;

function resolvePositiveBreakpoint(source, fallback) {
  const raw = typeof source === "function" ? source() : unref(source);
  return typeof raw === "number" && Number.isFinite(raw) && raw > 0
    ? raw
    : fallback;
}

function resolveInteractiveTrigger(eventOrEl) {
  if (typeof HTMLElement !== "undefined" && eventOrEl instanceof HTMLElement) {
    return eventOrEl;
  }
  if (eventOrEl && typeof eventOrEl === "object") {
    if (
      typeof HTMLElement !== "undefined" &&
      eventOrEl.currentTarget instanceof HTMLElement
    ) {
      return eventOrEl.currentTarget;
    }
    if (
      typeof HTMLElement !== "undefined" &&
      eventOrEl.target instanceof HTMLElement
    ) {
      const interactive = eventOrEl.target.closest(
        "button, [role='button'], [role='treeitem'], [role='tab'], a[href], input, select, textarea, [tabindex]"
      );
      return interactive instanceof HTMLElement
        ? interactive
        : eventOrEl.target;
    }
  }
  if (
    typeof document !== "undefined" &&
    typeof HTMLElement !== "undefined" &&
    document.activeElement instanceof HTMLElement &&
    document.activeElement !== document.body &&
    document.activeElement !== document.documentElement
  ) {
    return document.activeElement;
  }
  return null;
}

function subscribeMediaQuery(mql, listener) {
  if (!mql) return () => {};
  if (typeof mql.addEventListener === "function") {
    mql.addEventListener("change", listener);
    return () => {
      if (typeof mql.removeEventListener === "function") {
        mql.removeEventListener("change", listener);
      }
    };
  }
  if (typeof mql.addListener === "function") {
    mql.addListener(listener);
    return () => {
      if (typeof mql.removeListener === "function") {
        mql.removeListener(listener);
      }
    };
  }
  return () => {};
}

export function useResponsiveSplitWorkspace(options = {}) {
  const resolveCompactBreakpoint = () =>
    resolvePositiveBreakpoint(
      options.compactBreakpoint,
      SPLIT_WORKSPACE_COMPACT_BREAKPOINT
    );
  const resolveSheetBreakpoint = () =>
    resolvePositiveBreakpoint(
      options.sheetBreakpoint,
      SPLIT_WORKSPACE_SHEET_BREAKPOINT
    );

  const evaluateQuery = (query, maxWidthPx, inclusive) => {
    if (typeof window === "undefined") return false;
    if (typeof window.matchMedia === "function") {
      const mql = window.matchMedia(query);
      if (mql && typeof mql.matches === "boolean") {
        return mql.matches;
      }
    }
    if (typeof window.innerWidth === "number") {
      return inclusive
        ? window.innerWidth <= maxWidthPx
        : window.innerWidth < maxWidthPx;
    }
    return false;
  };

  const evaluateCompact = () => {
    const bp = resolveCompactBreakpoint();
    return evaluateQuery(`(max-width: ${bp - 1}px)`, bp, false);
  };
  const evaluateSheet = () => {
    const bp = resolveSheetBreakpoint();
    return evaluateQuery(`(max-width: ${bp}px)`, bp, true);
  };

  const isCompact = ref(evaluateCompact());
  const isMobileSheet = ref(evaluateSheet());
  const isDetailOpen = ref(Boolean(options.initialOpen));
  const activeTriggerEl = shallowRef(null);

  const presentationMode = computed(() => {
    if (!isCompact.value) return "inline";
    return isMobileSheet.value ? "sheet" : "drawer";
  });

  const syncViewport = () => {
    const wasCompact = isCompact.value;
    const prevMode = presentationMode.value;
    const nextCompact = evaluateCompact();
    const nextSheet = evaluateSheet();

    isCompact.value = nextCompact;
    isMobileSheet.value = nextSheet;

    if (wasCompact && !nextCompact && isDetailOpen.value) {
      isDetailOpen.value = false;
    }

    const nextMode = presentationMode.value;
    if (prevMode !== nextMode && typeof options.onModeChange === "function") {
      options.onModeChange(nextMode);
    }
  };

  const captureTrigger = (eventOrEl) => {
    const resolved = resolveInteractiveTrigger(eventOrEl);
    if (resolved) {
      activeTriggerEl.value = resolved;
    }
    return activeTriggerEl.value;
  };

  const openDetail = (eventOrEl) => {
    captureTrigger(eventOrEl);
    isDetailOpen.value = true;
  };

  const closeDetail = () => {
    isDetailOpen.value = false;
  };

  const toggleDetail = (next, eventOrEl) => {
    const targetOpen = typeof next === "boolean" ? next : !isDetailOpen.value;
    if (targetOpen) {
      openDetail(eventOrEl);
    } else {
      closeDetail();
    }
  };

  let mediaCleanupFns = [];
  let resizeCleanupFn = null;
  let watchStopFn = null;
  let attached = false;

  const hasReactiveBreakpoints =
    isRef(options.compactBreakpoint) ||
    typeof options.compactBreakpoint === "function" ||
    isRef(options.sheetBreakpoint) ||
    typeof options.sheetBreakpoint === "function";

  const clearMediaListeners = () => {
    for (const fn of mediaCleanupFns) {
      fn();
    }
    mediaCleanupFns = [];
  };

  const bindMediaListeners = () => {
    clearMediaListeners();
    if (!attached || typeof window === "undefined") return;
    if (typeof window.matchMedia === "function") {
      const compactMql = window.matchMedia(
        `(max-width: ${resolveCompactBreakpoint() - 1}px)`
      );
      const sheetMql = window.matchMedia(
        `(max-width: ${resolveSheetBreakpoint()}px)`
      );
      mediaCleanupFns.push(subscribeMediaQuery(compactMql, syncViewport));
      mediaCleanupFns.push(subscribeMediaQuery(sheetMql, syncViewport));
    }
  };

  const ensureBreakpointWatcher = () => {
    if (!hasReactiveBreakpoints || watchStopFn) return;
    watchStopFn = watch(
      [resolveCompactBreakpoint, resolveSheetBreakpoint],
      () => {
        if (attached) {
          bindMediaListeners();
        }
        syncViewport();
      },
      { flush: "sync" }
    );
  };

  const stop = () => {
    clearMediaListeners();
    if (resizeCleanupFn) {
      resizeCleanupFn();
      resizeCleanupFn = null;
    }
    if (watchStopFn) {
      watchStopFn();
      watchStopFn = null;
    }
    attached = false;
  };

  const attachListeners = () => {
    ensureBreakpointWatcher();
    if (attached || typeof window === "undefined") return;
    attached = true;
    syncViewport();
    bindMediaListeners();

    if (typeof window.addEventListener === "function") {
      window.addEventListener("resize", syncViewport);
      resizeCleanupFn = () => {
        if (typeof window.removeEventListener === "function") {
          window.removeEventListener("resize", syncViewport);
        }
      };
    }
  };

  ensureBreakpointWatcher();

  if (getCurrentScope()) {
    attachListeners();
    onScopeDispose(stop);
  }

  if (getCurrentInstance()) {
    onMounted(() => {
      attachListeners();
      syncViewport();
    });
  }

  return {
    isCompact,
    isMobileSheet,
    presentationMode,
    isDetailOpen,
    activeTriggerEl,
    captureTrigger,
    openDetail,
    closeDetail,
    toggleDetail,
    syncViewport,
    stop,
  };
}
