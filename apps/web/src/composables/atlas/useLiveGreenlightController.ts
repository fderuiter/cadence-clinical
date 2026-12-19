import { computed, ref, type Ref } from "vue";
import type {
  ClinicalSignatureSubmitPayload,
  Part11AttestationContext,
} from "ui/components";
import { requestStepUpSignature } from "../../api/signatureVerification";
import { buildWorkspaceAttestation } from "../../features/signatures/attestation";
import {
  ATLAS_GREENLIGHT_CERTIFY_ACTION,
  ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION,
  ATLAS_QUERY_KEY_PREFIX,
  atlasApi,
  atlasQueryClient,
  useCertifySiteGreenlightMutation,
  useEvaluateSiteGreenlightMutation,
  type SiteGreenlightStatus,
} from "../useAtlasQueries";
import { isDemoBuild } from "../../utils/demoMode";
import { isUuidLike } from "../../utils/uuidScope";

export interface GreenlightGateShape {
  study_id: string;
  site_id: string;
  country_code: string;
  facet_regulatory_irb: boolean;
  facet_cta_budget: boolean;
  facet_eisf_baseline: boolean;
  facet_doa_log: boolean;
  facet_staff_training: boolean;
  facet_ip_release: boolean;
  is_compliant: boolean;
  overall_status: string;
  greenlight_certified_by: string | null;
  greenlight_certified_at: string | null;
  blocking_reasons: string[];
}

function hasFacet(missing: Set<string>, token: string): boolean {
  for (const item of missing) {
    if (item.includes(token)) return false;
  }
  return true;
}

function resolveGreenlightFacets(
  isCertified: boolean,
  missingUpper: Set<string>
) {
  return {
    facet_regulatory_irb: isCertified || hasFacet(missingUpper, "REGULATORY"),
    facet_cta_budget: isCertified || hasFacet(missingUpper, "CONTRACT"),
    facet_eisf_baseline: isCertified || hasFacet(missingUpper, "DOCUMENT"),
    facet_doa_log: isCertified || hasFacet(missingUpper, "DELEGAT"),
    facet_staff_training: isCertified || hasFacet(missingUpper, "TRAIN"),
    facet_ip_release: isCertified || hasFacet(missingUpper, "SUPPLY"),
  };
}

function resolveCertifiedMeta(
  status: SiteGreenlightStatus,
  isCertified: boolean
) {
  if (!isCertified) {
    return {
      greenlight_certified_by: status.certified_by ?? null,
      greenlight_certified_at: status.certified_at_utc ?? null,
    };
  }
  return {
    greenlight_certified_by: status.certified_by ?? "Atlas Certified",
    greenlight_certified_at: status.certified_at_utc ?? status.evaluated_at_utc,
  };
}

export function mapAtlasStatusToGate(
  status: SiteGreenlightStatus,
  fallbackStudy: string,
  fallbackSite: string
): GreenlightGateShape {
  const missingList = status.unfulfilled_facets ?? [];
  const missingUpper = new Set(missingList.map((f) => f.toUpperCase()));
  const isCertified = status.is_greenlit || status.status === "CERTIFIED";
  const allSatisfied = missingList.length === 0;
  const overallStatus = isCertified
    ? "CERTIFIED"
    : allSatisfied
      ? "READY"
      : "BLOCKED";
  return {
    study_id: status.study_code || fallbackStudy,
    site_id: status.site_code || fallbackSite,
    country_code: status.country_code || "US",
    ...resolveGreenlightFacets(isCertified, missingUpper),
    ...resolveCertifiedMeta(status, isCertified),
    is_compliant: allSatisfied || isCertified,
    overall_status: overallStatus,
    blocking_reasons: missingList,
  };
}

