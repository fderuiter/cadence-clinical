import { computed } from "vue";
import { useRoute } from "vue-router";
import {
  EMPTY_ASSURE_CAPABILITIES,
  useAssureCapabilitiesQuery,
  type AssureCapabilities,
} from "../../composables/useAssureQualityQueries";
import {
  buildWorkspaceAttestation,
  formatShortRevisionLabel,
} from "../../features/signatures/attestation";
import { useAuthStore } from "../../stores/auth";
import { getLocalTimezoneLabel, isUuidLike } from "./assureQualityFormatting";

export function useAssureQualityScope() {
  const route = useRoute();
  const authStore = useAuthStore();

  const studyKey = computed<string | null>(() => {
    const qKey = String(route.query.studyKey ?? "").trim();
    if (isUuidLike(qKey)) return qKey;
    const qId = String(route.query.studyId ?? "").trim();
    return isUuidLike(qId) ? qId : null;
  });

  const studyDisplayLabel = computed<string>(() => {
    const qId = String(route.query.studyId ?? "").trim();
    if (qId && !isUuidLike(qId)) return qId;
    return studyKey.value ? "Active Clinical Study" : "No Study Selected";
  });

  const siteDisplayLabel = computed<string>(() => {
    const qSite = String(route.query.siteId ?? route.query.site ?? "").trim();
    return qSite && !isUuidLike(qSite) ? qSite : "All Sites";
  });

  const tenantKey = computed<string>(() => {
    const raw = authStore.identity?.tenantId;
    return typeof raw === "string" ? raw.trim() : "";
  });

  const normalizedRoles = computed<readonly string[]>(
    () => authStore.normalizedRoles || []
  );

  const signerDisplayName = computed<string>(() => {
    const id = authStore.identity;
    const full = `${id?.firstName || ""} ${id?.lastName || ""}`.trim();
    return full || id?.username || "Quality Lead";
  });

  const capabilitiesQuery = useAssureCapabilitiesQuery(
    studyKey,
    tenantKey,
    normalizedRoles
  );

  const capabilities = computed<AssureCapabilities>(() => {
    if (
      !studyKey.value ||
      !tenantKey.value ||
      capabilitiesQuery.isPending.value ||
      capabilitiesQuery.isError.value ||
      !capabilitiesQuery.data.value
    ) {
      return EMPTY_ASSURE_CAPABILITIES;
    }
    return capabilitiesQuery.data.value;
  });

  const canWriteCtq = computed<boolean>(() => capabilities.value.canWriteCtq);
  const canWriteCapa = computed<boolean>(() => capabilities.value.canWriteCapa);
  const canEvaluateLockReadiness = computed<boolean>(
    () => capabilities.value.canEvaluateLockReadiness
  );
  const canEnforceLock = computed<boolean>(
    () => capabilities.value.canEnforceLock
  );
  const canExportInspectionBinder = computed<boolean>(
    () => capabilities.value.canExportInspectionBinder
  );
  const canReadKri = computed<boolean>(() => capabilities.value.canReadKri);
  const canWriteKri = computed<boolean>(() => capabilities.value.canWriteKri);
  const canEvaluateKri = computed<boolean>(
    () => capabilities.value.canEvaluateKri
  );
  const canReviewKri = computed<boolean>(() => capabilities.value.canReviewKri);
  const canReadDisposition = computed<boolean>(
    () => capabilities.value.canReadDisposition
  );
  const canWriteDisposition = computed<boolean>(
    () => capabilities.value.canWriteDisposition
  );

  function buildQualityAttestation(
    action: "lock" | "binder" | "disposition" | null,
    versionHint?: string,
    digestHint?: string
  ) {
    const config =
      action === "lock"
        ? {
            title: `${studyDisplayLabel.value} Study Database Lock`,
            type: "Study Database Lock",
            reason: "Approval — Approve Study Database Lock",
          }
        : action === "disposition"
          ? {
              title: `${studyDisplayLabel.value} Release Disposition`,
              type: "Release Disposition",
              reason: "Approval — Attest Study Release Disposition",
            }
          : {
              title: `${studyDisplayLabel.value} Regulatory Inspection Binder`,
              type: "Inspection Binder",
              reason: "Approval — Approve Regulatory Inspection Binder",
            };
    return buildWorkspaceAttestation({
      authStore,
      fallbackRole: "Sponsor Admin",
      recordTitle: config.title,
      recordType: config.type,
      recordVersion: formatShortRevisionLabel(
        versionHint || "Current Governance State",
        digestHint
      ),
      recordScope: `${studyDisplayLabel.value} · ${siteDisplayLabel.value}`,
      reasons: [{ code: "APPROVAL", label: config.reason }],
    });
  }

  return {
    studyKey,
    studyDisplayLabel,
    siteDisplayLabel,
    tenantKey,
    signerDisplayName,
    capabilities,
    capabilitiesQuery,
    canWriteCtq,
    canWriteCapa,
    canEvaluateLockReadiness,
    canEnforceLock,
    canExportInspectionBinder,
    canReadKri,
    canWriteKri,
    canEvaluateKri,
    canReviewKri,
    canReadDisposition,
    canWriteDisposition,
    buildQualityAttestation,
    timezoneLabel: getLocalTimezoneLabel(),
  };
}
