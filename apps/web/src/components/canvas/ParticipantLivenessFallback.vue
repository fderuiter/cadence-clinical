<template>
  <section
    id="inspector-liveness-fallback"
    class="liveness-panel"
    aria-labelledby="inspector-liveness-fallback-title"
  >
    <div class="liveness-header">
      <h3 id="inspector-liveness-fallback-title">
        Coordinator Liveness Verification
      </h3>
      <button
        id="btn-toggle-liveness-fallback"
        type="button"
        class="btn btn-secondary btn-sm"
        :disabled="!canIssue || issueMutation.isPending.value"
        @click="formOpen = !formOpen"
      >
        {{ formOpen ? "Cancel" : "Issue verification" }}
      </button>
    </div>

    <p
      v-if="!participant.site_id"
      id="liveness-fallback-site-note"
      class="note"
    >
      Assign a clinical site before issuing coordinator liveness verification.
    </p>
    <p v-else class="note">
      Issue a single-use 15-minute verification after confirming the
      participant's identity in person or on video.
    </p>

    <form
      v-if="formOpen && canIssue"
      id="inspector-liveness-fallback-form"
      class="liveness-form"
      @submit.prevent="openSignature"
    >
      <label for="liveness-fallback-reason">Verification reason</label>
      <textarea
        id="liveness-fallback-reason"
        v-model="reason"
        rows="2"
        placeholder="e.g. In-person photo ID verified during clinic visit (camera unavailable)"
      />
      <button
        id="btn-issue-liveness-fallback"
        type="submit"
        class="btn btn-primary"
        :disabled="issueMutation.isPending.value || !reason.trim()"
      >
        {{
          issueMutation.isPending.value
            ? "Staging verification..."
            : "Sign & issue verification"
        }}
      </button>
    </form>

    <div
      v-if="stagedConfirmation"
      id="liveness-fallback-confirmation"
      class="liveness-status liveness-status--success"
      role="status"
      aria-live="polite"
    >
      Coordinator verification staged for participant claim — valid until
      {{ stagedConfirmation.expiresDisplay }}.
    </div>

    <div
      v-if="errorMessage"
      id="liveness-fallback-error"
      class="liveness-status liveness-status--error"
      role="alert"
    >
      {{ errorMessage }}
    </div>

    <SignatureCaptureModal
      v-if="signatureOpen"
      :is-open="signatureOpen"
      :attestation="attestation"
      fallback-focus="#btn-toggle-liveness-fallback"
      :username="authStore.user?.username || ''"
      :signer-name="signerFullName"
      signer-role="Site CRC"
      :reasons="SIGNING_REASONS"
      :action-url="actionUrl"
      :semantic-action="SEMANTIC_ACTION"
      :on-sign="handleSignatureCompleted"
      @cancel="signatureOpen = false"
    />
  </section>
</template>

<script setup lang="ts">
import { QueryClient, useMutation } from "@tanstack/vue-query";
import { computed, ref, watch } from "vue";
import { formatClinicalInstant } from "ui/clinical";
import { buildWorkspaceAttestation } from "../../features/signatures/attestation";
import { useAuthStore } from "../../stores/auth";
import type { CanvasParticipant } from "../../stores/studyCanvas";
import { issueCoordinatorLivenessFallbackAction } from "../../features/livenessFallback";
import { defineLazyOverlay } from "../../utils/lazyOverlay";

const SignatureCaptureModal = defineLazyOverlay(
  () => import("../SignatureCaptureModal.vue")
);
const fallbackQueryClient = new QueryClient({
  defaultOptions: { mutations: { retry: false } },
});

const SEMANTIC_ACTION = "beacon.consent.liveness_fallback";
const SIGNING_REASONS = [
  "I verified the participant's identity in person or via video visit",
  "COORDINATOR_VERIFICATION",
  "APPROVAL",
];

const props = defineProps<{
  studyCode: string;
  participant: CanvasParticipant;
}>();

const authStore = useAuthStore();
const formOpen = ref(false);
const signatureOpen = ref(false);
const reason = ref("");
const errorMessage = ref("");
const stagedConfirmation = ref<{ expiresDisplay: string } | null>(null);

