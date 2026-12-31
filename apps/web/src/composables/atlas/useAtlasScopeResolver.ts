import type {
  KernelSiteSummary,
  KernelStudySummary,
} from "../../api/kernel/studies";
import { isDemoBuild } from "../../utils/demoMode";
import { isUuidLike } from "../../utils/uuidScope";
import { loadAtlasQueries } from "./lazyLoaders";

const isUuid = (value: string | null | undefined): boolean => isUuidLike(value);

const loadKernelStudies = () =>
  isDemoBuild() ? Promise.resolve(null) : import("../../api/kernel/studies");

const SCOPE_CATALOG_STALE_MS = 60_000;

export interface ResolvedAtlasScopeItem {
  key: string;
  displayCode: string;
}

/**
 * Formats a clinical scope identifier for user-facing display, never exposing raw UUIDs.
 */
export function formatClinicalScopeLabel(
  value: string | null | undefined,
  knownDisplayCode?: string | null,
  fallback = "Assigned site"
): string {
  const known = knownDisplayCode?.trim();
  if (known && !isUuid(known)) return known;
  const trimmed = value?.trim() ?? "";
  if (trimmed && !isUuid(trimmed)) return trimmed;
  return fallback;
}

/**
 * Extracts a canonical lowercase UUID from a Clinical Kernel NodeRef string
 * (e.g. "Study:22222222-2222-4222-8222-222222222222@1" -> "22222222-2222-4222-8222-222222222222").
 */
export function extractUuidFromKernelRef(
  refValue: string | null | undefined
): string | null {
  if (!refValue) return null;
  const trimmed = refValue.trim();
  if (!trimmed) return null;
  if (isUuid(trimmed)) return trimmed.toLowerCase();
  const withoutVersion = trimmed.split("@")[0] ?? "";
  const colonIdx = withoutVersion.lastIndexOf(":");
  const candidate =
    colonIdx >= 0 ? withoutVersion.slice(colonIdx + 1) : withoutVersion;
  return isUuid(candidate) ? candidate.toLowerCase() : null;
}

