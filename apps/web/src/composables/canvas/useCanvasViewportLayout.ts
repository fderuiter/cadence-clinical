import {
  computed,
  nextTick,
  ref,
  watch,
  type ComputedRef,
  type Ref,
} from "vue";
import type { RouteLocationNormalizedLoaded } from "vue-router";
import {
  clearCanvasStickyTopbarHeight,
  ensureFocusedElementClearsStickyChrome,
  recordStickyChromePointerDown,
  syncRootStickyChromeOffset,
  updateCanvasStickyTopbarHeight,
} from "../../utils/stickyChromeOffset";
import {
  useInspectorScrollPin,
  type CanvasInspectorHandle,
} from "./useInspectorScrollPin";

export type { CanvasInspectorHandle };

const MEDIUM_CANVAS_MEDIA_QUERY = "(min-width: 961px) and (max-width: 1280px)";

export interface UseCanvasViewportLayoutOptions {
  route: RouteLocationNormalizedLoaded;
  inAppShell: boolean;
  studyCode: ComputedRef<string>;
  hasOpenForm: ComputedRef<boolean>;
  openObservationRef: ComputedRef<string>;
  aiEnabled: Ref<boolean>;
  inspectorRef: Ref<CanvasInspectorHandle | null>;
}

export function useCanvasViewportLayout(
  options: UseCanvasViewportLayoutOptions
) {
  const {
    route,
    inAppShell,
    studyCode,
    hasOpenForm,
    openObservationRef,
    aiEnabled,
    inspectorRef,
  } = options;

  const isMediumCanvasViewport = ref(false);
  const manualNavigatorCollapsed = ref<boolean | null>(null);
  let mediumCanvasMediaList: MediaQueryList | null = null;
  const topbarRef = ref<HTMLElement | null>(null);
  const topbarHeight = ref(45);
  const effectiveTopbarHeight = ref(45);
  let topbarResizeObserver: ResizeObserver | null = null;

  const autoCollapseNavigator = computed(
    () =>
      isMediumCanvasViewport.value &&
      (hasOpenForm.value || Boolean(openObservationRef.value))
  );
  const navigatorCollapsed = computed(
    () => manualNavigatorCollapsed.value ?? autoCollapseNavigator.value
  );

  watch([studyCode, autoCollapseNavigator], () => {
    manualNavigatorCollapsed.value = null;
  });

  function syncMediumCanvasViewport() {
    if (typeof window === "undefined") {
      isMediumCanvasViewport.value = false;
      return;
    }
    if (typeof window.matchMedia === "function") {
      const mql =
        mediumCanvasMediaList ?? window.matchMedia(MEDIUM_CANVAS_MEDIA_QUERY);
      isMediumCanvasViewport.value = Boolean(mql?.matches);
      return;
    }
    isMediumCanvasViewport.value =
      window.innerWidth >= 961 && window.innerWidth <= 1280;
  }

  function toggleNavigator() {
    manualNavigatorCollapsed.value = !navigatorCollapsed.value;
  }

  function syncTopbarHeight() {
    const el = topbarRef.value;
    if (el && typeof el.getBoundingClientRect === "function") {
      const measured = Math.round(el.getBoundingClientRect().height);
      if (measured > 0) topbarHeight.value = measured;
    }
    const synced = updateCanvasStickyTopbarHeight(topbarHeight.value, {
      inAppShell: Boolean(inAppShell),
    });
    effectiveTopbarHeight.value = synced.topbarHeight;
  }

  const scrollPin = useInspectorScrollPin(
    route,
    inspectorRef,
    syncTopbarHeight
  );

  function handleCanvasViewportResize() {
    syncTopbarHeight();
    syncRootStickyChromeOffset();
  }

  function handleStandaloneCanvasFocusIn(event: FocusEvent) {
    const target = event?.target;
    ensureFocusedElementClearsStickyChrome(target);
    if (
      typeof window !== "undefined" &&
      typeof window.requestAnimationFrame === "function"
    ) {
      window.requestAnimationFrame(() => {
        if (
          typeof document !== "undefined" &&
          document.activeElement === target
        ) {
          ensureFocusedElementClearsStickyChrome(target);
        }
      });
    }
  }

  watch(
    () => [route.fullPath, aiEnabled.value] as const,
    ([nextFullPath]) => {
      if (scrollPin.shouldStopOnRouteChange(nextFullPath)) {
        scrollPin.stopInspectorScrollPin();
      }
      void nextTick(() => syncTopbarHeight());
    }
  );

  function mountViewportLayout() {
    syncMediumCanvasViewport();
    if (typeof window !== "undefined") {
      if (typeof window.matchMedia === "function") {
        mediumCanvasMediaList = window.matchMedia(MEDIUM_CANVAS_MEDIA_QUERY);
        if (typeof mediumCanvasMediaList?.addEventListener === "function") {
          mediumCanvasMediaList.addEventListener(
            "change",
            syncMediumCanvasViewport
          );
        } else if (typeof mediumCanvasMediaList?.addListener === "function") {
          mediumCanvasMediaList.addListener(syncMediumCanvasViewport);
        }
      }
      window.addEventListener("resize", syncMediumCanvasViewport);
      window.addEventListener("resize", handleCanvasViewportResize);
    }
    if (!inAppShell && typeof document !== "undefined") {
      document.addEventListener(
        "pointerdown",
        recordStickyChromePointerDown,
        true
      );
      document.addEventListener("focusin", handleStandaloneCanvasFocusIn);
    }
    syncTopbarHeight();
    if (
      typeof ResizeObserver !== "undefined" &&
      topbarRef.value instanceof HTMLElement
    ) {
      topbarResizeObserver = new ResizeObserver(() => syncTopbarHeight());
      topbarResizeObserver.observe(topbarRef.value, { box: "border-box" });
    }
  }

  function unmountViewportLayout() {
    scrollPin.stopInspectorScrollPin();
    if (mediumCanvasMediaList) {
      if (typeof mediumCanvasMediaList.removeEventListener === "function") {
        mediumCanvasMediaList.removeEventListener(
          "change",
          syncMediumCanvasViewport
        );
      } else if (typeof mediumCanvasMediaList.removeListener === "function") {
        mediumCanvasMediaList.removeListener(syncMediumCanvasViewport);
      }
      mediumCanvasMediaList = null;
    }
    if (typeof window !== "undefined") {
      window.removeEventListener("resize", syncMediumCanvasViewport);
      window.removeEventListener("resize", handleCanvasViewportResize);
    }
    if (typeof document !== "undefined") {
      document.removeEventListener(
        "pointerdown",
        recordStickyChromePointerDown,
        true
      );
      document.removeEventListener("focusin", handleStandaloneCanvasFocusIn);
    }
    if (topbarResizeObserver) {
      topbarResizeObserver.disconnect();
      topbarResizeObserver = null;
    }
    clearCanvasStickyTopbarHeight();
  }

  return {
    topbarRef,
    effectiveTopbarHeight,
    navigatorCollapsed,
    toggleNavigator,
    syncTopbarHeight,
    focusAndScrollInspector: scrollPin.focusAndScrollInspector,
    stopInspectorScrollPin: scrollPin.stopInspectorScrollPin,
    isInspectorScrollPinned: scrollPin.isInspectorScrollPinned,
    isInspectorScrollPinnedForRoute: scrollPin.isInspectorScrollPinnedForRoute,
    mountViewportLayout,
    unmountViewportLayout,
  };
}