const studyKey = computed(
  () => props.participant.study_id || props.studyCode || ""
);
const canIssue = computed(
  () =>
    Boolean(studyKey.value) &&
    Boolean(props.participant.id) &&
    Boolean(props.participant.site_id)
);
const actionUrl = computed(
  () =>
    `/api/v1/beacon/studies/${encodeURIComponent(studyKey.value)}/participants/${encodeURIComponent(props.participant.id)}/consent/liveness-fallback`
);

const signerFullName = computed(() => {
  const identity = authStore.user;
  if (!identity) return "";
  const full = [identity.firstName, identity.lastName]
    .filter(Boolean)
    .join(" ")
    .trim();
  return full || identity.username || "";
});

const attestation = computed(() => {
  const record = props.participant as { subject_code?: string; code?: string };
  const label = record.subject_code || record.code || "Study Participant";
  return buildWorkspaceAttestation({
    authStore,
    username: authStore.user?.username || "",
    signerName: signerFullName.value,
    verifiedRole: "Site CRC",
    recordTitle: `Coordinator Liveness Verification · ${label}`,
    recordType: "eConsent Identity Verification",
    recordVersion: "Single-use 15-minute fallback",
    recordScope: props.participant.site_id || undefined,
    reasons: SIGNING_REASONS,
  });
});

const issueMutation = useMutation(
  {
    mutationFn: (input: { sigToken: string; reasonText: string }) =>
      issueCoordinatorLivenessFallbackAction({
        studyKey: studyKey.value,
        participantKey: props.participant.id,
        siteKey: props.participant.site_id || "",
        reasonText: input.reasonText,
        sigToken: input.sigToken,
      }),
  },
  fallbackQueryClient
);

watch(
  () => props.participant.id,
  () => {
    formOpen.value = false;
    signatureOpen.value = false;
    reason.value = "";
    errorMessage.value = "";
    stagedConfirmation.value = null;
  }
);

function openSignature() {
  if (!canIssue.value || !reason.value.trim()) return;
  errorMessage.value = "";
  signatureOpen.value = true;
}

async function handleSignatureCompleted(
  sigToken: string,
  signingReason: string
) {
  const reasonText = reason.value.trim() || signingReason;
  errorMessage.value = "";
  try {
    const response = await issueMutation.mutateAsync({ sigToken, reasonText });
    const rawExpiry =
      response?.expires_at_utc ||
      response?.expires_at ||
      new Date(Date.now() + 15 * 60 * 1000).toISOString();
    stagedConfirmation.value = {
      expiresDisplay: formatClinicalInstant(rawExpiry, { fallback: rawExpiry }),
    };
    signatureOpen.value = false;
    formOpen.value = false;
    reason.value = "";
    return { kind: "signed" as const };
  } catch (err) {
    const message =
      err instanceof Error && err.message
        ? err.message
        : "Could not issue coordinator liveness verification.";
    errorMessage.value = message;
    return { status: "FAILED" as const, message };
  }
}
</script>

<style scoped>
.liveness-panel {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding-top: 10px;
  border-top: 1px solid var(--border);
}
.liveness-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
}
.liveness-header h3 {
  margin: 0;
  font-size: 0.95rem;
}
.liveness-form {
  display: flex;
  flex-direction: column;
  gap: 6px;
}
.liveness-form textarea {
  padding: 6px 8px;
  border: 1px solid var(--border);
  border-radius: 4px;
}
.liveness-status {
  padding: 8px 10px;
  border-radius: 4px;
  font-size: 0.85rem;
  line-height: 1.4;
}
.liveness-status--success {
  background: var(--semantic-color-success-bg-soft, #ecfdf5);
  color: var(--semantic-color-success-dark, #065f46);
  border: 1px solid var(--semantic-color-success, #059669);
}
.liveness-status--error {
  background: var(--semantic-color-error-bg-soft, #fef2f2);
  color: var(--semantic-color-error-text-dark, #991b1b);
  border: 1px solid var(--semantic-color-error, #dc2626);
}
.note {
  margin: 0;
  color: var(--neutral-dark);
  font-size: 0.85rem;
}
</style>
