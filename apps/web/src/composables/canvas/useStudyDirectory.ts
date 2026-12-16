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
import { demoRandomToken, isDemoBuild } from "../../utils/demoMode";
import type { StudyQuery } from "./canvasQueryTypes";

export interface StudyCreateAuthStore {
  assignedSiteIds?: string[];
  studyIds: string[];
  assignedStudies?: string[];
  siteIds: string[];
  assignedSites?: string[];
  refresh: (minValiditySeconds?: number) => Promise<unknown>;
}

export function nextStudyIdempotencyKey(): string {
  if (!isDemoBuild() && typeof globalThis.crypto?.randomUUID === "function") {
    return globalThis.crypto.randomUUID();
  }
  return `study-${demoRandomToken(12, 36, "study-create.idempotency")}`;
}

function appendUniqueCode(list: string[], code: string): string[] {
  return list.some((item) => item.toUpperCase() === code.toUpperCase())
    ? list
    : [...list, code];
}

export async function syncAuthStoreAfterStudyCreate(
  authStore: StudyCreateAuthStore,
  created: KernelStudySummary | null,
  starterSite: KernelSiteSummary | null
): Promise<void> {
  try {
    await authStore.refresh(-1);
  } catch {
    // Non-OIDC test sessions continue with the existing in-memory session.
  }
  if (created?.code) {
    authStore.studyIds = appendUniqueCode(authStore.studyIds, created.code);
    if (Array.isArray(authStore.assignedStudies)) {
      authStore.assignedStudies = appendUniqueCode(
        authStore.assignedStudies,
        created.code
      );
    }
  }
  if (starterSite?.code) {
    authStore.siteIds = appendUniqueCode(authStore.siteIds, starterSite.code);
    if (Array.isArray(authStore.assignedSites)) {
      authStore.assignedSites = appendUniqueCode(
        authStore.assignedSites,
        starterSite.code
      );
    }
  }
}

export function upsertVisibleStudy(
  list: KernelStudySummary[],
  created: KernelStudySummary
): KernelStudySummary[] {
  const idx = list.findIndex((s) => s.code === created.code);
  if (idx < 0) return [created, ...list];
  const next = [...list];
  next.splice(idx, 1, created);
  return next;
}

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

  const defaultStarterSite = computed<KernelSiteSummary | null>(() => {
    const sites = workspaceSites.value;
    if (sites.length === 0) return null;
    const assigned = authStore.assignedSiteIds ?? [];
    if (assigned.length > 0) {
      const matched = sites.find((site) =>
        assigned.some((code) => code.toLowerCase() === site.code.toLowerCase())
      );
      if (matched) return matched;
    }
    return sites[0];
  });

  const studyDirectoryStatus = computed(() => {
    if (studyDirectoryLoading.value) return "Loading visible studies…";
    if (studyDirectoryError.value) return "Could not load study directory.";
    const count = visibleStudies.value.length;
    if (count === 0) return "No visible studies in your tenant yet.";
    return count === 1 ? "1 visible study" : `${count} visible studies`;
  });

  async function loadSponsorOrganizations() {
    if (typeof kernelApi.listOrganizations !== "function") return;
    try {
      const orgs = await kernelApi.listOrganizations("Sponsor");
      const sponsors = Array.isArray(orgs)
        ? orgs.filter((o) => !o.kind || o.kind === "Sponsor")
        : [];
      sponsorOrganizations.value = sponsors;
      if (sponsors.length > 0 && selectedSponsorChoice.value === "__new__") {
        selectedSponsorChoice.value = sponsors[0].ref;
      }
    } catch {
      // Sponsor lookup is optional for study creation.
    }
  }

  async function loadWorkspaceSites() {
    if (typeof kernelApi.listSites !== "function") return;
    try {
      const sites = await kernelApi.listSites();
      workspaceSites.value = Array.isArray(sites) ? sites : [];
    } catch {
      workspaceSites.value = [];
    }
  }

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
    await loadSponsorOrganizations();
    await loadWorkspaceSites();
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
    studyLocation: options.studyLocation,
  };
}
