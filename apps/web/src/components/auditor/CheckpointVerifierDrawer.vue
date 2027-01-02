<template>
  <ClinicalDrawer
    :is-open="isOpen"
    :teleport="false"
    size="lg"
    title="Verify Checkpoint Bundle"
    subtitle="Independently verify an exported audit stream against a signed checkpoint envelope."
    close-label="Close checkpoint verifier drawer"
    @close="handleClose"
  >
    <div
      class="provenance-drawer-body"
      data-testid="checkpoint-verifier-drawer"
    >
      <p class="provenance-drawer-intro">
        Leave Public Key (PEM) blank to verify against the host key
        (<code>host_configured_key</code>), or supply an external PEM key for
        mathematical verification only (<code>caller_supplied_key_only</code>).
        Bounded to
        <span class="tabular-nums">{{
          MAX_CHECKPOINT_VERIFY_ENTRIES.toLocaleString()
        }}</span>
        entries and 10 MiB.
      </p>

      <div
        v-if="validationError"
        class="modal-error"
        role="alert"
        data-testid="checkpoint-verify-error"
      >
        {{ validationError }}
      </div>

      <div class="modal-field">
        <div class="provenance-field-header">
          <label for="verify-checkpoint-json" class="modal-label"
            >Signed Checkpoint Envelope (JSON)</label
          >
          <button
            v-if="latestCheckpoint"
            type="button"
            class="provenance-link-btn"
            @click="loadLatestEnvelope"
          >
            Use Latest Envelope
          </button>
        </div>
        <textarea
          id="verify-checkpoint-json"
          v-model="checkpointJson"
          rows="5"
          class="modal-input provenance-mono-input"
          :placeholder="CHECKPOINT_JSON_PLACEHOLDER"
          data-testid="verify-checkpoint-json-input"
        />
      </div>

      <div class="modal-field">
        <div class="provenance-field-header">
          <label for="verify-entries-json" class="modal-label"
            >Exported Audit Entries (JSON Array)</label
          >
          <label class="provenance-file-trigger">
            <span>Upload JSON File</span>
            <input
              type="file"
              accept=".json,application/json"
              class="sr-only"
              @change="handleEntriesFileUpload"
            />
          </label>
        </div>
        <textarea
          id="verify-entries-json"
          v-model="entriesJson"
          rows="6"
          class="modal-input provenance-mono-input"
          :placeholder="ENTRIES_JSON_PLACEHOLDER"
          data-testid="verify-entries-json-input"
        />
      </div>

      <div class="modal-field">
        <div class="provenance-field-header">
          <label for="verify-public-pem" class="modal-label"
            >Public Key PEM (Optional — leave blank for host key)</label
          >
          <label class="provenance-file-trigger">
            <span>Upload PEM</span>
            <input
              type="file"
              accept=".pem,.pub,.txt"
              class="sr-only"
              @change="handlePemFileUpload"
            />
          </label>
        </div>
        <textarea
          id="verify-public-pem"
          v-model="publicKeyPem"
          rows="4"
          class="modal-input provenance-mono-input"
          placeholder="-----BEGIN PUBLIC KEY-----&#10;...&#10;-----END PUBLIC KEY-----"
          data-testid="verify-public-pem-input"
        />
      </div>

      <CheckpointVerificationResult
        v-if="verificationResult"
        :result="verificationResult"
      />
    </div>

    <template #footer>
      <button
        type="button"
        class="auditor-btn auditor-btn--secondary"
        :disabled="verifyMutation.isPending.value"
        @click="handleClose"
      >
        Close
      </button>
      <button
        type="button"
        class="auditor-btn auditor-btn--primary"
        :disabled="verifyMutation.isPending.value"
        data-testid="btn-submit-checkpoint-verify"
        @click="handleVerify"
      >
        {{
          verifyMutation.isPending.value
            ? "Verifying..."
            : "Verify Audit Stream"
        }}
      </button>
    </template>
  </ClinicalDrawer>
</template>

