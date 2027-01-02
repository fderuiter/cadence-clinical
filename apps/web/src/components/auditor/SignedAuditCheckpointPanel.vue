<template>
  <section
    class="provenance-section"
    aria-label="Signed Audit Checkpoint Provenance"
    data-testid="signed-checkpoint-panel"
  >
    <div
      v-if="checkpointQuery.isLoading.value"
      class="provenance-state"
      role="status"
    >
      <div class="spinner" />
      <span>Loading latest ECDSA-P256-SHA256 audit checkpoint envelope...</span>
    </div>

    <div
      v-else-if="isForbiddenError"
      class="auditor-portal__error"
      role="alert"
      data-testid="checkpoint-forbidden-alert"
    >
      <strong>Access Restricted:</strong> {{ errorMessage }}
    </div>

    <EmptyState
      v-else-if="isNotFoundError"
      icon="shield-check"
      title="No Signed Audit Checkpoint Sealed Yet"
      message="No asymmetrically signed audit checkpoint has been sealed for this tenant yet. Once the kernel seals an audit checkpoint, its cryptographic envelope will appear here. You can still verify an exported checkpoint bundle below."
      data-testid="checkpoint-empty-state"
    >
      <template #action>
        <button
          type="button"
          class="auditor-btn auditor-btn--primary"
          data-testid="btn-open-checkpoint-verifier-empty"
          @click="verifierOpen = true"
        >
          Verify Checkpoint Bundle
        </button>
        <button
          type="button"
          class="auditor-btn auditor-btn--secondary"
          @click="checkpointQuery.refetch()"
        >
          Refresh
        </button>
      </template>
    </EmptyState>

    <div
      v-else-if="checkpointQuery.isError.value"
      class="auditor-portal__error"
      role="alert"
      data-testid="checkpoint-error-alert"
    >
      <strong>Unable to Load Checkpoint:</strong> {{ errorMessage }}
    </div>

    <ClinicalRecordCard
      v-else-if="checkpoint"
      density="comfortable"
      title="Latest Signed Audit Checkpoint"
      :subtitle="`Asymmetrically signed audit seal · Envelope ${checkpoint.envelope_version}`"
      :fields="checkpointFields"
      card-class="provenance-checkpoint-card"
      data-testid="latest-checkpoint-card"
    >
      <template #status>
        <span class="provenance-seal-status">{{ checkpoint.algorithm }}</span>
      </template>

      <template #field-entry_count>
        <span class="tabular-nums">{{ formattedEntryCount }}</span>
      </template>

      <template #field-cutoff_at_utc>
        <ClinicalTimestamp
          :value="checkpoint.cutoff_at_utc"
          :time-zone="localTimeZone"
        />
      </template>

      <template #field-sealed_at_utc>
        <ClinicalTimestamp
          :value="checkpoint.sealed_at_utc"
          :time-zone="localTimeZone"
        />
      </template>

      <template #field-final_digest>
        <code class="provenance-digest tabular-nums">{{
          checkpoint.final_digest
        }}</code>
      </template>

      <template #footer>
        <button
          type="button"
          class="auditor-btn auditor-btn--secondary"
          :disabled="checkpointQuery.isFetching.value"
          @click="checkpointQuery.refetch()"
        >
          {{ checkpointQuery.isFetching.value ? "Refreshing..." : "Refresh" }}
        </button>
        <button
          type="button"
          class="auditor-btn auditor-btn--secondary"
          data-testid="btn-download-checkpoint-json"
          @click="handleDownloadEnvelope"
        >
          Download JSON Envelope
        </button>
        <button
          type="button"
          class="auditor-btn auditor-btn--primary"
          data-testid="btn-open-checkpoint-verifier"
          @click="verifierOpen = true"
        >
          Verify Checkpoint Bundle
        </button>
      </template>
    </ClinicalRecordCard>

    <CheckpointVerifierDrawer
      :is-open="verifierOpen"
      :latest-checkpoint="checkpoint"
      @close="verifierOpen = false"
    />
  </section>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import {
  ClinicalRecordCard,
  ClinicalTimestamp,
  EmptyState,
} from "ui/components";
import {
  formatKernelProvenanceError,
  getKernelErrorStatus,
  triggerBrowserDownload,
  useLatestAuditCheckpointQuery,
} from "../../composables/useKernelProvenanceQueries";
import CheckpointVerifierDrawer from "./CheckpointVerifierDrawer.vue";

const localTimeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";

const checkpointQuery = useLatestAuditCheckpointQuery();
const verifierOpen = ref(false);

const checkpoint = computed(() => checkpointQuery.data.value ?? null);

const errorStatus = computed(() =>
  getKernelErrorStatus(checkpointQuery.error.value)
);

const isNotFoundError = computed(
  () => checkpointQuery.isError.value && errorStatus.value === 404
);

const isForbiddenError = computed(
  () => checkpointQuery.isError.value && errorStatus.value === 403
);

const errorMessage = computed(() =>
  checkpointQuery.error.value
    ? formatKernelProvenanceError(
        checkpointQuery.error.value,
        "Unable to load the latest signed audit checkpoint."
      )
    : ""
);

const formattedEntryCount = computed(() => {
  const raw = checkpoint.value?.entry_count;
  const num = Number(raw ?? 0);
  return Number.isFinite(num) ? num.toLocaleString() : String(raw ?? "0");
});

const checkpointFields = computed(() => {
  const cp = checkpoint.value;
  if (!cp) return [];
  return [
    { key: "algorithm", label: "Signature Algorithm", value: cp.algorithm },
    { key: "key_id", label: "Signing Key ID", value: cp.key_id, mono: true },
    {
      key: "chain_id",
      label: "Audit Chain ID",
      value: cp.chain_id,
      mono: true,
    },
    {
      key: "entry_count",
      label: "Sealed Entry Count",
      value: formattedEntryCount.value,
      numeric: true,
    },
    { key: "sealed_by", label: "Sealed By", value: cp.sealed_by },
    {
      key: "envelope_version",
      label: "Envelope Version",
      value: cp.envelope_version,
      mono: true,
    },
    {
      key: "cutoff_at_utc",
      label: "Cutoff Time (UTC / Local)",
      value: cp.cutoff_at_utc,
    },
    {
      key: "sealed_at_utc",
      label: "Sealed At (UTC / Local)",
      value: cp.sealed_at_utc,
    },
    {
      key: "final_digest",
      label: "Final Chain Digest",
      value: cp.final_digest,
      mono: true,
      fullWidth: true,
    },
  ];
});

function handleDownloadEnvelope() {
  if (!checkpoint.value) return;
  const safeChain = checkpoint.value.chain_id
    .replace(/[^a-zA-Z0-9._-]+/g, "-")
    .slice(0, 48);
  const filename = `audit-checkpoint-${safeChain || "latest"}.json`;
  const json = JSON.stringify(checkpoint.value, null, 2);
  const blob = new Blob([json], { type: "application/json" });
  triggerBrowserDownload(blob, filename);
}
</script>
