import type { Ref } from "vue";
import type {
  RouteLocationNormalized,
  RouteLocationNormalizedLoaded,
  Router,
} from "vue-router";
import type { EcrfForm } from "../../api/ecrfFormsApi";
import {
  collectionInstanceId,
  observationNodeRef,
  parseNodeRef,
} from "../../canvas/nodeRef";
import { hasActiveModalFocusTrap, useSignOutGuard } from "ui";
import { useUnsavedNavigationGuard } from "../useUnsavedNavigationGuard";
import { hasUserScopedDrafts } from "../../utils/userScopedStorage.js";
import { single } from "./canvasQueryTypes";
import type { CanvasRouteState, StudyCanvasStore } from "./useCanvasRouteState";

const UNSAVED_FORM_CONFIRM_MESSAGE =
  "You have unsaved eCRF draft changes. Are you sure you want to leave?";
const UNSAVED_OBSERVATION_CONFIRM_MESSAGE =
  "You have an unsaved observation correction. Leave without saving?";

export interface ActiveWorkspacesAuthStore {
  logout: () => Promise<unknown>;
}

export interface UseCanvasWorkspaceGuardsOptions {
  route: RouteLocationNormalizedLoaded;
  router: Router;
  authStore: ActiveWorkspacesAuthStore;
  canvas: StudyCanvasStore;
  state: CanvasRouteState;
  inAppShell: boolean;
  paletteOpen: Ref<boolean>;
  loadedForm: Ref<EcrfForm | null>;
  formWorkspaceDirty: Ref<boolean>;
  observationWorkspaceDirty: Ref<boolean>;
  observationViewRef: Ref<{ discardCorrection?: () => void } | null>;
}

function isSameNewFormQuery(
  to: RouteLocationNormalized,
  state: CanvasRouteState
): boolean {
  if (!state.isNewForm.value) return false;
  return (
    single(to.query.spec).trim() === state.initialSpecId.value &&
    single(to.query.visit).trim() === state.initialVisitId.value &&
    single(to.query.participant).trim() === state.rawParticipantQuery.value
  );
}

function leavesActiveFormRoute(
  to: RouteLocationNormalized,
  state: CanvasRouteState,
  loadedForm: Ref<EcrfForm | null>
): boolean {
  const nextStudyCode = single(to.params.studyCode).trim();
  if (!nextStudyCode || nextStudyCode !== state.studyCode.value) return true;
  if (parseNodeRef(to.query.proposal)?.kind === "proposal") return true;
  if (observationNodeRef(to.query.observation)) return true;

  const nextFormQuery = single(to.query.form).trim();
  if (nextFormQuery === "new") return !isSameNewFormQuery(to, state);
  const nextFormId = collectionInstanceId(nextFormQuery);
  if (!nextFormId) return true;
  const currentFormId = loadedForm.value?.form_id || state.openFormId.value;
  return Boolean(currentFormId && nextFormId !== currentFormId);
}

function leavesActiveObservationRoute(
  to: RouteLocationNormalized,
  state: CanvasRouteState
): boolean {
  if (!state.openObservationRef.value) return false;
  const nextStudyCode = single(to.params.studyCode).trim();
  if (!nextStudyCode || nextStudyCode !== state.studyCode.value) return true;
  if (parseNodeRef(to.query.proposal)?.kind === "proposal") return true;
  return (
    observationNodeRef(single(to.query.observation)) !==
    state.openObservationRef.value
  );
}

export function useCanvasWorkspaceGuards(
  options: UseCanvasWorkspaceGuardsOptions
) {
  const {
    route,
    router,
    authStore,
    canvas,
    state,
    inAppShell,
    paletteOpen,
    loadedForm,
    formWorkspaceDirty,
    observationWorkspaceDirty,
    observationViewRef,
  } = options;

  const signOutGuard = useSignOutGuard({
    hasExternalDrafts: () => hasUserScopedDrafts(),
    onConfirmSignOut: async () => {
      await authStore.logout();
      if (
        router &&
        typeof router.replace === "function" &&
        route?.path !== "/login" &&
        route?.name !== "login"
      ) {
        await router.replace("/login");
      }
    },
  });

  const leavesForm = (to: RouteLocationNormalized) =>
    leavesActiveFormRoute(to, state, loadedForm);
  const leavesObservation = (to: RouteLocationNormalized) =>
    leavesActiveObservationRoute(to, state);

  useUnsavedNavigationGuard({
    isDirty: () => formWorkspaceDirty.value || observationWorkspaceDirty.value,
    guardSignOut: false,
    dialogCopy: (to, from) => {
      const sameStudyRoute = Boolean(to.name && to.name === from.name);
      if (
        observationWorkspaceDirty.value &&
        (!sameStudyRoute || leavesObservation(to))
      ) {
        return {
          title: "Unsaved Observation Changes",
          message: UNSAVED_OBSERVATION_CONFIRM_MESSAGE,
          confirmLabel: "Leave Without Saving",
          cancelLabel: "Stay on Observation",
        };
      }
      if (formWorkspaceDirty.value && (!sameStudyRoute || leavesForm(to))) {
        return {
          title: "Unsaved Form Changes",
          message: UNSAVED_FORM_CONFIRM_MESSAGE,
          confirmLabel: "Leave Without Saving",
          cancelLabel: "Stay on Form",
        };
      }
      return null;
    },
    shouldPromptOnUpdate: (to) =>
      (observationWorkspaceDirty.value && leavesObservation(to)) ||
      (formWorkspaceDirty.value && leavesForm(to)),
    onConfirmedDiscard: () => {
      if (observationWorkspaceDirty.value) {
        observationViewRef.value?.discardCorrection?.();
        observationWorkspaceDirty.value = false;
      }
    },
  });

  function onGlobalKeydown(event: KeyboardEvent) {
    if (inAppShell) return;
    if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "e") {
      canvas.handleExplainShortcut(event);
      return;
    }
    if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "k") {
      event.preventDefault();
      if (hasActiveModalFocusTrap({ excludeId: "canvas-palette" })) return;
      paletteOpen.value = !paletteOpen.value;
    }
  }

  return {
    onGlobalKeydown,
    isCanvasSignOutConfirmOpen: signOutGuard.isConfirmOpen,
    requestCanvasSignOut: signOutGuard.requestSignOut,
    confirmCanvasSignOut: signOutGuard.confirmSignOut,
    cancelCanvasSignOut: signOutGuard.cancelSignOut,
  };
}
