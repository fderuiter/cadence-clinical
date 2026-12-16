import {
  kernelApi,
  type KernelOrganizationSummary,
  type KernelSiteSummary,
  type KernelStudySummary,
} from "../../api/kernelApi";
import { demoRandomToken, isDemoBuild } from "../../utils/demoMode";

export interface StudyCreateAuthStore {
  assignedSiteIds?: string[];
  studyIds: string[];
  assignedStudies?: string[];
  siteIds: string[];
  assignedSites?: string[];
  refresh: (minValiditySeconds?: number) => Promise<unknown>;
}

export function nextStudyIdempotencyKey(): string {
  if (isDemoBuild()) {
    return `study-${demoRandomToken(12, 36, "study-create.idempotency")}`;
  }
  if (typeof globalThis.crypto?.randomUUID === "function") {
    return globalThis.crypto.randomUUID();
  }
  return `study-${demoRandomToken(12, 36, "study-create.idempotency")}`;
}

function appendCaseInsensitiveUnique(list: string[], code: string): string[] {
  if (list.some((item) => item.toUpperCase() === code.toUpperCase())) {
    return list;
  }
  return [...list, code];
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
  const createdCode = created?.code;
  if (createdCode) {
    authStore.studyIds = appendCaseInsensitiveUnique(
      authStore.studyIds,
      createdCode
    );
    if (Array.isArray(authStore.assignedStudies)) {
      authStore.assignedStudies = appendCaseInsensitiveUnique(
        authStore.assignedStudies,
        createdCode
      );
    }
  }
  if (starterSite?.code) {
    authStore.siteIds = appendCaseInsensitiveUnique(
      authStore.siteIds,
      starterSite.code
    );
    if (Array.isArray(authStore.assignedSites)) {
      authStore.assignedSites = appendCaseInsensitiveUnique(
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
  const existingIdx = list.findIndex((s) => s.code === created.code);
  if (existingIdx >= 0) {
    const next = [...list];
    next.splice(existingIdx, 1, created);
    return next;
  }
  return [created, ...list];
}

export async function fetchSponsorOrganizations(): Promise<
  KernelOrganizationSummary[] | null
> {
  if (typeof kernelApi.listOrganizations !== "function") return null;
  try {
    const orgs = await kernelApi.listOrganizations("Sponsor");
    return Array.isArray(orgs)
      ? orgs.filter((o) => !o.kind || o.kind === "Sponsor")
      : [];
  } catch {
    return null;
  }
}

export async function fetchWorkspaceSites(): Promise<KernelSiteSummary[]> {
  if (typeof kernelApi.listSites !== "function") return [];
  try {
    const sites = await kernelApi.listSites();
    return Array.isArray(sites) ? sites : [];
  } catch {
    return [];
  }
}

export function selectDefaultStarterSite(
  sites: KernelSiteSummary[],
  assignedSiteIds: string[]
): KernelSiteSummary | null {
  if (sites.length === 0) return null;
  if (assignedSiteIds.length > 0) {
    const matched = sites.find((site) =>
      assignedSiteIds.some(
        (code) => code.toLowerCase() === site.code.toLowerCase()
      )
    );
    if (matched) return matched;
  }
  return sites[0];
}
