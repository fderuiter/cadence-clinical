import { nextTick, type Ref } from "vue";
import type { RouteLocationNormalizedLoaded } from "vue-router";
import type CanvasInspector from "../../components/canvas/CanvasInspector.vue";

export type CanvasInspectorHandle = InstanceType<typeof CanvasInspector>;

const INSPECTOR_SCROLL_CANCEL_KEYS = new Set([
  "Tab",
  "ArrowUp",
  "ArrowDown",
  "PageUp",
  "PageDown",
  "Home",
  "End",
  " ",
]);

function isDesktopStickyInspector(inspectorEl: HTMLElement): boolean {
  if (typeof window === "undefined" || window.innerWidth <= 960) return false;
  if (typeof window.getComputedStyle !== "function") return false;
  return window.getComputedStyle(inspectorEl).position === "sticky";
}

function focusInspectorHeadingIfUnfocused(inspectorEl: HTMLElement): void {
  const active = document.activeElement;
  if (active && inspectorEl.contains(active)) return;
  const heading =
    inspectorEl.querySelector<HTMLElement>("#canvas-inspector-title") ??
    inspectorEl.querySelector<HTMLElement>("#btn-toggle-inspector");
  heading?.focus?.({ preventScroll: true });
}

export function useInspectorScrollPin(
  route: RouteLocationNormalizedLoaded,
  inspectorRef: Ref<CanvasInspectorHandle | null>,
  syncTopbarHeight: () => void
) {
  let observer: ResizeObserver | null = null;
  let timer: ReturnType<typeof setTimeout> | null = null;
  let raf: number | null = null;
  let pinnedRoutePath = "";
  let pinned = false;

  function onUserInterrupt(event: Event) {
    if (
      event.type === "keydown" &&
      event instanceof KeyboardEvent &&
      !INSPECTOR_SCROLL_CANCEL_KEYS.has(event.key)
    ) {
      return;
    }
    stopInspectorScrollPin();
  }

  function stopInspectorScrollPin() {
    pinned = false;
    pinnedRoutePath = "";
    if (observer) {
      observer.disconnect();
      observer = null;
    }
    if (timer) {
      clearTimeout(timer);
      timer = null;
    }
    if (
      raf !== null &&
      typeof window !== "undefined" &&
      typeof window.cancelAnimationFrame === "function"
    ) {
      window.cancelAnimationFrame(raf);
      raf = null;
    }
    if (typeof window !== "undefined") {
      window.removeEventListener("wheel", onUserInterrupt, true);
      window.removeEventListener("touchmove", onUserInterrupt, true);
      window.removeEventListener("pointerdown", onUserInterrupt, true);
      window.removeEventListener("keydown", onUserInterrupt, true);
    }
  }

  function alignStackedInspectorIntoView(): boolean {
    if (typeof document === "undefined") return false;
    const inspectorEl = document.getElementById("canvas-inspector");
    if (!inspectorEl || isDesktopStickyInspector(inspectorEl)) return false;
    syncTopbarHeight();
    focusInspectorHeadingIfUnfocused(inspectorEl);
    inspectorEl.scrollIntoView?.({ block: "start", behavior: "auto" });
    return true;
  }

  function attachListeners() {
    if (typeof window === "undefined") return;
    window.addEventListener("wheel", onUserInterrupt, {
      capture: true,
      passive: true,
    });
    window.addEventListener("touchmove", onUserInterrupt, {
      capture: true,
      passive: true,
    });
    window.addEventListener("pointerdown", onUserInterrupt, {
      capture: true,
      passive: true,
    });
    window.addEventListener("keydown", onUserInterrupt, true);
    if (typeof window.requestAnimationFrame === "function") {
      raf = window.requestAnimationFrame(() => {
        raf = null;
        if (pinned) alignStackedInspectorIntoView();
      });
    }
  }

  function startInspectorScrollPin() {
    stopInspectorScrollPin();
    pinned = true;
    pinnedRoutePath = route.fullPath;
    attachListeners();
    if (
      typeof ResizeObserver !== "undefined" &&
      typeof document !== "undefined"
    ) {
      observer = new ResizeObserver(() => {
        if (!pinned) return;
        if (!alignStackedInspectorIntoView()) stopInspectorScrollPin();
      });
      const workspaceEl = document.getElementById("canvas-workspace");
      const navigatorEl = document.querySelector(".navigator");
      if (workspaceEl) observer.observe(workspaceEl);
      if (navigatorEl) observer.observe(navigatorEl);
    }
    timer = setTimeout(() => stopInspectorScrollPin(), 1000);
  }

  async function focusAndScrollInspector(focusOptions?: {
    scrollIntoView?: boolean;
  }): Promise<void> {
    inspectorRef.value?.expand();
    await nextTick();
    syncTopbarHeight();
    if (
      focusOptions?.scrollIntoView === false ||
      typeof document === "undefined"
    ) {
      await nextTick();
      return;
    }
    if (!alignStackedInspectorIntoView()) {
      await nextTick();
      return;
    }
    startInspectorScrollPin();
    await nextTick();
    if (pinned) alignStackedInspectorIntoView();
  }

  return {
    focusAndScrollInspector,
    stopInspectorScrollPin,
    isInspectorScrollPinned: () => pinned,
    isInspectorScrollPinnedForRoute: (fullPath: string) =>
      pinned && fullPath === pinnedRoutePath,
    shouldStopOnRouteChange: (nextFullPath: string) =>
      pinned && Boolean(pinnedRoutePath) && nextFullPath !== pinnedRoutePath,
  };
}
