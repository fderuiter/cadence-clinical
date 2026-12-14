<template>
  <div id="section-ecrf" class="dashboard-section active">
    <div class="section-header">
      <h1>{{ $t("ecrf.title") }}</h1>
      <p>
        {{ $t("ecrf.description") }}
      </p>
    </div>

    <EcrfDemoWorkspace
      v-if="demoBuild"
      ref="demoWorkspaceRef"
      @dirty-change="workspaceDirty = $event"
      @panel-dirty-change="formPanelDirty = $event"
      @form-loaded="onFormPanelLoaded"
      @closed="onFormPanelClosed"
    />
    <EcrfLiveWorkspace
      v-else
      :loaded-form-id="loadedFormId"
      :loaded-form-title="loadedFormTitle"
      @dirty-change="onLiveDirtyChange"
      @form-loaded="onFormPanelLoaded"
      @closed="onFormPanelClosed"
    />
  </div>
</template>

<script setup>
import { computed, defineAsyncComponent, ref, watch } from "vue";
import EcrfLiveWorkspace from "./EcrfLiveWorkspace.vue";
import {
  readRouteScopeQuery,
  replaceRouteQueryParams,
  resolveRouteAndRouter,
} from "../composables/useRouteScopeSync";
import { useUnsavedNavigationGuard } from "../composables/useUnsavedNavigationGuard";
import { useClinicalScopeStore } from "../stores/clinicalScope";
import {
  resolveHydratedWorkspaceScope,
  syncWorkspaceScope,
  watchStandaloneScopeStore,
} from "../stores/workspaceScope";
import { useActiveStudyScope } from "../composables/useActiveStudyScope";
import {
  allowUnbackedAction,
  unbackedActionsEnabled,
} from "../utils/unbackedActions.js";

const EcrfDemoWorkspace = defineAsyncComponent(
  () => import("./demo/EcrfDemoWorkspace.vue")
);

const scopeStore = useClinicalScopeStore();
const { route, router } = resolveRouteAndRouter();
const { activeStudyCode, setActiveStudyCode } = useActiveStudyScope();
const demoBuild = unbackedActionsEnabled();

const demoWorkspaceRef = ref(null);
const workspaceDirty = ref(false);
const formPanelDirty = ref(false);
const loadedFormId = ref(null);
const loadedFormTitle = ref("");

function routeQuery(name, targetRoute = route) {
  const value = targetRoute?.query?.[name];
  return typeof value === "string" && value.length > 0 ? value : null;
}

const initialRouteScope = readRouteScopeQuery(route);
const hydratedScope = resolveHydratedWorkspaceScope(route);
if (route && route.query) {
  const hasExplicitRouteScope = Boolean(
    initialRouteScope.studyId ||
    initialRouteScope.siteId ||
    initialRouteScope.subjectId
  );
  if (initialRouteScope.studyId) {
    setActiveStudyCode(initialRouteScope.studyId);
    scopeStore.activeStudyId = initialRouteScope.studyId;
  } else if (
    !scopeStore.activeStudyId &&
    (hydratedScope.studyId || activeStudyCode.value)
  ) {
    scopeStore.activeStudyId = hydratedScope.studyId || activeStudyCode.value;
  }
  if (hasExplicitRouteScope) {
    scopeStore.activeSiteId = initialRouteScope.siteId;
    scopeStore.activeSubjectId = initialRouteScope.subjectId;
  } else if (hydratedScope.siteId && !scopeStore.activeSiteId) {
    scopeStore.activeSiteId = hydratedScope.siteId;
  }
} else if (
  !scopeStore.activeStudyId &&
  (hydratedScope.studyId || activeStudyCode.value)
) {
  scopeStore.activeStudyId = hydratedScope.studyId || activeStudyCode.value;
}
if (scopeStore.activeStudyId || scopeStore.activeSiteId) {
  syncWorkspaceScope({
    ...(scopeStore.activeStudyId ? { studyId: scopeStore.activeStudyId } : {}),
    ...(scopeStore.activeSiteId ? { siteId: scopeStore.activeSiteId } : {}),
  });
}

watch(
  () => [
    route?.query?.studyId,
    route?.query?.siteId,
    route?.query?.site,
    route?.query?.subjectId,
    route?.query?.participant,
  ],
  () => {
    if (!route?.query) return;
    const nextScope = readRouteScopeQuery(route);
    const resolvedStudy = nextScope.studyId || activeStudyCode.value;
    if (nextScope.studyId) {
      setActiveStudyCode(nextScope.studyId);
    }
    if (resolvedStudy !== scopeStore.activeStudyId) {
      scopeStore.activeStudyId = resolvedStudy;
    }
    if (nextScope.siteId !== scopeStore.activeSiteId) {
      scopeStore.activeSiteId = nextScope.siteId;
    }
    if (nextScope.subjectId !== scopeStore.activeSubjectId) {
      scopeStore.activeSubjectId = nextScope.subjectId;
    }
  }
);

watch(activeStudyCode, (next) => {
  if (next && next !== scopeStore.activeStudyId) {
    scopeStore.activeStudyId = next;
  }
});

watchStandaloneScopeStore({
  scopeStore,
  readRouteScope: () => readRouteScopeQuery(route),
  onSync: ({
    studyId: nextStudy,
    siteId: nextSite,
    subjectId,
    prevSubjectId,
  }) => {
    if (nextStudy) setActiveStudyCode(nextStudy);
    const currentRouteSubject = readRouteScopeQuery(route).subjectId;
    const subjectChanged =
      !subjectId ||
      (Boolean(prevSubjectId) && subjectId !== prevSubjectId) ||
      (Boolean(currentRouteSubject) && subjectId !== currentRouteSubject);
    void replaceRouteQueryParams(router, route, {
      studyId: nextStudy || null,
      siteId: nextSite || null,
      subjectId: subjectId || null,
      ...(subjectChanged
        ? {
            enrollmentId: null,
            visitId: null,
            plannedActivityId: null,
            collectionSpecId: null,
            formId: null,
          }
        : {}),
    });
  },
});

