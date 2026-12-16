import { watch, type ComputedRef, type Ref } from "vue";
import type {
  LocationQueryRaw,
  RouteLocationNormalizedLoaded,
  Router,
} from "vue-router";
import { syncInstantiatedClinicalScope } from "../../canvas/palette";
import type { SoaContextSnapshot } from "../../components/canvas/soaInspectorContext";
import { participantNodeRef } from "../../stores/studyCanvas";
import { refreshParticipantDetailMutation } from "../../stores/studyCanvasParticipantMutations";
import { syncWorkspaceScope } from "../../stores/workspaceScope";
import type { EcrfForm } from "./canvasQueryTypes";
import { single } from "./canvasQueryTypes";
import { useCanvasInspectorLoaders } from "./useCanvasInspectorLoaders";
import type { CanvasLocationBuilders } from "./useCanvasNavigation";
import type { CanvasRouteState, StudyCanvasStore } from "./useCanvasRouteState";
import type { CanvasInspectorHandle } from "./useCanvasViewportLayout";

const POST_RANDOMIZATION_STATES = [
  "RANDOMIZED",
  "ACTIVE",
  "UNBLINDED",
  "RECONSENT_REQUIRED",
  "COMPLETED",
  "WITHDRAWN",
];

export interface StudyEffectsAuthStore {
  isAuthenticated: boolean;
  isLoggingOut?: boolean;
  sessionExpired?: boolean;
  hasAllStudiesScope?: boolean;
  assignedStudyIds?: string[];
  assignedSiteIds?: string[];
}

export interface UseCanvasStudyEffectsOptions {
  route: RouteLocationNormalizedLoaded;
  router: Router;
  authStore: StudyEffectsAuthStore;
  canvas: StudyCanvasStore;
  state: CanvasRouteState;
  locations: CanvasLocationBuilders;
  loadedForm: Ref<EcrfForm | null>;
  callerAuthKey: ComputedRef<string>;
  inAppShell: boolean;
  paletteOpen: Ref<boolean>;
  inspectorRef: Ref<CanvasInspectorHandle | null>;
  soaSnapshot: Ref<SoaContextSnapshot>;
  focusedSoaCell: Ref<{ visitId: string | null; specId: string | null } | null>;
  isResolvingConductSubject: Ref<boolean>;
  setActiveStudyCode: (code: string) => void;
  loadStudyDirectory: () => Promise<void>;
  resetActiveWorkspaces: () => void;
}

function buildResolvedSubjectLocation(
  locations: CanvasLocationBuilders,
  state: CanvasRouteState,
  code: string,
  subjectCode: string,
  nodeText: string
) {
  if (!nodeText) {
    return locations.studyLocation(
      {
        stage: "conduct",
        section: "participants",
        site: state.siteFilter.value || undefined,
        q: subjectCode,
      },
      code
    );
  }
  return locations.studyLocation(
    {
      stage: "conduct",
      site: state.siteFilter.value || undefined,
      participant: nodeText,
      form: state.formQuery.value || undefined,
      spec: state.initialSpecId.value || undefined,
      visit: state.initialVisitId.value || undefined,
      item: state.highlightItemQuery.value || undefined,
    },
    code
  );
}