export function useAtlasScopeResolver() {
  const studyCodeByKey = new Map<string, string>();
  const siteCodeByKey = new Map<string, string>();

  function indexStudies(studies: KernelStudySummary[]) {
    for (const study of studies) {
      const key = extractUuidFromKernelRef(study.ref);
      const code = study.code?.trim();
      if (key && code) {
        studyCodeByKey.set(key, code);
      }
    }
  }

  function indexSites(sites: KernelSiteSummary[]) {
    for (const site of sites) {
      const key = extractUuidFromKernelRef(site.ref);
      const code = site.code?.trim();
      if (key && code) {
        siteCodeByKey.set(key, code);
      }
    }
  }

  async function fetchStudyCatalog(): Promise<KernelStudySummary[]> {
    if (isDemoBuild()) return [];
    const [atlas, kernelStudies] = await Promise.all([
      loadAtlasQueries(),
      loadKernelStudies(),
    ]);
    if (!atlas || !kernelStudies) return [];
    const studies = await atlas.atlasQueryClient.fetchQuery({
      queryKey: [atlas.ATLAS_QUERY_KEY_PREFIX, "scope-catalog", "studies"],
      queryFn: () => kernelStudies.kernelStudiesApi.listStudies(),
      staleTime: SCOPE_CATALOG_STALE_MS,
    });
    const list = Array.isArray(studies) ? studies : [];
    indexStudies(list);
    return list;
  }

  async function fetchSiteCatalog(): Promise<KernelSiteSummary[]> {
    if (isDemoBuild()) return [];
    const [atlas, kernelStudies] = await Promise.all([
      loadAtlasQueries(),
      loadKernelStudies(),
    ]);
    if (!atlas || !kernelStudies) return [];
    const sites = await atlas.atlasQueryClient.fetchQuery({
      queryKey: [atlas.ATLAS_QUERY_KEY_PREFIX, "scope-catalog", "sites"],
      queryFn: () => kernelStudies.kernelStudiesApi.listSites(),
      staleTime: SCOPE_CATALOG_STALE_MS,
    });
    const list = Array.isArray(sites) ? sites : [];
    indexSites(list);
    return list;
  }

  async function resolveStudyScope(
    rawInput: string
  ): Promise<ResolvedAtlasScopeItem | null> {
    const trimmed = rawInput.trim();
    if (!trimmed) return null;

    if (isUuid(trimmed)) {
      const key = trimmed.toLowerCase();
      return {
        key,
        displayCode: formatClinicalScopeLabel(
          key,
          studyCodeByKey.get(key),
          "Selected study"
        ),
      };
    }

    const studies = await fetchStudyCatalog();
    const normalized = trimmed.toLowerCase();
    const match = studies.find(
      (item) => item.code?.trim().toLowerCase() === normalized
    );
    const key = extractUuidFromKernelRef(match?.ref);
    if (!key) return null;
    const displayCode = match?.code?.trim() || trimmed;
    studyCodeByKey.set(key, displayCode);
    return { key, displayCode };
  }

  async function resolveSiteScope(
    rawInput: string
  ): Promise<ResolvedAtlasScopeItem | null> {
    const trimmed = rawInput.trim();
    if (!trimmed) return null;

    if (isUuid(trimmed)) {
      const key = trimmed.toLowerCase();
      return {
        key,
        displayCode: formatClinicalScopeLabel(
          key,
          siteCodeByKey.get(key),
          "Selected site"
        ),
      };
    }

    const sites = await fetchSiteCatalog();
    const normalized = trimmed.toLowerCase();
    const match = sites.find(
      (item) => item.code?.trim().toLowerCase() === normalized
    );
    const key = extractUuidFromKernelRef(match?.ref);
    if (!key) return null;
    const displayCode = match?.code?.trim() || trimmed;
    siteCodeByKey.set(key, displayCode);
    return { key, displayCode };
  }

  function resolveStudyDisplayCode(
    rawKeyOrCode: string | null | undefined,
    fallback = "Selected study"
  ): string {
    const trimmed = rawKeyOrCode?.trim() ?? "";
    const cached = isUuidLike(trimmed)
      ? studyCodeByKey.get(trimmed.toLowerCase())
      : undefined;
    return formatClinicalScopeLabel(trimmed, cached, fallback);
  }

  function resolveSiteDisplayCode(
    rawKeyOrCode: string | null | undefined,
    fallback = "Selected site"
  ): string {
    const trimmed = rawKeyOrCode?.trim() ?? "";
    const cached = isUuidLike(trimmed)
      ? siteCodeByKey.get(trimmed.toLowerCase())
      : undefined;
    return formatClinicalScopeLabel(trimmed, cached, fallback);
  }

  async function resolveStudyAndSiteScope(params: {
    study: string;
    site?: string;
    requireSite?: boolean;
    missingStudyGuidance?: string;
    missingSiteGuidance?: string;
  }) {
    const studyRaw = params.study.trim();
    const siteRaw = (params.site ?? "").trim();
    if (!studyRaw) {
      return {
        studyKey: null,
        siteKey: null,
        studyDisplayCode: "",
        siteDisplayCode: resolveSiteDisplayCode(siteRaw),
        guidance:
          params.missingStudyGuidance ||
          "Select an active study in your assigned scope.",
      };
    }
    const resolvedStudy = await resolveStudyScope(studyRaw);
    if (!resolvedStudy) {
      return {
        studyKey: null,
        siteKey: null,
        studyDisplayCode: resolveStudyDisplayCode(studyRaw),
        siteDisplayCode: resolveSiteDisplayCode(siteRaw),
        guidance: `Study "${studyRaw}" could not be resolved to an active Atlas study in your scope.`,
      };
    }
    if (!siteRaw) {
      return {
        studyKey: resolvedStudy.key,
        siteKey: null,
        studyDisplayCode: resolvedStudy.displayCode,
        siteDisplayCode: "",
        guidance: params.requireSite
          ? params.missingSiteGuidance ||
            "Select an assigned site code to continue."
          : "",
      };
    }
    const resolvedSite = await resolveSiteScope(siteRaw);
    if (!resolvedSite) {
      return {
        studyKey: resolvedStudy.key,
        siteKey: null,
        studyDisplayCode: resolvedStudy.displayCode,
        siteDisplayCode: resolveSiteDisplayCode(siteRaw),
        guidance: `Site "${siteRaw}" could not be resolved to an active Atlas site in your scope.`,
      };
    }
    return {
      studyKey: resolvedStudy.key,
      siteKey: resolvedSite.key,
      studyDisplayCode: resolvedStudy.displayCode,
      siteDisplayCode: resolvedSite.displayCode,
      guidance: "",
    };
  }

  return {
    resolveStudyScope,
    resolveSiteScope,
    resolveStudyAndSiteScope,
    resolveStudyDisplayCode,
    resolveSiteDisplayCode,
  };
}
