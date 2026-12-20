import type { Ref } from "vue";
import type { ClinicalSignatureSubmitPayload } from "ui/components";
import {
  ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION,
  atlasApi,
  buildAtlasGreenlightCertifySignatureAction,
  type SiteGreenlightStatus,
} from "../../api/atlasApi";
import { requestStepUpSignature } from "../../api/signatureVerification";
import {
  greenlightGateChanged,
  mapAtlasStatusToGate,
  type GreenlightGateShape,
} from "./greenlightGateModel";
import { invalidateAtlasGreenlight } from "./queryClient";

const STALE_MSG =
  "Greenlight status changed since you opened it. Review the updated readiness state and sign again.";

function isStaleError(err: unknown): boolean {
  const e = err as { status?: number; code?: string } | null;
  return (
    e?.status === 409 || e?.status === 412 || e?.code === "CONCURRENCY_CONFLICT"
  );
}

export async function runLiveGreenlightCertification(params: {
  payload: ClinicalSignatureSubmitPayload;
  study: string;
  site: string;
  countryCode: string;
  tenantId: string;
  reason: string;
  singleGate: Ref<GreenlightGateShape | null>;
  fetchFreshStatus: (
    study: string,
    site: string
  ) => Promise<SiteGreenlightStatus>;
}): Promise<GreenlightGateShape> {
  const gate = params.singleGate.value;
  if (!gate) throw new Error("No site greenlight record loaded.");

  const current = mapAtlasStatusToGate(
    await params.fetchFreshStatus(params.study, params.site),
    params.study,
    params.site
  );
  if (greenlightGateChanged(gate, current)) {
    params.singleGate.value = current;
    throw new Error(STALE_MSG);
  }
  const revision = current.readiness_revision?.trim();
  if (!revision) {
    throw new Error("Refresh greenlight readiness before signing.");
  }

  const verification = await requestStepUpSignature({
    username: params.payload.username,
    password: params.payload.password,
    totp: params.payload.totp,
    action: buildAtlasGreenlightCertifySignatureAction(
      params.study,
      params.site,
      revision
    ),
    semanticAction: ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION,
  });

  try {
    const certified = await atlasApi.certifySiteGreenlight({
      tenantKey: params.tenantId || params.study,
      studyKey: params.study,
      siteKey: params.site,
      countryCode: current.country_code || params.countryCode,
      regulatoryApproved: Boolean(current.facet_regulatory_irb),
      contractExecuted: Boolean(current.facet_cta_budget),
      essentialDocumentsFiled: Boolean(current.facet_eisf_baseline),
      staffDelegated: Boolean(current.facet_doa_log),
      trainingComplete: Boolean(current.facet_staff_training),
      supplyReady: Boolean(current.facet_ip_release),
      reasonForChange: params.reason,
      studyCode: current.study_id,
      siteCode: current.site_id,
      expectedReadinessRevision: revision,
      sigToken: verification.sig_token,
    });
    invalidateAtlasGreenlight(params.study, params.site);
    return mapAtlasStatusToGate(certified, params.study, params.site);
  } catch (err) {
    if (!isStaleError(err)) throw err;
    try {
      params.singleGate.value = mapAtlasStatusToGate(
        await params.fetchFreshStatus(params.study, params.site),
        params.study,
        params.site
      );
    } catch {
      // Keep primary stale-revision error when follow-up refresh fails.
    }
    throw new Error(STALE_MSG, { cause: err });
  }
}
