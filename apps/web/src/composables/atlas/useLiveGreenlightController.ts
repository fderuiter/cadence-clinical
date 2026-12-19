import { computed, ref, watch, type Ref } from "vue";
import type {
  ClinicalSignatureSubmitPayload,
  Part11AttestationContext,
} from "ui/components";
import { requestStepUpSignature } from "../../api/signatureVerification";
import type { SiteGreenlightStatus } from "../useAtlasQueries";
import { isDemoBuild } from "../../utils/demoMode";
import { isUuidLike } from "../../utils/uuidScope";
import { loadAtlasQueries, loadAttestation } from "./lazyLoaders";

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
  for (const item of missing) if (item.includes(token)) return false;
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

/** Gate shown for a site that has no Atlas greenlight record yet. Nothing is written until a user evaluates it. */
export function notEvaluatedGate(
  study: string,
  site: string,
  countryCode: string
): GreenlightGateShape {
  return {
    study_id: study,
    site_id: site,
    country_code: countryCode || "US",
    facet_regulatory_irb: false,
    facet_cta_budget: false,
    facet_eisf_baseline: false,
    facet_doa_log: false,
    facet_staff_training: false,
    facet_ip_release: false,
    is_compliant: false,
    overall_status: "NOT_EVALUATED",
    greenlight_certified_by: null,
    greenlight_certified_at: null,
    blocking_reasons: [
      "Not yet evaluated. Select Evaluate readiness to record the first evaluation.",
    ],
  };
}

const GATE_FACET_KEYS = [
  "facet_regulatory_irb",
  "facet_cta_budget",
  "facet_eisf_baseline",
  "facet_doa_log",
  "facet_staff_training",
  "facet_ip_release",
] as const;

/** True when the facets or overall status the signer saw differ from the current server state. */
export function greenlightGateChanged(
  shown: GreenlightGateShape,
  current: GreenlightGateShape
): boolean {
  return (
    shown.overall_status !== current.overall_status ||
    GATE_FACET_KEYS.some((key) => Boolean(shown[key]) !== Boolean(current[key]))
  );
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
  const isLiveAtlasScope = computed(
    () =>
      !isDemoBuild() &&
      isUuidLike(options.studyInput.value.trim()) &&
      isUuidLike(options.siteInput.value.trim())
  );

  const certifyModalOpen = ref(false);
  const certifyModalError = ref("");
  const certifyAttestation = ref<Part11AttestationContext | null>(null);

  watch(
    certifyModalOpen,
    (open) => {
      if (!open) return;
      certifyAttestation.value = null;
      void loadAttestation().then((mod) => {
        if (!mod || !certifyModalOpen.value) return;
        certifyAttestation.value = mod.buildWorkspaceAttestation({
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
        });
      });
    },
    { flush: "sync" }
  );

  async function fetchGreenlightStatus(
    study: string,
    site: string,
    fresh = false
  ): Promise<SiteGreenlightStatus> {
    const atlas = await loadAtlasQueries();
    if (!atlas) throw new Error("Atlas greenlight unavailable in demo mode.");
    return atlas.atlasQueryClient.fetchQuery({
      queryKey: [atlas.ATLAS_QUERY_KEY_PREFIX, "greenlight", study, site],
      queryFn: () => atlas.atlasApi.getSiteGreenlight(study, site),
      ...(fresh ? { staleTime: 0 } : {}),
    });
  }

  /** Loads greenlight status; writes an audited evaluation only when `evaluateIfMissing` is explicitly set. */
  async function loadLiveGreenlight(
    study: string,
    site: string,
    loadOptions: { evaluateIfMissing?: boolean } = {}
  ): Promise<GreenlightGateShape> {
    let atlasStatus: SiteGreenlightStatus;
    try {
      atlasStatus = await fetchGreenlightStatus(study, site);
    } catch (err) {
      if ((err as { status?: number })?.status !== 404) throw err;
      const atlas = loadOptions.evaluateIfMissing
        ? await loadAtlasQueries()
        : null;
      if (!atlas) {
        return notEvaluatedGate(study, site, options.countryCode.value);
      }
      atlasStatus = await atlas.atlasApi.evaluateSiteGreenlight({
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
      atlas.invalidateAtlasGreenlight(study, site);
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

    // Re-read the record right before signing: the facets below are stored and certified as sent, so they must be the
    // current server state, not the copy loaded when the page opened.
    const current = mapAtlasStatusToGate(
      await fetchGreenlightStatus(study, site, true),
      study,
      site
    );
    if (greenlightGateChanged(gate, current)) {
      options.singleGate.value = current;
      throw new Error(
        "Greenlight status changed since you opened it. Review it and sign again."
      );
    }

    const atlas = await loadAtlasQueries();
    if (!atlas) throw new Error("Atlas greenlight unavailable in demo mode.");
    const verification = await requestStepUpSignature({
      username: payload.username,
      password: payload.password,
      totp: payload.totp,
      action: atlas.ATLAS_GREENLIGHT_CERTIFY_ACTION,
      semanticAction: atlas.ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION,
    });

    const certified = await atlas.atlasApi.certifySiteGreenlight({
      tenantKey: options.tenantId.value || study,
      studyKey: study,
      siteKey: site,
      countryCode: current.country_code || options.countryCode.value,
      regulatoryApproved: Boolean(current.facet_regulatory_irb),
      contractExecuted: Boolean(current.facet_cta_budget),
      essentialDocumentsFiled: Boolean(current.facet_eisf_baseline),
      staffDelegated: Boolean(current.facet_doa_log),
      trainingComplete: Boolean(current.facet_staff_training),
      supplyReady: Boolean(current.facet_ip_release),
      reasonForChange: reason,
      studyCode: current.study_id,
      siteCode: current.site_id,
      sigToken: verification.sig_token,
    });
    atlas.invalidateAtlasGreenlight(study, site);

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
