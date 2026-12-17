import { computed, ref, watch, type Ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { useAiAssistance } from "../../ai/aiAssistance";
import type { SoaContextSnapshot } from "../../components/canvas/soaInspectorContext";
import { useActiveStudyScope } from "../useActiveStudyScope";
import { useEntityPeekDrawer } from "../useEntityPeekDrawer";
import { useAuthStore } from "../../stores/auth";
import { useKnowledgeStore } from "../../stores/knowledge.js";
import { useStudyCanvasStore } from "../../stores/studyCanvas";
import { kernelApi } from "../../api/kernelApi";
import { isDemoBuild } from "../../utils/demoMode";
import type {
  CanvasCore,
  EcrfForm,
  KernelObservation,
} from "./canvasQueryTypes";
import { useCanvasActiveWorkspaces } from "./useCanvasActiveWorkspaces";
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

  const core: CanvasCore = {
    route,
    router,
    authStore,
    knowledgeStore,
    canvas,
    inAppShell,
    inspectorRef,
    observationViewRef,
    paletteOpen,
    loadedForm,
    formWorkspaceDirty,
    observationWorkspaceDirty,
    loadedObservation,
    resolvedLineage,
    resolvedParticipantId,
    isResolvingConductSubject,
    soaSnapshot,
    focusedSoaCell,
  };

  const state = useCanvasRouteState(core);
  const locations = useCanvasLocationBuilders(core, state);
  const layout = useCanvasViewportLayout(core, state, aiEnabled);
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

  const hasStudySitesService = computed(
    () => typeof kernelApi.listStudySites === "function"
  );
  const directoryReloadTick = ref(0);
  function reloadStudyDirectory() {
    directoryReloadTick.value += 1;
  }

  const workspaces = useCanvasActiveWorkspaces(core, state, locations);

  function resetActiveWorkspaces() {
    formWorkspaceDirty.value = false;
    observationWorkspaceDirty.value = false;
    loadedForm.value = null;
    loadedObservation.value = null;
    resolvedLineage.value = null;
    resolvedParticipantId.value = "";
    workspaces.bumpLineageRequest();
  }

  const effects = useCanvasStudyEffects(
    core,
    state,
    locations,
    setActiveStudyCode,
    resetActiveWorkspaces
  );
  const navigation = useCanvasNavigation(
    core,
    state,
    locations,
    effects.setDirectInspectedVersion,
    effects.awaitActiveVersionLoad
  );
  function openTypedStudy() {
    const code = typedStudy.value.trim();
    if (code) router.push(locations.studyLocation({}, code));
  }
  const { handleDemoReset } = useCanvasScopeWatchers(
    core,
    state,
    locations,
    reloadStudyDirectory,
    resetActiveWorkspaces
  );
  useCanvasReturnFocus(
    core,
    state,
    layout,
    workspaces.onGlobalKeydown,
    handleDemoReset
  );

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
    inAppShell,
    authStore,
    canvas,
    aiEnabled,
    setAiEnabled,
    paletteOpen,
    setPaletteOpen: (value: boolean) => {
      paletteOpen.value = value;
    },
    typedStudy,
    inspectorCollapsed,
    loadedForm,
    formWorkspaceDirty,
    setFormWorkspaceDirty: (value: boolean) => {
      formWorkspaceDirty.value = value;
    },
    observationWorkspaceDirty,
    setObservationWorkspaceDirty: (value: boolean) => {
      observationWorkspaceDirty.value = value;
    },
    isResolvingConductSubject,
    state,
    locations,
    layout,
    hasStudySitesService,
    directoryReloadTick,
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

export type StudyCanvasController = ReturnType<typeof useStudyCanvasController>;