<script setup lang="ts">
import { ref, watch } from "vue";
import { ClinicalDrawer } from "ui/components";
import {
  formatKernelProvenanceError,
  MAX_CHECKPOINT_VERIFY_ENTRIES,
  useVerifyAuditCheckpointMutation,
  validateCheckpointVerifyPayload,
  type KernelAuditCheckpoint,
  type KernelAuditCheckpointVerification,
} from "../../composables/useKernelProvenanceQueries";
import CheckpointVerificationResult from "./CheckpointVerificationResult.vue";
import {
  parseAuditEntriesJson,
  parseCheckpointJson,
  parseUploadedAuditBundle,
} from "./checkpointBundleParser";

const CHECKPOINT_JSON_PLACEHOLDER =
  '{"checkpoint_id":"...","final_digest":"...","signature_base64":"..."}';
const ENTRIES_JSON_PLACEHOLDER = '[{"id":"...","sequence":1,"hash":"..."}]';

const props = defineProps<{
  isOpen: boolean;
  latestCheckpoint: KernelAuditCheckpoint | null;
}>();

const emit = defineEmits<{
  close: [];
}>();

const verifyMutation = useVerifyAuditCheckpointMutation();

const checkpointJson = ref("");
const entriesJson = ref("[]");
const publicKeyPem = ref("");
const validationError = ref<string | null>(null);
const verificationResult = ref<KernelAuditCheckpointVerification | null>(null);

function loadLatestEnvelope() {
  if (!props.latestCheckpoint) return;
  checkpointJson.value = JSON.stringify(props.latestCheckpoint, null, 2);
}

watch(
  () => props.isOpen,
  (open) => {
    if (!open) return;
    validationError.value = null;
    verificationResult.value = null;
    if (!checkpointJson.value.trim() && props.latestCheckpoint) {
      loadLatestEnvelope();
    }
  },
  { immediate: true }
);

function handleClose() {
  if (verifyMutation.isPending.value) return;
  emit("close");
}

async function handleEntriesFileUpload(event: Event) {
  const input = event.target as HTMLInputElement | null;
  const file = input?.files?.[0];
  if (!file) return;
  validationError.value = null;
  try {
    const parsed = parseUploadedAuditBundle(await file.text());
    if (parsed.error) {
      validationError.value = parsed.error;
    } else {
      if (parsed.checkpointText) checkpointJson.value = parsed.checkpointText;
      if (parsed.entriesText) entriesJson.value = parsed.entriesText;
    }
  } finally {
    if (input) input.value = "";
  }
}

async function handlePemFileUpload(event: Event) {
  const input = event.target as HTMLInputElement | null;
  const file = input?.files?.[0];
  if (!file) return;
  try {
    publicKeyPem.value = (await file.text()).trim();
  } finally {
    if (input) input.value = "";
  }
}

async function handleVerify() {
  validationError.value = null;
  verificationResult.value = null;

  const parsedCheckpoint = parseCheckpointJson(checkpointJson.value);
  if (!parsedCheckpoint) {
    validationError.value =
      "Signed checkpoint envelope must be a valid JSON object.";
    return;
  }

  const parsedEntries = parseAuditEntriesJson(entriesJson.value);
  if (!parsedEntries) {
    validationError.value =
      "Exported audit entries must be a valid JSON array.";
    return;
  }

  const trimmedPem = publicKeyPem.value.trim();
  const preflight = validateCheckpointVerifyPayload({
    checkpoint: parsedCheckpoint,
    entries: parsedEntries,
    public_key_pem: trimmedPem || null,
    expected_cutoff_at_utc: null,
  });

  if (!preflight.ok) {
    validationError.value =
      preflight.error ||
      "Verification payload exceeds the 10,000-entry or 10 MiB limit.";
    return;
  }

  try {
    verificationResult.value = await verifyMutation.mutateAsync({
      checkpoint: parsedCheckpoint,
      entries: parsedEntries,
      publicKeyPem: trimmedPem || null,
    });
  } catch (err: unknown) {
    validationError.value = formatKernelProvenanceError(
      err,
      "Checkpoint verification request failed."
    );
  }
}
</script>
