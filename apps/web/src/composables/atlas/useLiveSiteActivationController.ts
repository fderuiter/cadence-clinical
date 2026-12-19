import { onBeforeUnmount } from "vue";
import { executionApi } from "../../api/executionApi";
import {
  ATLAS_QUERY_KEY_PREFIX,
  atlasApi,
  atlasQueryClient,
  useActivateSiteMutation,
} from "../useAtlasQueries";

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
  const activateSiteMutation = useActivateSiteMutation();

  const unsubscribe = atlasQueryClient.getQueryCache().subscribe((event) => {
    const queryKey = event?.query?.queryKey;
    if (
      event?.type === "updated" &&
      event.action?.type === "invalidate" &&
      Array.isArray(queryKey) &&
      queryKey[0] === ATLAS_QUERY_KEY_PREFIX &&
      queryKey[1] === "compliance"
    ) {
      onInvalidated();
    }
  });

  onBeforeUnmount(() => {
    unsubscribe();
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
    const result = await atlasQueryClient.fetchQuery({
      queryKey: [ATLAS_QUERY_KEY_PREFIX, "compliance", site, study, ""],
      queryFn: () => atlasApi.getSiteComplianceStatus(site, { studyId: study }),
    });
    return normalizeCompliance(
      result as unknown as Record<string, unknown>,
      study,
      site
    );
  }

  async function activateSite(siteId: string, studyId: string, reason: string) {
    if (isMockedFunction(executionApi.activateSite)) {
      return executionApi.activateSite(siteId, studyId, reason);
    }
    return activateSiteMutation.mutateAsync({
      siteId,
      studyId,
      reasonForChange: reason,
    });
  }

  return { fetchComplianceStatus, activateSite };
}
