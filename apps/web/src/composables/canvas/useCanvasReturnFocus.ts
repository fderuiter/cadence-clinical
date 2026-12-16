import { computed, watch, type Ref } from "vue";
import type { RouteLocationNormalizedLoaded } from "vue-router";
import { handoffFocus } from "ui";
import {
  buildZoomOutSelectors,
  captureElementTriggerSelector,
  resolveWorkspaceBranch,
} from "./canvasBranchHelpers";
import type { WorkspaceBranchSnapshot } from "./canvasQueryTypes";
import type { CanvasRouteState } from "./useCanvasRouteState";

export interface UseCanvasReturnFocusOptions {
  route: RouteLocationNormalizedLoaded;
  state: CanvasRouteState;
  isResolvingConductSubject: Ref<boolean>;
  isInspectorScrollPinned: () => boolean;
  isInspectorScrollPinnedForRoute: (fullPath: string) => boolean;
  stopInspectorScrollPin: () => void;
}

export function useCanvasReturnFocus(options: UseCanvasReturnFocusOptions) {
  const {
    route,
    state,
    isResolvingConductSubject,
    isInspectorScrollPinned,
    isInspectorScrollPinnedForRoute,
    stopInspectorScrollPin,
  } = options;

  const workspaceBranch = computed<WorkspaceBranchSnapshot>(() =>
    resolveWorkspaceBranch(state, isResolvingConductSubject.value)
  );

  const savedBranchTriggers = new Map<string, string>();
  let returnFocusObserver: MutationObserver | null = null;
  let returnFocusTimer: ReturnType<typeof setTimeout> | null = null;

  function stopReturnFocusObserver() {
    if (returnFocusObserver) {
      returnFocusObserver.disconnect();
      returnFocusObserver = null;
    }
    if (returnFocusTimer) {
      clearTimeout(returnFocusTimer);
      returnFocusTimer = null;
    }
  }

  function onWorkspaceInteractionCapture(event: Event) {
    if (
      event.type === "keydown" &&
      event instanceof KeyboardEvent &&
      event.key !== "Enter" &&
      event.key !== " "
    ) {
      return;
    }
    const target = event.target instanceof Element ? event.target : null;
    const selector = captureElementTriggerSelector(target);
    if (selector) {
      savedBranchTriggers.set(workspaceBranch.value.groupKey, selector);
    }
  }

  function observeDeferredReturnFocus(
    focused: HTMLElement,
    returnSelectors: string[]
  ) {
    const workspace = document.getElementById("canvas-workspace");
    if (!workspace || typeof MutationObserver === "undefined") return;
    returnFocusObserver = new MutationObserver(() => {
      if (document.activeElement !== focused) {
        stopReturnFocusObserver();
        return;
      }
      for (const sel of returnSelectors) {
        const candidate = document.querySelector<HTMLElement>(sel);
        if (candidate && !candidate.hasAttribute("disabled")) {
          stopReturnFocusObserver();
          void handoffFocus(candidate, { awaitNextTick: false });
          return;
        }
      }
    });
    returnFocusObserver.observe(workspace, { childList: true, subtree: true });
    returnFocusTimer = setTimeout(() => stopReturnFocusObserver(), 1500);
  }

  watch(
    workspaceBranch,
    (next, prev) => {
      if (!prev || next.key === prev.key) return;
      stopReturnFocusObserver();
      if (isInspectorScrollPinnedForRoute(route.fullPath)) return;
      if (isInspectorScrollPinned()) stopInspectorScrollPin();

      if (typeof document !== "undefined") {
        const activeSelector = captureElementTriggerSelector(
          document.activeElement
        );
        if (activeSelector) {
          savedBranchTriggers.set(prev.groupKey, activeSelector);
        }
      }

      if (
        prev.groupKey === next.groupKey &&
        prev.isNewForm &&
        Boolean(next.formId)
      ) {
        void handoffFocus([
          ...(next.highlightItemId
            ? [`#ecrf-item-${next.highlightItemId}`]
            : []),
          () =>
            document.querySelector<HTMLElement>(
              "#ecrf-form-page input:not([disabled]), #ecrf-form-page select:not([disabled])"
            ),
          "#canvas-form-workspace-title",
        ]);
        return;
      }

      const isZoomOut = next.depth < prev.depth;
      const returnSelectors = isZoomOut
        ? buildZoomOutSelectors(next, prev, savedBranchTriggers)
        : [];

      void (async () => {
        const isPreselectedNewForm =
          !isZoomOut && next.isNewForm && Boolean(next.specId);
        const focused = await handoffFocus(
          [...returnSelectors, ...next.targets],
          isPreselectedNewForm
            ? { scrollIfOffscreen: true, scrollTarget: "#ecrf-form-new" }
            : undefined
        );
        if (
          !isZoomOut ||
          returnSelectors.length === 0 ||
          !focused ||
          typeof document === "undefined"
        ) {
          return;
        }
        const matched = returnSelectors.some(
          (sel) => document.querySelector(sel) === focused
        );
        if (!matched) {
          observeDeferredReturnFocus(focused, returnSelectors);
        }
      })();
    },
    { flush: "sync" }
  );

  return {
    stopReturnFocusObserver,
    onWorkspaceInteractionCapture,
  };
}
