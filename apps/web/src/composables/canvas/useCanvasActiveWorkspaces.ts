import { watch, type Ref } from "vue";
import type { RouteLocationNormalizedLoaded, Router } from "vue-router";
import type { EcrfForm } from "../../api/ecrfFormsApi";
import { kernelApi, type KernelObservation } from "../../api/kernelApi";
import {
  collectionInstanceRef,
  observationNodeRef,
} from "../../canvas/nodeRef";
import { seedNodeSummary } from "../../canvas/nodeResolver";
import { isDemoBuild } from "../../utils/demoMode";
import {
  formatFormLabel,
  participantMatchesActiveSite,
} from "./canvasQueryTypes";
import type { CanvasLocationBuilders } from "./useCanvasNavigation";
import type { CanvasRouteState, StudyCanvasStore } from "./useCanvasRouteState";
import {
  useCanvasWorkspaceGuards,
  type ActiveWorkspacesAuthStore,
} from "./useCanvasWorkspaceGuards";

export type { ActiveWorkspacesAuthStore };

export interface ActiveWorkspacesKnowledgeStore {
  setCanvasEscalationContext: (ctx: Record<string, unknown>) => void;
  clearCanvasEscalationContext: () => void;
}

export interface UseCanvasActiveWorkspacesOptions {
  route: RouteLocationNormalizedLoaded;
  router: Router;
  authStore: ActiveWorkspacesAuthStore;
  knowledgeStore: ActiveWorkspacesKnowledgeStore;
  canvas: StudyCanvasStore;
  state: CanvasRouteState;
  locations: CanvasLocationBuilders;
  inAppShell: boolean;
  paletteOpen: Ref<boolean>;
  loadedForm: Ref<EcrfForm | null>;
  formWorkspaceDirty: Ref<boolean>;
  observationWorkspaceDirty: Ref<boolean>;
  observationViewRef: Ref<{ discardCorrection?: () => void } | null>;
  loadedObservation: Ref<KernelObservation | null>;
  resolvedLineage: Ref<{ siteCode: string; subjectCode: string } | null>;
  resolvedParticipantId: Ref<string>;
}

function seedFormItemSummaries(form: EcrfForm) {
  const loadedRef = collectionInstanceRef(form.form_id);
  if (loadedRef) {
    seedNodeSummary(loadedRef, {
      kind: "collection_instance",
      title: formatFormLabel(form),
      status: form.complete ? "Complete" : "In progress",
    });
  }
  for (const item of form.items ?? []) {
    const obsRef = item.observation_id
      ? observationNodeRef(item.observation_id)
      : null;
    if (obsRef && item.concept) {
      seedNodeSummary(obsRef, {
        kind: "observation",
        code: item.concept,
        title: item.concept,
      });
    }
  }
}

function extractLineageFromSteps(
  steps: Array<{ level: string; mask: unknown; label: string | null }>
): { siteCode: string; subjectCode: string } | null {
  const siteStep = steps.find(
    (s) => s.level === "study_site" && s.mask === null && s.label
  );
  const enrollmentStep = steps.find(
    (s) => s.level === "enrollment" && s.mask === null && s.label
  );
  if (!siteStep?.label && !enrollmentStep?.label) return null;
  return {
    siteCode: siteStep?.label ?? "",
    subjectCode: enrollmentStep?.label ?? "",
  };
}

function resolveEscalationNodeRef(state: CanvasRouteState): string {
  const siteMismatch =
    state.selectedParticipant.value &&
    !participantMatchesActiveSite(
      state.selectedParticipant.value,
      state.siteFilter.value
    );
  return siteMismatch ? "" : state.inspectedNodeText.value || "";
}

function buildEscalationFormFields(
  state: CanvasRouteState,
  loadedForm: Ref<EcrfForm | null>
) {
  return {
    form: state.formQuery.value || "",
    formId: state.openFormId.value || "",
    formSpecId:
      loadedForm.value?.collection_spec_id || state.initialSpecId.value || "",
    isNewForm: state.isNewForm.value,
    observationRef: state.openObservationRef.value || "",
    proposalRef: state.proposalRef.value || "",
  };
}

function buildEscalationSnapshot(
  state: CanvasRouteState,
  loadedForm: Ref<EcrfForm | null>
) {
  return {
    studyCode: state.studyCode.value,
    stage: state.stage.value?.id || "",
    section: state.section.value?.id || "",
    siteCode: state.zoomSite.value || "",
    subjectCode: state.zoomParticipantCode.value || "",
    nodeRef: resolveEscalationNodeRef(state),
    participantNodeRef: state.activeParticipantScopeParam.value || "",
    ...buildEscalationFormFields(state, loadedForm),
  };
}

