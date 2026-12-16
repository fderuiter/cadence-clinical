import { computed, ref, type ComputedRef } from "vue";
import type {
  LocationQueryRaw,
  RouteLocationNormalizedLoaded,
  Router,
} from "vue-router";
import {
  describeKernelError,
  kernelApi,
  type KernelOrganizationSummary,
  type KernelSiteSummary,
  type KernelStudySummary,
} from "../../api/kernelApi";
import type { StudyQuery } from "./canvasQueryTypes";
import { useCreateStudyForm } from "./useCreateStudyForm";
import {
  fetchSponsorOrganizations,
  fetchWorkspaceSites,
  selectDefaultStarterSite,
  type StudyCreateAuthStore,
} from "./useStudyDirectoryHelpers";

export interface UseStudyDirectoryOptions {
  route: RouteLocationNormalizedLoaded;
  router: Router;
  authStore: StudyCreateAuthStore;
  studyCode: ComputedRef<string>;
  stageId: ComputedRef<string | undefined>;
  sectionId: ComputedRef<string | undefined>;
  studyLocation: (
    query?: StudyQuery,
    code?: string
  ) => { name: string; params: { studyCode: string }; query: LocationQueryRaw };
}

export function useStudyDirectory(options: UseStudyDirectoryOptions) {
  const { route, router, authStore, studyCode, stageId, sectionId } = options;

  const hasStudyDirectoryService = computed(
    () => typeof kernelApi.listStudies === "function"
  );
  const hasCreateStudyService = computed(
    () => typeof kernelApi.createStudy === "function"
  );
  const hasStudySitesService = computed(
    () => typeof kernelApi.listStudySites === "function"
  );

  const visibleStudies = ref<KernelStudySummary[]>([]);
  const studyDirectoryLoading = ref(false);
  const studyDirectoryError = ref("");
  const sponsorOrganizations = ref<KernelOrganizationSummary[]>([]);
  const workspaceSites = ref<KernelSiteSummary[]>([]);
  const selectedSponsorChoice = ref("__new__");
  const linkSandboxSiteOnCreate = ref(true);

  const defaultStarterSite = computed<KernelSiteSummary | null>(() =>
    selectDefaultStarterSite(
      workspaceSites.value,
      authStore.assignedSiteIds ?? []
    )
  );

  const studyDirectoryStatus = computed(() => {
    if (studyDirectoryLoading.value) return "Loading visible studies…";
    if (studyDirectoryError.value) return "Could not load study directory.";
    const count = visibleStudies.value.length;
    if (count === 0) return "No visible studies in your tenant yet.";
    return count === 1 ? "1 visible study" : `${count} visible studies`;
  });

  async function loadStudyDirectory() {
    if (typeof kernelApi.listStudies !== "function") return;
    studyDirectoryLoading.value = true;
    studyDirectoryError.value = "";
    try {
      visibleStudies.value = await kernelApi.listStudies();
      const autoRedirect =
        route.query.section === "locks" || route.query.section === "exports";
      if (!studyCode.value && autoRedirect && visibleStudies.value.length > 0) {
        await router.replace(
          options.studyLocation(
            { stage: stageId.value, section: sectionId.value },
            visibleStudies.value[0].code
          )
        );
        return;
      }
    } catch (err) {
      studyDirectoryError.value = describeKernelError(err);
    } finally {
      studyDirectoryLoading.value = false;
    }
    const sponsorsOnly = await fetchSponsorOrganizations();
    if (sponsorsOnly) {
      sponsorOrganizations.value = sponsorsOnly;
      if (
        sponsorsOnly.length > 0 &&
        selectedSponsorChoice.value === "__new__"
      ) {
        selectedSponsorChoice.value = sponsorsOnly[0].ref;
      }
    }
    workspaceSites.value = await fetchWorkspaceSites();
  }

  function openStudyByCode(code: string) {
    const clean = code.trim();
    if (clean) {
      router.push(
        options.studyLocation(
          { stage: stageId.value, section: sectionId.value },
          clean
        )
      );
    }
  }

  function openStudyDesign(code: string) {
    const clean = code.trim();
    if (clean) {
      router.push(
        options.studyLocation(
          { stage: "design", section: "protocol-versions" },
          clean
        )
      );
    }
  }

  const createForm = useCreateStudyForm({
    router,
    authStore,
    visibleStudies,
    defaultStarterSite,
    selectedSponsorChoice,
    linkSandboxSiteOnCreate,
    loadStudyDirectory,
    studyLocation: options.studyLocation,
  });

  return {
    hasStudyDirectoryService,
    hasCreateStudyService,
    hasStudySitesService,
    visibleStudies,
    studyDirectoryLoading,
    studyDirectoryError,
    sponsorOrganizations,
    selectedSponsorChoice,
    defaultStarterSite,
    linkSandboxSiteOnCreate,
    studyDirectoryStatus,
    loadStudyDirectory,
    openStudyByCode,
    openStudyDesign,
    ...createForm,
  };
}
