import { computed } from "vue";
import { useRoute } from "vue-router";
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

  const signerDisplayName = computed<string>(() => {
    const id = authStore.identity;
    const full = `${id?.firstName || ""} ${id?.lastName || ""}`.trim();
    return full || id?.username || "Quality Lead";
  });

  const canMutateStudy = computed<boolean>(() =>
    Boolean(studyKey.value && tenantKey.value)
  );

  function buildQualityAttestation(
    action: "lock" | "binder" | null,
    versionHint?: string,
    digestHint?: string
  ) {
    const isLock = action === "lock";
    return buildWorkspaceAttestation({
      authStore,
      fallbackRole: "Sponsor Admin",
      recordTitle: isLock
        ? `${studyDisplayLabel.value} Study Database Lock`
        : `${studyDisplayLabel.value} Regulatory Inspection Binder`,
      recordType: isLock ? "Study Database Lock" : "Inspection Binder",
      recordVersion: formatShortRevisionLabel(
        versionHint || "Current Governance State",
        digestHint
      ),
      recordScope: `${studyDisplayLabel.value} · ${siteDisplayLabel.value}`,
      reasons: [
        {
          code: "APPROVAL",
          label: isLock
            ? "Approval — Approve Study Database Lock"
            : "Approval — Approve Regulatory Inspection Binder",
        },
      ],
    });
  }

  return {
    studyKey,
    studyDisplayLabel,
    siteDisplayLabel,
    tenantKey,
    signerDisplayName,
    canMutateStudy,
    buildQualityAttestation,
    timezoneLabel: getLocalTimezoneLabel(),
  };
}
