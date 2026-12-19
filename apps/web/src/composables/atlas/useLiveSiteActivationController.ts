import { onBeforeUnmount } from "vue";
import { executionApi } from "../../api/executionApi";
import { isDemoBuild } from "../../utils/demoMode";

const loadAtlasQueries = () =>
  isDemoBuild() ? Promise.resolve(null) : import("../useAtlasQueries");

function isMockedFunction(fn: unknown): boolean {
  return Boolean(fn && typeof fn === "function" && "mock" in fn);
}

function normalizeCompliance(
  raw: Record<string, unknown> | null | undefined,
  fallbackStudy: string,
  fallbackSite: string
) {
  if (!raw || typeof raw !== "object") return null;
  const studyId =
    (typeof raw.study_id === "string" && raw.study_id) ||
    (typeof raw.study_key === "string" && raw.study_key) ||
    fallbackStudy;
  const siteId =
    (typeof raw.site_id === "string" && raw.site_id) ||
    (typeof raw.site_key === "string" && raw.site_key) ||
    fallbackSite;
  return {
    ...raw,
    study_id: studyId,
    site_id: siteId,
    missing_documents: Array.isArray(raw.missing_documents)
      ? raw.missing_documents
      : [],
  };
}

export function useLiveSiteActivationController(onInvalidated: () => void) {
  let disposed = false;
  let unsubscribe: (() => void) | null = null;
  let loadedAtlas: Awaited<ReturnType<typeof loadAtlasQueries>> = null;
  let activeComplianceKey: readonly unknown[] | null = null;

  void loadAtlasQueries().then((atlas) => {
    if (!atlas || disposed) return;
    loadedAtlas = atlas;
    unsubscribe = atlas.atlasQueryClient.getQueryCache().subscribe((event) => {
      const queryKey = event?.query?.queryKey;
      if (
        event?.type === "updated" &&
        event.action?.type === "invalidate" &&
        Array.isArray(queryKey) &&
        queryKey[0] === atlas.ATLAS_QUERY_KEY_PREFIX &&
        queryKey[1] === "compliance"
      ) {
        onInvalidated();
      }
    });
  });

  onBeforeUnmount(() => {
    disposed = true;
    unsubscribe?.();
    unsubscribe = null;
    if (loadedAtlas && activeComplianceKey) {
      void loadedAtlas.atlasQueryClient.cancelQueries({
        queryKey: activeComplianceKey,
      });
    }
    activeComplianceKey = null;
  });

  async function fetchComplianceStatus(site: string, study: string) {
    if (isMockedFunction(executionApi.getSiteComplianceStatus)) {
      const mocked = await executionApi.getSiteComplianceStatus(site, study);
      return normalizeCompliance(
        mocked as unknown as Record<string, unknown>,
        study,
        site
      );
    }
    const atlas = await loadAtlasQueries();
    if (disposed) return null;
    if (!atlas) {
      const fallback = await executionApi.getSiteComplianceStatus(site, study);
      return normalizeCompliance(
        fallback as unknown as Record<string, unknown>,
        study,
        site
      );
    }
    loadedAtlas = atlas;
    const queryKey = [
      atlas.ATLAS_QUERY_KEY_PREFIX,
      "compliance",
      site,
      study,
      "",
    ] as const;
    activeComplianceKey = queryKey;
    try {
      const result = await atlas.atlasQueryClient.fetchQuery({
        queryKey,
        queryFn: () =>
          atlas.atlasApi.getSiteComplianceStatus(site, { studyId: study }),
      });
      if (disposed) return null;
      return normalizeCompliance(
        result as unknown as Record<string, unknown>,
        study,
        site
      );
    } catch (err) {
      if (disposed) return null;
      throw err;
    } finally {
      if (activeComplianceKey === queryKey) {
        activeComplianceKey = null;
      }
    }
  }

  async function activateSite(siteId: string, studyId: string, reason: string) {
    if (isMockedFunction(executionApi.activateSite)) {
      return executionApi.activateSite(siteId, studyId, reason);
    }
    const atlas = await loadAtlasQueries();
    if (!atlas) {
      return executionApi.activateSite(siteId, studyId, reason);
    }
    const result = await atlas.atlasApi.activateSite({
      siteId,
      studyId,
      reasonForChange: reason,
    });
    atlas.invalidateAtlasCompliance();
    return result;
  }

  return { fetchComplianceStatus, activateSite };
}