export function useCanvasActiveWorkspaces(
  options: UseCanvasActiveWorkspacesOptions
) {
  const {
    router,
    knowledgeStore,
    canvas,
    state,
    locations,
    loadedForm,
    formWorkspaceDirty,
    observationWorkspaceDirty,
    loadedObservation,
    resolvedLineage,
    resolvedParticipantId,
  } = options;

  let lineageRequest = 0;

  function bumpLineageRequest() {
    lineageRequest += 1;
  }

  async function resolveEnrollmentLineage(
    enrollmentRef: string
  ): Promise<{ req: number; siteCode: string; subjectCode: string } | null> {
    if (!enrollmentRef || typeof kernelApi.getZoomPath !== "function") {
      return null;
    }
    const req = ++lineageRequest;
    try {
      const steps = await kernelApi.getZoomPath(enrollmentRef);
      if (req !== lineageRequest) return null;
      const lineage = extractLineageFromSteps(steps);
      if (!lineage) return null;
      resolvedLineage.value = lineage;
      return { req, ...lineage };
    } catch {
      return null;
    }
  }

  function onFormLoaded(form: EcrfForm) {
    loadedForm.value = form;
    seedFormItemSummaries(form);
    const formRef =
      state.isNewForm.value && form.form_id
        ? collectionInstanceRef(form.form_id)
        : null;
    if (formRef) {
      const participant = state.activeParticipantNodeText.value || undefined;
      router.replace(
        locations.studyLocation({
          stage: "conduct",
          site: !participant ? state.zoomSite.value || undefined : undefined,
          participant,
          form: formRef,
        })
      );
    }
    if (!state.zoomParticipant.value && form.enrollment_id) {
      void resolveEnrollmentLineage(`enrollment:${form.enrollment_id}`);
    }
  }

  function onFormClosed() {
    formWorkspaceDirty.value = false;
    loadedForm.value = null;
    router.push(locations.formBackLocation.value);
  }

  async function resolveObservationLineage(enrollmentRef: string) {
    const lineage = await resolveEnrollmentLineage(enrollmentRef);
    if (!lineage) return;
    const blockedInDemo =
      isDemoBuild() &&
      state.siteFilter.value &&
      lineage.siteCode &&
      lineage.siteCode !== state.siteFilter.value;
    if (blockedInDemo) {
      resolvedLineage.value = null;
      return;
    }
    if (!lineage.subjectCode || state.zoomParticipant.value) return;
    const participant = await canvas.resolveParticipantByCode(
      lineage.subjectCode
    );
    if (lineage.req === lineageRequest && participant) {
      resolvedParticipantId.value = participant.id;
    }
  }

  async function onObservationLoaded(obs: KernelObservation) {
    loadedObservation.value = obs;
    const targetObsRef = obs.ref || state.openObservationRef.value;
    if (targetObsRef) {
      seedNodeSummary(targetObsRef, {
        kind: "observation",
        code: obs.concept,
        title: obs.concept,
        status: obs.locks?.length ? "Locked" : "Recorded",
      });
    }
    if (!state.zoomParticipant.value && obs.enrollment_ref) {
      await resolveObservationLineage(obs.enrollment_ref);
    }
  }

  const guards = useCanvasWorkspaceGuards(options);

  watch(
    () => buildEscalationSnapshot(state, loadedForm),
    (scopeSnapshot) => {
      knowledgeStore.setCanvasEscalationContext(scopeSnapshot);
    },
    { immediate: true }
  );

  watch(state.openFormId, (id) => {
    if (!id || (loadedForm.value && loadedForm.value.form_id !== id)) {
      loadedForm.value = null;
    }
  });

  watch(state.openObservationRef, (refText) => {
    resolvedParticipantId.value = "";
    bumpLineageRequest();
    if (!refText) {
      observationWorkspaceDirty.value = false;
      loadedObservation.value = null;
    }
  });

  watch([state.hasOpenForm, state.openObservationRef], ([formOpen, obsRef]) => {
    if (!formOpen && !obsRef) {
      resolvedLineage.value = null;
      resolvedParticipantId.value = "";
      bumpLineageRequest();
    }
  });

  return {
    bumpLineageRequest,
    onFormLoaded,
    onFormClosed,
    onObservationLoaded,
    ...guards,
  };
}