watch(
  () => routeQuery("formId"),
  (next) => {
    if (!next) {
      loadedFormId.value = null;
      loadedFormTitle.value = "";
    }
  }
);

function onLiveDirtyChange(next) {
  formPanelDirty.value = next;
  workspaceDirty.value = next;
}

function onFormPanelLoaded(loaded) {
  const nextId = loaded?.form_id || null;
  loadedFormId.value = nextId;
  const baseTitle =
    loaded?.collection_title || loaded?.collection_spec_id || "";
  loadedFormTitle.value =
    baseTitle && loaded?.planned_activity_id
      ? `${baseTitle} · ${loaded.planned_activity_id}`
      : baseTitle;
  if (!nextId || routeQuery("formId") === nextId) return;
  if (typeof router?.replace === "function") {
    void router.replace({
      query: {
        ...(route?.query || {}),
        formId: nextId,
      },
    });
  }
}

function onFormPanelClosed() {
  formPanelDirty.value = false;
  if (!demoBuild) {
    workspaceDirty.value = false;
  }
  loadedFormId.value = null;
  loadedFormTitle.value = "";
  if (
    !routeQuery("formId") &&
    !routeQuery("itemId") &&
    !routeQuery("collectionSpecId") &&
    !routeQuery("plannedActivityId") &&
    !routeQuery("visitId")
  ) {
    return;
  }
  if (typeof router?.replace === "function") {
    const nextQuery = { ...(route?.query || {}) };
    delete nextQuery.formId;
    delete nextQuery.itemId;
    delete nextQuery.collectionSpecId;
    delete nextQuery.plannedActivityId;
    delete nextQuery.visitId;
    void router.replace({ query: nextQuery });
  }
}

useUnsavedNavigationGuard({
  contextLabel: "eCRF form",
  isDirty: workspaceDirty,
  dialogCopy: {
    title: "Unsaved eCRF Changes",
    message:
      "You have unsaved eCRF draft changes. Are you sure you want to leave?",
    confirmLabel: "Leave Without Saving",
    cancelLabel: "Stay on Form",
  },
  shouldPromptOnUpdate: (to, from) => {
    if (!formPanelDirty.value) return false;
    const nextFormId = routeQuery("formId", to);
    const currentFormId =
      loadedFormId.value ?? routeQuery("formId", from ?? route);
    return nextFormId !== currentFormId;
  },
  onConfirmedDiscard: () => {
    formPanelDirty.value = false;
    workspaceDirty.value = false;
  },
});

// Forwarded bindings and unbacked-action guards when demo workspace is absent (ADR-2622, #4827)
const screeningResult = computed(
  () => demoWorkspaceRef.value?.screeningResult ?? null
);
const isReconsentGated = computed(
  () => demoWorkspaceRef.value?.isReconsentGated ?? false
);
const sdvStates = computed(() => demoWorkspaceRef.value?.sdvStates ?? {});

function getSdvKey(fieldId) {
  return demoWorkspaceRef.value?.getSdvKey?.(fieldId) ?? "";
}

function commitChange(...args) {
  if (demoWorkspaceRef.value) {
    return demoWorkspaceRef.value.commitChange(...args);
  }
  allowUnbackedAction("Editing the sample form");
}

function saveChange(...args) {
  return demoWorkspaceRef.value?.saveChange?.(...args);
}

function handleCompleteReconsent(...args) {
  if (demoWorkspaceRef.value) {
    return demoWorkspaceRef.value.handleCompleteReconsent(...args);
  }
  allowUnbackedAction("Recording re-consent");
}

function onSubjectScreen(...args) {
  if (demoWorkspaceRef.value) {
    return demoWorkspaceRef.value.onSubjectScreen(...args);
  }
  return scopeStore.screenSubject();
}

async function submitEcrf() {
  if (demoWorkspaceRef.value) {
    return demoWorkspaceRef.value.submitEcrf();
  }
  allowUnbackedAction("Submitting the sample form");
}

function createQuery(fieldId, msg = null) {
  if (demoWorkspaceRef.value) {
    return demoWorkspaceRef.value.createQuery(fieldId, msg);
  }
  allowUnbackedAction("Raising a query");
}

function respondQuery(fieldId, resp = null) {
  if (demoWorkspaceRef.value) {
    return demoWorkspaceRef.value.respondQuery(fieldId, resp);
  }
  allowUnbackedAction("Answering a query");
}

function closeQuery(fieldId) {
  if (demoWorkspaceRef.value) {
    return demoWorkspaceRef.value.closeQuery(fieldId);
  }
  allowUnbackedAction("Closing a query");
}

function reopenQuery(fieldId) {
  if (demoWorkspaceRef.value) {
    return demoWorkspaceRef.value.reopenQuery(fieldId);
  }
  allowUnbackedAction("Reopening a query");
}

defineExpose({
  screeningResult,
  isReconsentGated,
  sdvStates,
  getSdvKey,
  commitChange,
  saveChange,
  handleCompleteReconsent,
  onSubjectScreen,
  submitEcrf,
  createQuery,
  respondQuery,
  closeQuery,
  reopenQuery,
});
</script>