export function useCanvasStudyEffects(options: UseCanvasStudyEffectsOptions) {
  const {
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
    soaSnapshot,
    focusedSoaCell,
    isResolvingConductSubject,
    setActiveStudyCode,
    loadStudyDirectory,
    resetActiveWorkspaces,
  } = options;

  const inspectorLoaders = useCanvasInspectorLoaders(options);

  watch(
    [
      state.studyCode,
      () => single(route.query.studyId ?? route.query.study_id).trim(),
    ],
    ([code, queryStudyCode]) => {
      if (!code && queryStudyCode) {
        const nextQuery: LocationQueryRaw = { ...route.query };
        delete nextQuery.studyId;
        delete nextQuery.study_id;
        router.replace({
          name: "study",
          params: { studyCode: queryStudyCode },
          query: nextQuery,
        });
        return;
      }
      resetActiveWorkspaces();
      soaSnapshot.value = { versionRef: "", version: null, soa: null };
      inspectorLoaders.clearSoaDraftSummary();
      focusedSoaCell.value = null;
      canvas.openStudy(code);
      if (code) {
        setActiveStudyCode(code);
      } else {
        void loadStudyDirectory();
      }
    },
    { immediate: true }
  );

  watch(callerAuthKey, (next, prev) => {
    if (prev !== undefined && next !== prev) {
      canvas.clearParticipantAllocationCache();
    }
  });

  watch(
    [
      state.studyCode,
      state.siteFilter,
      state.zoomSite,
      state.zoomParticipantCode,
      () => canvas.studyCode,
    ],
    ([code, site, resolvedZoomSite, participantCode, openCanvasCode], prev) => {
      const prevParticipant = prev?.[3] ?? "";
      if (code && !authStore.isLoggingOut && !authStore.sessionExpired) {
        if (openCanvasCode !== code) canvas.openStudy(code);
        syncWorkspaceScope({
          studyId: code,
          siteId: site || resolvedZoomSite,
          ...(participantCode || prevParticipant
            ? { subjectId: participantCode }
            : {}),
        });
      }
    },
    { immediate: true }
  );

  watch([paletteOpen, state.studyCode], ([open, code]) => {
    if (!inAppShell && open && code) {
      void canvas.ensurePaletteParticipants(code);
    }
  });

  watch(
    [state.studyCode, state.zoomSite, state.zoomParticipantCode],
    ([code, site, subject]) => {
      syncInstantiatedClinicalScope(
        code
          ? {
              activeStudyId: code,
              activeSiteId: site || "",
              activeSubjectId: subject || "",
            }
          : { activeStudyId: "", activeSiteId: "", activeSubjectId: "" }
      );
    },
    { immediate: true }
  );

  function hydrateParticipantIfNeeded(id: string, hydratedIds: Set<string>) {
    if (hydratedIds.has(id)) return;
    hydratedIds.add(id);
    const known = canvas.knownParticipants[id];
    if (!known) {
      void canvas.ensureParticipantById(id);
    } else if (
      known.treatment_group === undefined &&
      POST_RANDOMIZATION_STATES.includes(known.status)
    ) {
      void refreshParticipantDetailMutation(canvas, id);
    }
  }

  watch(
    [
      state.studyCode,
      () =>
        state.recordRef.value
          ? `${state.recordRef.value.kind}:${state.recordRef.value.id}`
          : "",
      () =>
        state.selectedNode.value
          ? `${state.selectedNode.value.kind}:${state.selectedNode.value.id}`
          : "",
      () => loadedForm.value?.participant_id,
      () => state.codeQueryParticipant.value?.id,
      callerAuthKey,
    ],
    ([code, , , formParticipantId, codeParticipantId]) => {
      if (!code) return;
      const hydratedIds = new Set<string>();
      for (const node of [state.recordRef.value, state.selectedNode.value]) {
        if (!node) continue;
        const known = canvas.findKnownParticipant(node);
        if (!known) {
          if (node.kind === "enrollment") {
            void canvas.ensureParticipantByEnrollmentId(node.id);
          } else {
            void canvas.ensureParticipantById(node.id);
          }
        } else {
          hydrateParticipantIfNeeded(known.id, hydratedIds);
        }
      }
      for (const id of [formParticipantId, codeParticipantId]) {
        if (id) hydrateParticipantIfNeeded(id, hydratedIds);
      }
    },
    { immediate: true }
  );

  let conductSubjectSeq = 0;
  watch(
    [state.studyCode, state.conductSubjectQuery],
    async ([code, subjectCode]) => {
      const seq = ++conductSubjectSeq;
      if (!code || !subjectCode) {
        isResolvingConductSubject.value = false;
        return;
      }
      isResolvingConductSubject.value = true;
      try {
        const resolved = await canvas.resolveParticipantByCode(
          subjectCode,
          code
        );
        if (seq !== conductSubjectSeq) return;
        const nodeText = resolved ? participantNodeRef(resolved) : "";
        await router.replace(
          buildResolvedSubjectLocation(
            locations,
            state,
            code,
            subjectCode,
            nodeText
          )
        );
      } finally {
        if (seq === conductSubjectSeq) isResolvingConductSubject.value = false;
      }
    },
    { immediate: true }
  );

  return inspectorLoaders;
}
