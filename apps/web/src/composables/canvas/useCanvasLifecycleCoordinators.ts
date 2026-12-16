import { nextTick, onMounted, onUnmounted, type Ref } from "vue";
import type { RouteLocationNormalizedLoaded, Router } from "vue-router";
import { parseNodeRef } from "../../canvas/nodeRef";
import type { ActiveWorkspacesKnowledgeStore } from "./useCanvasActiveWorkspaces";
import type { CanvasRouteState, StudyCanvasStore } from "./useCanvasRouteState";
import type { CanvasInspectorHandle } from "./useCanvasViewportLayout";

export interface UseCanvasLifecycleCoordinatorsOptions {
  route: RouteLocationNormalizedLoaded;
  router: Router;
  canvas: StudyCanvasStore;
  knowledgeStore: ActiveWorkspacesKnowledgeStore;
  state: CanvasRouteState;
  inAppShell: boolean;
  inspectorRef: Ref<CanvasInspectorHandle | null>;
  focusAndScrollInspector: (
    opts: { nodeRef?: string | null; scrollIntoView?: boolean },
    afterExpand?: () => void
  ) => void;
  mountViewportLayout: () => void;
  unmountViewportLayout: () => void;
  stopReturnFocusObserver: () => void;
  onWorkspaceInteractionCapture: (event: Event) => void;
  onGlobalKeydown: (event: KeyboardEvent) => void;
  handleDemoReset: () => void;
}

export function useCanvasLifecycleCoordinators(
  options: UseCanvasLifecycleCoordinatorsOptions
) {
  const {
    route,
    router,
    canvas,
    knowledgeStore,
    state,
    inAppShell,
    inspectorRef,
    focusAndScrollInspector,
    mountViewportLayout,
    unmountViewportLayout,
    stopReturnFocusObserver,
    onWorkspaceInteractionCapture,
    onGlobalKeydown,
    handleDemoReset,
  } = options;

  let unregisterInspectorFocus: (() => void) | null = null;
  let unregisterCanvasExplain: (() => void) | null = null;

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
