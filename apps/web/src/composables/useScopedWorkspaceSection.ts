import { computed, ref, watch } from "vue";
import * as VueRouter from "vue-router";
import { getActivePinia } from "pinia";
import { useAuthStore } from "../stores/auth";
import { useClinicalScopeStore } from "../stores/clinicalScope";
import {
  getSyncedStudyScope,
  syncActiveStudyScope,
} from "../stores/studyScopeBridge";
import { useToastStore } from "../stores/toasts.js";
import { syncWorkspaceScope } from "../stores/workspaceScope";
import {
  formatScopeForbiddenGuidance,
  isForbiddenScopeError,
} from "../utils/callerScope";

export interface ScopedWorkspaceSectionProps {
  studyCode?: string;
  siteId?: string;
  lockStudy?: boolean;
}

export const scopedWorkspaceSectionProps = {
  studyCode: {
    type: String,
    default: "",
  },
  siteId: {
    type: String,
    default: "",
  },
  lockStudy: {
    type: Boolean,
    default: undefined,
  },
} as const;

export function useScopedWorkspaceSection(
  props: ScopedWorkspaceSectionProps,
  options: {
    onStudyPropChange?: () => void;
    onSitePropChange?: (site: string) => void;
    fallbackErrorTitle: string;
    fallbackErrorMessage: string;
  }
) {
  const authStore = useAuthStore();
  const clinicalStore = useClinicalScopeStore();
  const pinia = getActivePinia();
  const passiveCanvasStudy =
    (pinia?.state.value?.studyCanvas as { studyCode?: string } | undefined)
      ?.studyCode || getSyncedStudyScope(pinia);
  const toasts = useToastStore();
  const route =
    typeof VueRouter.useRoute === "function" ? VueRouter.useRoute() : null;
  const router =
    "useRouter" in VueRouter && typeof VueRouter.useRouter === "function"
      ? VueRouter.useRouter()
      : null;

  const isStudyLocked = computed(() =>
    props.lockStudy === undefined ? Boolean(props.studyCode) : props.lockStudy
  );
  const assignedStudies = computed(() => authStore.assignedStudies || []);
  const assignedSites = computed(() => authStore.assignedSites || []);

  const studyInput = ref(
    props.studyCode ||
      clinicalStore.activeStudyId ||
      passiveCanvasStudy ||
      (assignedStudies.value.length ? assignedStudies.value[0] : "")
  );
  const siteInput = ref(
    props.siteId ||
      clinicalStore.activeSiteId ||
      (assignedSites.value.length ? assignedSites.value[0] : "")
  );
  const newSiteId = ref(siteInput.value);

  const loading = ref(false);
  const loaded = ref(false);
  const saving = ref(false);
  const loadError = ref("");
  const scopeGuidance = ref("");

  watch(
    () => props.studyCode,
    (val) => {
      if (!val) return;
      studyInput.value = val;
      options.onStudyPropChange?.();
    }
  );

  watch(
    () => props.siteId,
    (val) => {
      if (val === undefined) return;
      siteInput.value = val;
      if (val) newSiteId.value = val;
      options.onSitePropChange?.(val);
    }
  );

  function syncActiveScope(study?: string, site?: string) {
    if (study) {
      clinicalStore.activeStudyId = study;
      syncActiveStudyScope(study);
    }
    if (site) {
      clinicalStore.activeSiteId = site;
      newSiteId.value = site;
    }
    syncWorkspaceScope({
      ...(study ? { studyId: study } : {}),
      ...(site !== undefined && (site || study) ? { siteId: site } : {}),
      router,
      route,
      syncRouteQuery: !isStudyLocked.value,
    });
  }

  function recordLoadFailure(err: unknown, study?: string, site?: string) {
    loaded.value = false;
    if (isForbiddenScopeError(err)) {
      scopeGuidance.value = formatScopeForbiddenGuidance(err, {
        studyId: study || undefined,
        siteId: site || undefined,
        assignedStudies: assignedStudies.value,
        assignedSites: assignedSites.value,
        hasAllStudiesScope: authStore.hasAllStudiesScope,
      });
      return;
    }
    loadError.value =
      err instanceof Error ? err.message : options.fallbackErrorMessage;
    toasts.apiError(options.fallbackErrorTitle, err);
  }

  return {
    authStore,
    clinicalStore,
    toasts,
    isStudyLocked,
    assignedStudies,
    assignedSites,
    studyInput,
    siteInput,
    newSiteId,
    loading,
    loaded,
    saving,
    loadError,
    scopeGuidance,
    syncActiveScope,
    recordLoadFailure,
  };
}

export function formatIsoDateShort(iso?: string | null): string {
  if (!iso) return "";
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? iso : d.toISOString().slice(0, 10);
}
