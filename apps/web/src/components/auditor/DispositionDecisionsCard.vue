<template>
  <section class="binders-card" aria-labelledby="disposition-decisions-heading">
    <div class="binders-card__header">
      <h2 id="disposition-decisions-heading" class="binders-card__title">
        Retained Disposition Decisions
      </h2>
    </div>

    <div
      v-if="dispositionsQuery.isLoading.value"
      class="binders-card__empty"
      role="status"
    >
      <div class="spinner" />
      <span>Loading retained disposition decisions...</span>
    </div>

    <div
      v-else-if="dispositionsQuery.isError.value"
      class="provenance-inline-alert"
      role="alert"
      data-testid="disposition-decisions-error"
    >
      <strong>Unable to Load Disposition Decisions:</strong>
      {{ errorMessage }}
    </div>

    <div v-else-if="dispositions.length === 0" class="provenance-empty-wrap">
      <EmptyState
        icon="clipboard-list"
        title="No Retained Disposition Decisions"
        message="No record disposition evaluations have been recorded against the legal-hold guard for this tenant yet."
      />
    </div>

    <div v-else class="binders-table-wrap">
      <ClinicalDataTable
        :columns="dispositionColumns"
        :data="dispositions"
        row-key="decision_id"
        caption="Retained disposition decisions evaluated against the legal-hold guard"
        data-testid="disposition-decisions-table"
      >
        <template #cell-scope="{ row }">
          <span class="tabular-nums">{{ row.scope }} {{ row.scope_key }}</span>
        </template>
        <template #cell-decided_at_utc="{ row }">
          <ClinicalTimestamp
            :value="row.decided_at_utc"
            :time-zone="localTimeZone"
          />
        </template>
        <template #cell-actions="{ row }">
          <button
            type="button"
            class="provenance-link-btn"
            :data-testid="`btn-inspect-hold-${row.decision_id}`"
            @click="$emit('inspect', row)"
          >
            Inspect Hold
          </button>
        </template>
      </ClinicalDataTable>
    </div>
  </section>
</template>

<script setup lang="ts">
import { computed } from "vue";
import {
  ClinicalDataTable,
  ClinicalTimestamp,
  EmptyState,
} from "ui/components";
import {
  formatKernelProvenanceError,
  useDispositionDecisionsQuery,
  type KernelDispositionDecision,
} from "../../composables/useKernelProvenanceQueries";

defineProps<{
  localTimeZone: string;
}>();

defineEmits<{
  inspect: [decision: KernelDispositionDecision];
}>();

const dispositionsQuery = useDispositionDecisionsQuery();
const dispositions = computed(() => dispositionsQuery.data.value ?? []);

const errorMessage = computed(() =>
  dispositionsQuery.error.value
    ? formatKernelProvenanceError(
        dispositionsQuery.error.value,
        "Unable to load disposition decisions."
      )
    : ""
);

const dispositionColumns = [
  { key: "scope", label: "Scope", cardRole: "identifier" as const },
  { key: "record_class", label: "Record Class" },
  { key: "operation", label: "Operation" },
  { key: "decision", label: "Decision", cardRole: "status" as const },
  { key: "reason", label: "Reason" },
  { key: "actor_id", label: "Actor" },
  { key: "decided_at_utc", label: "Decided At (UTC / Local)" },
  { key: "actions", label: "Provenance", align: "right" as const },
];
</script>
