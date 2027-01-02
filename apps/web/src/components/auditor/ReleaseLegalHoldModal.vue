<template>
  <ClinicalModal
    v-if="target && !showSignature"
    :is-open="true"
    :teleport="false"
    :dismissible="!releaseHoldMutation.isPending.value"
    size="sm"
    title="Release Legal Hold"
    aria-label="Release Legal Hold Modal"
    close-label="Close release legal hold dialog"
    @close="handleClose"
  >
    <p class="modal-subtitle">
      Appends an immutable release event for
      <strong>{{ target.scope }} {{ target.scope_key }}</strong
      >. Historical hold evidence remains permanently retained.
    </p>

    <div v-if="formError" class="modal-error" role="alert">
      {{ formError }}
    </div>

    <div class="modal-field">
      <label for="release-hold-reason" class="modal-label">
        Release Rationale (X-Change-Reason)
      </label>
      <textarea
        id="release-hold-reason"
        v-model="reason"
        rows="3"
        class="modal-input"
        placeholder="Regulatory inquiry closed; retention review complete"
        data-testid="release-hold-reason-input"
      />
    </div>

    <template #footer>
      <button
        type="button"
        class="auditor-btn auditor-btn--secondary"
        @click="handleClose"
      >
        Cancel
      </button>
      <button
        type="button"
        class="auditor-btn auditor-btn--primary"
        data-testid="btn-continue-release-sign"
        @click="proceedToSignature"
      >
        Continue to Sign
      </button>
    </template>
  </ClinicalModal>

  <SignatureCaptureModal
    v-if="target && showSignature"
    :is-open="showSignature"
    :attestation="attestation"
    :action-url="`/api/v1/kernel/governance/legal-holds/${target.hold_id}/release`"
    :semantic-action="CAPABILITY_LEGAL_HOLD_RELEASE"
    :on-sign="handleSignedRelease"
    @cancel="showSignature = false"
    @success="handleClose"
  />
</template>

<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { ClinicalModal } from "ui/components";
import {
  CAPABILITY_LEGAL_HOLD_RELEASE,
  createLegalHoldIdempotencyKey,
  formatKernelProvenanceError,
  useReleaseLegalHoldMutation,
  type KernelLegalHold,
} from "../../composables/useKernelProvenanceQueries";
import SignatureCaptureModal from "../../features/signatures/components/SignatureCaptureModal.vue";
import { useAuthStore } from "../../stores/auth.js";
import { buildReleaseLegalHoldAttestation } from "./legalHoldAttestation";

const props = defineProps<{
  target: KernelLegalHold | null;
}>();

const emit = defineEmits<{
  close: [];
  "mutation-error": [message: string | null];
}>();

const authStore = useAuthStore();
const releaseHoldMutation = useReleaseLegalHoldMutation();

const showSignature = ref(false);
const reason = ref("");
const formError = ref<string | null>(null);

let pendingSubmission: {
  holdId: string;
  reason: string;
  idempotencyKey: string;
} | null = null;

watch(
  () => props.target,
  (nextTarget) => {
    if (!nextTarget) return;
    pendingSubmission = null;
    formError.value = null;
    showSignature.value = false;
    reason.value = "";
  }
);

const attestation = computed(() =>
  buildReleaseLegalHoldAttestation(
    authStore as unknown as Record<string, unknown>,
    props.target?.scope || "Study",
    props.target?.scope_key || "",
    props.target?.hold_id || ""
  )
);

function handleClose() {
  pendingSubmission = null;
  showSignature.value = false;
  formError.value = null;
  emit("close");
}

function proceedToSignature() {
  formError.value = null;
  if (!reason.value.trim()) {
    formError.value = "A release rationale is required under 21 CFR Part 11.";
    return;
  }
  showSignature.value = true;
}

async function handleSignedRelease(sigToken: string) {
  if (!props.target) {
    throw new Error("No legal hold selected for release.");
  }
  emit("mutation-error", null);
  const trimmedReason = reason.value.trim();
  if (
    !pendingSubmission ||
    pendingSubmission.holdId !== props.target.hold_id ||
    pendingSubmission.reason !== trimmedReason
  ) {
    pendingSubmission = {
      holdId: props.target.hold_id,
      reason: trimmedReason,
      idempotencyKey: createLegalHoldIdempotencyKey("release"),
    };
  }
  const { idempotencyKey } = pendingSubmission;
  try {
    const result = await releaseHoldMutation.mutateAsync({
      holdId: props.target.hold_id,
      reason: trimmedReason,
      idempotencyKey,
      sigToken,
    });
    pendingSubmission = null;
    return result;
  } catch (err: unknown) {
    const formatted = formatKernelProvenanceError(
      err,
      "Unable to release legal hold."
    );
    emit("mutation-error", formatted);
    throw new Error(formatted, { cause: err });
  }
}
</script>
