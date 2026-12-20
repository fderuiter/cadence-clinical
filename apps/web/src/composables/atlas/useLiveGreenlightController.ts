import { computed, ref, watch, type Ref } from "vue";
import type {
  ClinicalSignatureSubmitPayload,
  Part11AttestationContext,
} from "ui/components";
import type { SiteGreenlightStatus } from "../useAtlasQueries";
import { isDemoBuild } from "../../utils/demoMode";
import { isUuidLike } from "../../utils/uuidScope";
import {
  mapAtlasStatusToGate,
  notEvaluatedGate,
  type GreenlightGateShape,
} from "./greenlightGateModel";
import { loadAtlasQueries, loadAttestation } from "./lazyLoaders";

export {
  greenlightGateChanged,
  mapAtlasStatusToGate,
  notEvaluatedGate,
  type GreenlightGateShape,
} from "./greenlightGateModel";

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
        const gate = options.singleGate.value;
        certifyAttestation.value = mod.buildWorkspaceAttestation({
          username: options.signerUsername.value,
          signerName: options.signerDisplayName.value,
          verifiedRole: "Sponsor Admin",
          recordTitle: `Site ${gate?.site_id || options.siteInput.value.trim()} Greenlight Certification`,
          recordType: "Atlas Startup Greenlight",
          recordVersion: gate?.readiness_revision || "v1.0",
          recordScope: gate?.country_code || options.countryCode.value,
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
    const atlas = await loadAtlasQueries();
    if (!atlas) throw new Error("Atlas greenlight unavailable in demo mode.");
    return atlas.runLiveGreenlightCertification({
      payload,
      study: options.studyInput.value.trim(),
      site: options.siteInput.value.trim(),
      countryCode: options.countryCode.value,
      tenantId: options.tenantId.value,
      reason:
        options.certifyReason.value.trim() ||
        payload.customReason?.trim() ||
        payload.meaningLabel,
      singleGate: options.singleGate,
      fetchFreshStatus: (study, site) =>
        fetchGreenlightStatus(study, site, true),
    });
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
