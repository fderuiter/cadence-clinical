<template>
  <div class="portal-signature-modal-host">
    <ClinicalSignatureModal
      id="portal-sign-modal"
      :is-open="ui.signatureModalOpen"
      :attestation="attestationContext"
      :title="modalTitle"
      :busy="ui.signatureBusy"
      :error="ui.modalError"
      :show-totp="false"
      :credential-mode="isOfflinePinMode ? 'pin' : 'password'"
      :allow-custom-reason="true"
      custom-reason-label="Additional Note"
      :default-meaning-code="defaultMeaningCode"
      :teleport="false"
      :restore-focus="restoreSignatureFocus"
      :fallback-focus="restoreSignatureFallbackFocus"
      @submit="handleSignatureSubmit"
      @cancel="closeSignatureModal"
      @dismiss-error="clearModalError"
    />
  </div>
</template>

<script setup>
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { ClinicalSignatureModal } from "ui/components";

import {
  closeSignatureModal,
  resolveSignatureFallbackTarget,
  resolveSignatureRestoreTarget,
  verifyAndSubmitSignature,
} from "../features/signature.js";
import { checkOnline } from "../features/sync-status.js";
import { useConsentStore } from "../stores/consent.js";
import { useSessionStore } from "../stores/session.js";
import { useTasksStore } from "../stores/tasks.js";
import { useUiStore } from "../stores/ui.js";

const EPRO_SIGNING_MEANINGS = Object.freeze([
  {
    code: "Initial Questionnaire Completion",
    label: "Initial Questionnaire Completion",
  },
  {
    code: "Correction of previous entry",
    label: "Correction of previous entry",
  },
  {
    code: "Requested update by study coordinator",
    label: "Requested update by study coordinator",
  },
  {
    code: "Acknowledge important reminder",
    label: "Acknowledge important reminder",
  },
  {
    code: "Other",
    label: "Other (specify below)",
  },
]);

const CONSENT_SIGNING_MEANINGS = Object.freeze([
  {
    code: "Enrollment Confirmation and Consent",
    label: "Enrollment Confirmation and Consent",
  },
  {
    code: "Re-consent on amended protocol version",
    label: "Re-consent on amended protocol version",
  },
  {
    code: "Other",
    label: "Other (specify below)",
  },
]);

const isBrowserOnline = ref(checkOnline());
const sessionStore = useSessionStore();
const consentStore = useConsentStore();
const tasksStore = useTasksStore();
const ui = useUiStore();

function refreshOnlineState() {
  isBrowserOnline.value = checkOnline();
}

onMounted(() => {
  refreshOnlineState();
  if (typeof window !== "undefined") {
    window.addEventListener("online", refreshOnlineState);
    window.addEventListener("offline", refreshOnlineState);
  }
});

onBeforeUnmount(() => {
  if (typeof window !== "undefined") {
    window.removeEventListener("online", refreshOnlineState);
    window.removeEventListener("offline", refreshOnlineState);
  }
});

const isConsentAction = computed(() => ui.pendingSignableAction === "consent");

const isOfflinePinMode = computed(() => {
  const session = sessionStore.session;
  void ui.signatureModalOpen;
  if (isConsentAction.value) return false;
  const isAuthenticated = Boolean(
    session?.token && !session?.isOfflineMode && !session?.isDemoMode
  );
  const onlineNow = isBrowserOnline.value && checkOnline();
  return !isAuthenticated || !onlineNow;
});

const modalTitle = computed(() =>
  isConsentAction.value
    ? "eConsent Electronic Signature & Verification"
    : "Electronic Signature & Identity Verification"
);

const defaultMeaningCode = computed(() =>
  isConsentAction.value
    ? "Enrollment Confirmation and Consent"
    : "Initial Questionnaire Completion"
);

function resolveSiteTimezone() {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
  } catch {
    return "UTC";
  }
}

function formatInstrumentVersion(instrument) {
  const candidate = instrument?.version || instrument?.instrument_version || "";
  if (typeof candidate === "string" && candidate.trim()) {
    return candidate.trim();
  }
  if (instrument?.version_index != null) {
    return `Version ${instrument.version_index}.0`;
  }
  return "Version 1.0";
}

function buildConsentAttestation(signerId, timeZone) {
  const tpl = consentStore.consentContent;
  const title = tpl?.template_name || "Main Informed Consent Form";
  const revision =
    tpl?.consent_revision || `Version ${tpl?.version_index ?? 1}.0`;
  return {
    recordTitle: title,
    recordType: "Informed Consent",
    recordScope: title,
    recordVersion: revision,
    siteTimezone: timeZone,
    authenticatedSigner: {
      fullName: "",
      username: signerId || "Participant",
    },
    verifiedRole: "Participant",
    meaningOptions: CONSENT_SIGNING_MEANINGS,
  };
}

function buildEproAttestation(signerId, timeZone) {
  const instrument = tasksStore.activeQuestionnaire?.instrument;
  const diaryTitle =
    instrument?.title || instrument?.name || "Participant Symptom Diary";
  return {
    recordTitle: diaryTitle,
    recordType: "ePRO Diary",
    recordScope: diaryTitle,
    recordVersion: formatInstrumentVersion(instrument),
    siteTimezone: timeZone,
    authenticatedSigner: {
      fullName: "",
      username: signerId || "Participant",
    },
    verifiedRole: "Participant",
    meaningOptions: EPRO_SIGNING_MEANINGS,
  };
}

const attestationContext = computed(() => {
  const signerId = String(sessionStore.session?.userId || "").trim();
  const timeZone = resolveSiteTimezone();
  return isConsentAction.value
    ? buildConsentAttestation(signerId, timeZone)
    : buildEproAttestation(signerId, timeZone);
});

async function handleSignatureSubmit(payload) {
  await verifyAndSubmitSignature(payload);
}

function clearModalError() {
  ui.modalError = "";
}

function restoreSignatureFocus() {
  return resolveSignatureRestoreTarget();
}

function restoreSignatureFallbackFocus() {
  return resolveSignatureFallbackTarget();
}
</script>

<style scoped>
.portal-signature-modal-host {
  --sig-primary-bg: var(--color-cadence-beacon);
  --sig-primary-border: var(--color-cadence-beacon);
  --sig-primary-text: var(--semantic-color-text-on-solid);
}
</style>
