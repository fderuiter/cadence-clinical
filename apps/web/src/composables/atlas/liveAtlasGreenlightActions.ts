import type { Ref } from "vue";
import type { ClinicalSignatureSubmitPayload } from "ui/components";
import { atlasApi, type SiteGreenlightStatus } from "../../api/atlasApi";
import {
  ATLAS_QUERY_KEY_PREFIX,
  atlasQueryClient,
  invalidateAtlasGreenlight,
} from "./queryClient";
import {
  mapAtlasStatusToGate,
  notEvaluatedGate,
  type GreenlightGateShape,
} from "./greenlightGateModel";
import { runLiveGreenlightCertification } from "./certifyLiveGreenlightAction";
import type { useAtlasScopeResolver } from "./useAtlasScopeResolver";

type ScopeResolver = ReturnType<typeof useAtlasScopeResolver>;

async function fetchGreenlightStatus(
  study: string,
  site: string,
  fresh = false
): Promise<SiteGreenlightStatus> {
  return atlasQueryClient.fetchQuery({
    queryKey: [ATLAS_QUERY_KEY_PREFIX, "greenlight", study, site],
    queryFn: () => atlasApi.getSiteGreenlight(study, site),
    ...(fresh ? { staleTime: 0 } : {}),
  });
}

export async function runLiveGreenlightLoad(
  resolver: ScopeResolver,
  params: {
    studyInput: string;
    siteInput: string;
    countryCode: string;
    tenantId: string;
    evaluateIfMissing?: boolean;
  }
): Promise<{ gate: GreenlightGateShape | null; guidance: string }> {
  const scope = await resolver.resolveStudyAndSiteScope({
    study: params.studyInput,
    site: params.siteInput,
    requireSite: true,
  });
  if (scope.guidance || !scope.studyKey || !scope.siteKey) {
    return { gate: null, guidance: scope.guidance };
  }
  const study = scope.studyKey;
  const site = scope.siteKey;
  let atlasStatus: SiteGreenlightStatus;
  try {
    atlasStatus = await fetchGreenlightStatus(study, site);
  } catch (err) {
    if ((err as { status?: number })?.status !== 404) throw err;
    if (!params.evaluateIfMissing) {
      return {
        gate: notEvaluatedGate(
          scope.studyDisplayCode,
          scope.siteDisplayCode,
          params.countryCode
        ),
        guidance: "",
      };
    }
    atlasStatus = await atlasApi.evaluateSiteGreenlight({
      tenantKey: params.tenantId || study,
      studyKey: study,
      siteKey: site,
      countryCode: params.countryCode,
      regulatoryApproved: false,
      contractExecuted: false,
      essentialDocumentsFiled: false,
      staffDelegated: false,
      trainingComplete: false,
      supplyReady: false,
      studyCode: scope.studyDisplayCode,
      siteCode: scope.siteDisplayCode,
      reasonForChange: "Initial Atlas greenlight readiness evaluation",
    });
    invalidateAtlasGreenlight(study, site);
  }
  return {
    gate: mapAtlasStatusToGate(
      atlasStatus,
      scope.studyDisplayCode,
      scope.siteDisplayCode
    ),
    guidance: "",
  };
}

export async function runLiveGreenlightCertify(
  resolver: ScopeResolver,
  params: {
    payload: ClinicalSignatureSubmitPayload;
    studyInput: string;
    siteInput: string;
    countryCode: string;
    tenantId: string;
    reason: string;
    singleGate: Ref<GreenlightGateShape | null>;
  }
): Promise<GreenlightGateShape> {
  const scope = await resolver.resolveStudyAndSiteScope({
    study: params.studyInput,
    site: params.siteInput,
    requireSite: true,
  });
  if (scope.guidance || !scope.studyKey || !scope.siteKey) {
    throw new Error(
      scope.guidance || "Could not resolve study and site codes."
    );
  }
  const gate = await runLiveGreenlightCertification({
    payload: params.payload,
    study: scope.studyKey,
    site: scope.siteKey,
    countryCode: params.countryCode,
    tenantId: params.tenantId,
    reason: params.reason,
    singleGate: params.singleGate,
    fetchFreshStatus: (study, site) => fetchGreenlightStatus(study, site, true),
  });
  return {
    ...gate,
    study_id: resolver.resolveStudyDisplayCode(
      gate.study_id,
      scope.studyDisplayCode
    ),
    site_id: resolver.resolveSiteDisplayCode(
      gate.site_id,
      scope.siteDisplayCode
    ),
  };
}
