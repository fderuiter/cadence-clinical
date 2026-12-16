import { computed, ref, watch, type Ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { useAiAssistance } from "../../ai/aiAssistance";
import type { SoaContextSnapshot } from "../../components/canvas/soaInspectorContext";
import { useActiveStudyScope } from "../useActiveStudyScope";
import { useEntityPeekDrawer } from "../useEntityPeekDrawer";
import { useAuthStore } from "../../stores/auth";
import { useKnowledgeStore } from "../../stores/knowledge.js";
import { useStudyCanvasStore } from "../../stores/studyCanvas";
import { isDemoBuild } from "../../utils/demoMode";
import type { EcrfForm, KernelObservation } from "./canvasQueryTypes";
import { useCanvasActiveWorkspaces } from "./useCanvasActiveWorkspaces";
import { useCanvasLifecycleCoordinators } from "./useCanvasLifecycleCoordinators";
import { useCanvasLocationBuilders } from "./useCanvasLocationBuilders";
import { useCanvasNavigation } from "./useCanvasNavigation";
import { useCanvasReturnFocus } from "./useCanvasReturnFocus";
import { useCanvasRouteState } from "./useCanvasRouteState";
import { useCanvasScopeWatchers } from "./useCanvasScopeWatchers";
import { useCanvasStudyEffects } from "./useCanvasStudyEffects";
import {
  useCanvasViewportLayout,
  type CanvasInspectorHandle,
} from "./useCanvasViewportLayout";
import { useStudyDirectory } from "./useStudyDirectory";

export interface UseStudyCanvasControllerOptions {
  inAppShell: boolean;
  inspectorRef: Ref<CanvasInspectorHandle | null>;
  topbarElRef: Ref<HTMLElement | null>;
  observationViewRef: Ref<{ discardCorrection?: () => void } | null>;
}

export function useStudyCanvasController(
  options: UseStudyCanvasControllerOptions
) {
  const { inAppShell, inspectorRef, topbarElRef, observationViewRef } = options;

  const route = useRoute();
  const router = useRouter();
  const authStore = useAuthStore();
  const knowledgeStore = useKnowledgeStore();
  const canvas = useStudyCanvasStore();
  const { setActiveStudyCode } = useActiveStudyScope();
  const { state: peekDrawerState } = useEntityPeekDrawer();
  const { enabled: aiEnabled, setEnabled: setAiEnabled } = useAiAssistance();

  const paletteOpen = ref(false);
  const typedStudy = ref("");
  const inspectorCollapsed = ref(true);
  const loadedForm = ref<EcrfForm | null>(null);
  const formWorkspaceDirty = ref(false);
  const observationWorkspaceDirty = ref(false);
  const loadedObservation = ref<KernelObservation | null>(null);
  const resolvedLineage = ref<{ siteCode: string; subjectCode: string } | null>(
    null
  );
  const resolvedParticipantId = ref("");
  const isResolvingConductSubject = ref(false);
  const soaSnapshot = ref<SoaContextSnapshot>({
    versionRef: "",
    version: null,
    soa: null,
  });
  const focusedSoaCell = ref<{
    visitId: string | null;
    specId: string | null;
  } | null>(null);

  const state = useCanvasRouteState({
    route,
    authStore,
    canvas,
    loadedForm,
    loadedObservation,
    resolvedLineage,
    resolvedParticipantId,
  });
  const callerAuthKey = state.callerAuthKey;
  const locations = useCanvasLocationBuilders({ state, canvas, loadedForm });
  const layout = useCanvasViewportLayout({
    route,
    inAppShell,
    studyCode: state.studyCode,
    hasOpenForm: state.hasOpenForm,
    openObservationRef: state.openObservationRef,
    aiEnabled,
    inspectorRef,
  });
  watch(
    topbarElRef,
    (el) => {
      layout.topbarRef.value = el;
    },
    { flush: "sync" }
  );

  function openSiteSection(stage: string, section: string, site: string) {
    router.push(
      locations.studyLocation({ stage, section, site: site || undefined })
    );
  }

  const directory = useStudyDirectory({
    route,
    router,
    authStore,
    studyCode: state.studyCode,
    stageId: computed(() => state.stage.value?.id),
    sectionId: computed(() => state.section.value?.id),
    studyLocation: locations.studyLocation,
  });
  const workspaces = useCanvasActiveWorkspaces({
    route,
    router,
    authStore,
    knowledgeStore,
    canvas,
    state,
    locations,
    inAppShell,
    paletteOpen,
    loadedForm,
    formWorkspaceDirty,
    observationWorkspaceDirty,
    observationViewRef,
    loadedObservation,
    resolvedLineage,
    resolvedParticipantId,
  });

  function resetActiveWorkspaces() {
    formWorkspaceDirty.value = false;
    observationWorkspaceDirty.value = false;
    loadedForm.value = null;
    loadedObservation.value = null;
    resolvedLineage.value = null;
    resolvedParticipantId.value = "";
    workspaces.bumpLineageRequest();
  }

  const effects = useCanvasStudyEffects({
    route,
    router,
    authStore,
    canvas,
    state,
    locations,
    loadedForm,
    callerAuthKey,
    inAppShell,
    paletteOpen,
    inspectorRef,
    soaSnapshot,
    focusedSoaCell,
    isResolvingConductSubject,
    setActiveStudyCode,
    loadStudyDirectory: directory.loadStudyDirectory,
    resetActiveWorkspaces,
  });
  const navigation = useCanvasNavigation({
    route,
    router,
    canvas,
    state,
    locations,
    paletteOpen,
    inspectorRef,
    soaSnapshot,
    focusedSoaCell,
    setDirectInspectedVersion: effects.setDirectInspectedVersion,
    awaitActiveVersionLoad: effects.awaitActiveVersionLoad,
  });
  function openTypedStudy() {
    const code = typedStudy.value.trim();
    if (code) router.push(locations.studyLocation({}, code));
  }
  const { handleDemoReset } = useCanvasScopeWatchers({
    route,
    router,
    authStore,
    canvas,
    state,
    locations,
    callerAuthKey,
    loadStudyDirectory: directory.loadStudyDirectory,
    resetActiveWorkspaces,
  });
  const { stopReturnFocusObserver, onWorkspaceInteractionCapture } =
    useCanvasReturnFocus({
      route,
      state,
      isResolvingConductSubject,
      isInspectorScrollPinned: layout.isInspectorScrollPinned,
      isInspectorScrollPinnedForRoute: layout.isInspectorScrollPinnedForRoute,
      stopInspectorScrollPin: layout.stopInspectorScrollPin,
    });
  useCanvasLifecycleCoordinators({
    route,
    router,
    canvas,
    knowledgeStore,
    state,
    inAppShell,
    inspectorRef,
    focusAndScrollInspector: layout.focusAndScrollInspector,
    mountViewportLayout: layout.mountViewportLayout,
    unmountViewportLayout: layout.unmountViewportLayout,
    stopReturnFocusObserver,
    onWorkspaceInteractionCapture,
    onGlobalKeydown: workspaces.onGlobalKeydown,
    handleDemoReset,
  });

  const inspectorRecordLocation = computed(() => {
    const p = state.inspectorContextParticipant.value;
    const openOther =
      !state.isParticipantRecordOpen.value ||
      p !== state.recordParticipant.value ||
      state.hasOpenForm.value ||
      Boolean(state.openObservationRef.value);
    return p && openOther ? locations.recordLocationFor(p) : null;
  });
  const inspectorDataEntryLocation = computed(() => {
    const p = state.inspectorContextParticipant.value;
    return p && !(state.isNewForm.value && p === state.recordParticipant.value)
      ? locations.dataEntryLocationFor(p)
      : null;
  });
  const inspectorHandoffLocation = computed(() =>
    isDemoBuild() && state.inspectorContextParticipant.value
      ? locations.ecrfHandoffLocationFor(
          state.inspectorContextParticipant.value
        )
      : null
  );
  const showPeekDrawer = computed(
    () =>
      !inAppShell &&
      authStore.isAuthenticated &&
      route.name !== "login" &&
      route.path !== "/login" &&
      peekDrawerState.open
  );

  return {
    authStore,
    canvas,
    aiEnabled,
    setAiEnabled,
    paletteOpen,
    typedStudy,
    inspectorCollapsed,
    loadedForm,
    formWorkspaceDirty,
    observationWorkspaceDirty,
    isResolvingConductSubject,
    state,
    locations,
    layout,
    directory,
    workspaces,
    effects,
    navigation: { ...navigation, openTypedStudy },
    openSiteSection,
    inspectorRecordLocation,
    inspectorDataEntryLocation,
    inspectorHandoffLocation,
    showPeekDrawer,
  };
}
