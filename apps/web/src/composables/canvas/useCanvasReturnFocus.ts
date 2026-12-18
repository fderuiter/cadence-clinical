import { computed, nextTick, onMounted, onUnmounted, watch } from "vue";
import { handoffFocus } from "ui/composables";
import { parseNodeRef } from "../../canvas/nodeRef";
import {
  buildZoomOutSelectors,
  captureElementTriggerSelector,
  resolveWorkspaceBranch,
} from "./canvasBranchHelpers";
import type { CanvasCore, WorkspaceBranchSnapshot } from "./canvasQueryTypes";
import type { CanvasRouteState } from "./useCanvasRouteState";
import type { useCanvasViewportLayout } from "./useCanvasViewportLayout";

export function useCanvasReturnFocus(
  core: CanvasCore,
  state: CanvasRouteState,
  layout: ReturnType<typeof useCanvasViewportLayout>,
  onGlobalKeydown: (event: KeyboardEvent) => void,
  handleDemoReset: () => void
) {
  const {
    route,
    router,
    canvas,
    knowledgeStore,
    inAppShell,
    inspectorRef,
    isResolvingConductSubject,
  } = core;
  const {
    focusAndScrollInspector,
    mountViewportLayout,
    unmountViewportLayout,
    isInspectorScrollPinned,
    isInspectorScrollPinnedForRoute,
    stopInspectorScrollPin,
  } = layout;

  const workspaceBranch = computed<WorkspaceBranchSnapshot>(() =>
    resolveWorkspaceBranch(state, isResolvingConductSubject.value)
  );

  const savedBranchTriggers = new Map<string, string>();
  let returnFocusObserver: MutationObserver | null = null;
  let returnFocusTimer: ReturnType<typeof setTimeout> | null = null;
  let unregisterInspectorFocus: (() => void) | null = null;
  let unregisterCanvasExplain: (() => void) | null = null;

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

  onMounted(() => {
    unregisterInspectorFocus = canvas.registerInspectorCoordinator(
      async (request) => {
        await focusAndScrollInspector({
          scrollIntoView: request.scrollIntoView,
        });
        if (request.verb) {
          inspectorRef.value?.openVerb?.(request.verb);
        }
      }
    );
    unregisterCanvasExplain = canvas.registerExplainCoordinator(
      (explainOpts) => {
        if (explainOpts?.fromShortcut) return false;
        const targetRef = explainOpts?.targetNodeRef;
        if (targetRef && parseNodeRef(targetRef)) {
          void router
            .push({
              name: "study",
              params: { studyCode: state.studyCode.value },
              query: { ...route.query, node: targetRef },
            })
            .then(() => {
              void nextTick(() => {
                inspectorRef.value?.openExplain?.(explainOpts);
              });
            });
          return true;
        }
        return Boolean(inspectorRef.value?.openExplain?.(explainOpts));
      }
    );
    window.addEventListener("cadence:demo-reset", handleDemoReset);
    document.addEventListener("click", onWorkspaceInteractionCapture, true);
    document.addEventListener("keydown", onWorkspaceInteractionCapture, true);
    if (!inAppShell) {
      document.addEventListener("keydown", onGlobalKeydown);
    }
    mountViewportLayout();
  });

  onUnmounted(() => {
    knowledgeStore.clearCanvasEscalationContext();
    stopReturnFocusObserver();
    unregisterInspectorFocus?.();
    unregisterInspectorFocus = null;
    unregisterCanvasExplain?.();
    unregisterCanvasExplain = null;
    window.removeEventListener("cadence:demo-reset", handleDemoReset);
    document.removeEventListener("click", onWorkspaceInteractionCapture, true);
    document.removeEventListener(
      "keydown",
      onWorkspaceInteractionCapture,
      true
    );
    document.removeEventListener("keydown", onGlobalKeydown);
    unmountViewportLayout();
  });
}
