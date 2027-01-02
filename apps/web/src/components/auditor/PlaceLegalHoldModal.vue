<template>
  <ClinicalModal
    v-if="isOpen && !showSignature"
    :is-open="true"
    :teleport="false"
    :dismissible="!placeHoldMutation.isPending.value"
    size="sm"
    title="Place Legal Hold"
    aria-label="Place Legal Hold Modal"
    close-label="Close place legal hold dialog"
    @close="handleClose"
  >
    <p class="modal-subtitle">
      Blocks record disposition over the selected governance scope. Requires 21
      CFR Part 11 step-up electronic signature attestation.
    </p>

    <div v-if="formError" class="modal-error" role="alert">
      {{ formError }}
    </div>

    <div class="modal-field">
      <label for="legal-hold-scope" class="modal-label">Hold Scope</label>
      <select
        id="legal-hold-scope"
        v-model="form.scope"
        class="modal-input"
        data-testid="place-hold-scope-select"
      >
        <option v-for="scope in LEGAL_HOLD_SCOPES" :key="scope" :value="scope">
          {{ scope }}
        </option>
      </select>
    </div>

    <div class="modal-field">
      <label for="legal-hold-scope-key" class="modal-label">Scope Key</label>
      <input
        id="legal-hold-scope-key"
        v-model="form.scopeKey"
        type="text"
        class="modal-input"
        :placeholder="scopeKeyPlaceholder"
        data-testid="place-hold-scope-key-input"
      />
    </div>

    <div class="modal-field">
      <label for="legal-hold-reason" class="modal-label">
        Reason for Legal Hold (X-Change-Reason)
      </label>
      <textarea
        id="legal-hold-reason"
        v-model="form.reason"
        rows="3"
        class="modal-input"
        placeholder="FDA BIMO inspection preservation notice"
        data-testid="place-hold-reason-input"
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
        data-testid="btn-continue-place-sign"
        @click="proceedToSignature"
      >
        Continue to Sign
      </button>
    </template>
  </ClinicalModal>

  <SignatureCaptureModal
    v-if="isOpen && showSignature"
    :is-open="showSignature"
    :attestation="attestation"
    action-url="/api/v1/kernel/governance/legal-holds"
    :semantic-action="CAPABILITY_LEGAL_HOLD_PLACE"
    :on-sign="handleSignedPlace"
    @cancel="showSignature = false"
    @success="handleClose"
  />
</template>

<script setup lang="ts">
import { computed, reactive, ref, watch } from "vue";
import { ClinicalModal } from "ui/components";
import {
  CAPABILITY_LEGAL_HOLD_PLACE,
  createLegalHoldIdempotencyKey,
  formatKernelProvenanceError,
  LEGAL_HOLD_SCOPES,
  usePlaceLegalHoldMutation,
  type LegalHoldScope,
} from "../../composables/useKernelProvenanceQueries";
import SignatureCaptureModal from "../../features/signatures/components/SignatureCaptureModal.vue";
import { useAuthStore } from "../../stores/auth.js";
import { buildPlaceLegalHoldAttestation } from "./legalHoldAttestation";

const props = defineProps<{
  isOpen: boolean;
  defaultStudyCode: string;
}>();

const emit = defineEmits<{
  close: [];
  "mutation-error": [message: string | null];
}>();

const authStore = useAuthStore();
const placeHoldMutation = usePlaceLegalHoldMutation();

const showSignature = ref(false);
const formError = ref<string | null>(null);
const form = reactive<{
  scope: LegalHoldScope;
  scopeKey: string;
  reason: string;
}>({
  scope: "Study",
  scopeKey: props.defaultStudyCode,
  reason: "",
});

let pendingSubmission: {
  scope: LegalHoldScope;
  scopeKey: string;
  reason: string;
  idempotencyKey: string;
} | null = null;

watch(
  () => props.isOpen,
  (open) => {
    if (!open) return;
    pendingSubmission = null;
    formError.value = null;
    showSignature.value = false;
    form.scope = "Study";
    form.scopeKey = props.defaultStudyCode || "";
    form.reason = "";
  }
);

const scopeKeyPlaceholder = computed(() => {
  const placeholders: Record<LegalHoldScope, string> = {
    Tenant: "tenant-primary",
    Study: props.defaultStudyCode || "ONC-2026-041",
    Subject: "SUBJ-101-004",
    RecordClass: "eCRF-Audit",
  };
  return placeholders[form.scope] || "Scope identifier";
});

const attestation = computed(() =>
  buildPlaceLegalHoldAttestation(
    authStore as unknown as Record<string, unknown>,
    form.scope,
    form.scopeKey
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
  if (!form.scopeKey.trim()) {
    formError.value = "A scope key is required to place a legal hold.";
    return;
  }
  if (!form.reason.trim()) {
    formError.value = "A reason for change is required under 21 CFR Part 11.";
    return;
  }
  showSignature.value = true;
}

async function handleSignedPlace(sigToken: string) {
  emit("mutation-error", null);
  const reason = form.reason.trim();
  const scopeKey = form.scopeKey.trim();
  if (
    !pendingSubmission ||
    pendingSubmission.scope !== form.scope ||
    pendingSubmission.scopeKey !== scopeKey ||
    pendingSubmission.reason !== reason
  ) {
    pendingSubmission = {
      scope: form.scope,
      scopeKey,
      reason,
      idempotencyKey: createLegalHoldIdempotencyKey("place"),
    };
  }
  const { idempotencyKey } = pendingSubmission;
  try {
    const result = await placeHoldMutation.mutateAsync({
      scope: form.scope,
      scopeKey,
      reason,
      idempotencyKey,
      sigToken,
    });
    pendingSubmission = null;
    return result;
  } catch (err: unknown) {
    const formatted = formatKernelProvenanceError(
      err,
      "Unable to place legal hold."
    );
    emit("mutation-error", formatted);
    throw new Error(formatted, { cause: err });
  }
}
</script>
