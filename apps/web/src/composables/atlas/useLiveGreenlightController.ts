import { computed, ref, watch, type Ref } from "vue";
import type {
  ClinicalSignatureSubmitPayload,
  Part11AttestationContext,
} from "ui/components";
import { isDemoBuild } from "../../utils/demoMode";
import { isUuidLike } from "../../utils/uuidScope";
import type { GreenlightGateShape } from "./greenlightGateModel";
import { loadAttestation } from "./lazyLoaders";
import { loadLiveAtlasActions } from "./liveAtlasLoader";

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
  const isLiveAtlasScope = computed(() => !isDemoBuild());
  const certifyModalOpen = ref(false);
  const certifyModalError = ref("");
  const certifyAttestation = ref<Part11AttestationContext | null>(null);

  type ActionsMod = NonNullable<
    Awaited<ReturnType<typeof loadLiveAtlasActions>>
  >;
  type ScopeResolver = ReturnType<ActionsMod["useAtlasScopeResolver"]>;
  let cachedResolver: ScopeResolver | null = null;

  async function getActions() {
    const actions = await loadLiveAtlasActions();
    if (!actions) return null;
    cachedResolver ??= actions.useAtlasScopeResolver();
    return { actions, resolver: cachedResolver };
  }

  watch(
    certifyModalOpen,
    (open) => {
      if (!open) return;
      certifyAttestation.value = null;
      void loadAttestation().then((mod) => {
        if (!mod || !certifyModalOpen.value) return;
        const gate = options.singleGate.value;
        const rawSite = (gate?.site_id || options.siteInput.value).trim();
        const siteDisplay = cachedResolver
          ? cachedResolver.resolveSiteDisplayCode(rawSite)
          : isUuidLike(rawSite)
            ? "Selected site"
            : rawSite;
        certifyAttestation.value = mod.buildWorkspaceAttestation({
          username: options.signerUsername.value,
          signerName: options.signerDisplayName.value,
          verifiedRole: "Sponsor Admin",
          recordTitle: `Site ${siteDisplay} Greenlight Certification`,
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

  async function loadLiveGreenlight(
    study: string,
    site: string,
    loadOptions: { evaluateIfMissing?: boolean } = {}
  ) {
    const ctx = await getActions();
    if (!ctx) return { gate: null as GreenlightGateShape | null, guidance: "" };
    return ctx.actions.runLiveGreenlightLoad(ctx.resolver, {
      studyInput: study,
      siteInput: site,
      countryCode: options.countryCode.value,
      tenantId: options.tenantId.value,
      evaluateIfMissing: loadOptions.evaluateIfMissing,
    });
  }

  async function certifyLiveGreenlight(
    payload: ClinicalSignatureSubmitPayload
  ): Promise<GreenlightGateShape> {
    const ctx = await getActions();
    if (!ctx) throw new Error("Atlas greenlight unavailable in demo mode.");
    return ctx.actions.runLiveGreenlightCertify(ctx.resolver, {
      payload,
      studyInput: options.studyInput.value,
      siteInput: options.siteInput.value,
      countryCode: options.countryCode.value,
      tenantId: options.tenantId.value,
      reason:
        options.certifyReason.value.trim() ||
        payload.customReason?.trim() ||
        payload.meaningLabel,
      singleGate: options.singleGate,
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