export function useLiveGreenlightController(options: {
  studyInput: Ref<string>;
  siteInput: Ref<string>;
  countryCode: Ref<string>;
  singleGate: Ref<GreenlightGateShape | null>;
  certifyReason: Ref<string>;
  signerUsername: Ref<string>;
  signerDisplayName: Ref<string>;
  tenantId: Ref<string>;
}) {
  const evaluateMutation = useEvaluateSiteGreenlightMutation();
  const certifyMutation = useCertifySiteGreenlightMutation();

  const isLiveAtlasScope = computed(
    () =>
      !isDemoBuild() &&
      isUuidLike(options.studyInput.value.trim()) &&
      isUuidLike(options.siteInput.value.trim())
  );

  const certifyModalOpen = ref(false);
  const certifyModalError = ref("");

  const certifyAttestation = computed<Part11AttestationContext>(() =>
    buildWorkspaceAttestation({
      username: options.signerUsername.value,
      signerName: options.signerDisplayName.value,
      verifiedRole: "Sponsor Admin",
      recordTitle: `Site ${options.singleGate.value?.site_id || options.siteInput.value.trim()} Greenlight Certification`,
      recordType: "Atlas Startup Greenlight",
      recordVersion: "v1.0",
      recordScope:
        options.singleGate.value?.country_code || options.countryCode.value,
      reasons: [
        "Certify Site Greenlight (Atlas)",
        "Startup Readiness Verification",
      ],
    })
  );

  async function loadLiveGreenlight(
    study: string,
    site: string
  ): Promise<GreenlightGateShape> {
    let atlasStatus: SiteGreenlightStatus;
    try {
      atlasStatus = await atlasQueryClient.fetchQuery({
        queryKey: [ATLAS_QUERY_KEY_PREFIX, "greenlight", study, site],
        queryFn: () => atlasApi.getSiteGreenlight(study, site),
      });
    } catch (err) {
      const httpStatus = (err as { status?: number })?.status;
      if (httpStatus !== 404) throw err;
      atlasStatus = await evaluateMutation.mutateAsync({
        tenantKey: options.tenantId.value || study,
        studyKey: study,
        siteKey: site,
        countryCode: options.countryCode.value,
        regulatoryApproved: false,
        contractExecuted: false,
        essentialDocumentsFiled: false,
        staffDelegated: false,
        trainingComplete: false,
        supplyReady: false,
        reasonForChange: "Initial Atlas greenlight readiness evaluation",
      });
    }
    return mapAtlasStatusToGate(atlasStatus, study, site);
  }

  async function certifyLiveGreenlight(
    payload: ClinicalSignatureSubmitPayload
  ): Promise<GreenlightGateShape> {
    const gate = options.singleGate.value;
    if (!gate) throw new Error("No site greenlight record loaded.");
    const study = options.studyInput.value.trim();
    const site = options.siteInput.value.trim();
    const reason =
      options.certifyReason.value.trim() ||
      payload.customReason?.trim() ||
      payload.meaningLabel;

    const verification = await requestStepUpSignature({
      username: payload.username,
      password: payload.password,
      totp: payload.totp,
      action: ATLAS_GREENLIGHT_CERTIFY_ACTION,
      semanticAction: ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION,
    });

    const certified = await certifyMutation.mutateAsync({
      tenantKey: options.tenantId.value || study,
      studyKey: study,
      siteKey: site,
      countryCode: gate.country_code || options.countryCode.value,
      regulatoryApproved: Boolean(gate.facet_regulatory_irb),
      contractExecuted: Boolean(gate.facet_cta_budget),
      essentialDocumentsFiled: Boolean(gate.facet_eisf_baseline),
      staffDelegated: Boolean(gate.facet_doa_log),
      trainingComplete: Boolean(gate.facet_staff_training),
      supplyReady: Boolean(gate.facet_ip_release),
      reasonForChange: reason,
      studyCode: gate.study_id,
      siteCode: gate.site_id,
      sigToken: verification.sig_token,
    });

    return mapAtlasStatusToGate(certified, study, site);
  }

  return {
    isLiveAtlasScope,
    certifyModalOpen,
    certifyModalError,
    certifyAttestation,
    loadLiveGreenlight,
    certifyLiveGreenlight,
  };
}
