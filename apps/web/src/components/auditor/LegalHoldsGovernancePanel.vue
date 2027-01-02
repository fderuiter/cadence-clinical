<template>
  <div class="provenance-stack" data-testid="legal-holds-governance-panel">
    <!-- Legal Holds Section -->
    <section class="binders-card" aria-labelledby="legal-holds-heading">
      <div class="binders-card__header">
        <h2 id="legal-holds-heading" class="binders-card__title">
          Legal Holds
        </h2>
        <div class="provenance-toolbar">
          <label for="toggle-released-holds" class="provenance-checkbox-label">
            <input
              id="toggle-released-holds"
              v-model="includeReleased"
              type="checkbox"
              class="provenance-checkbox"
              data-testid="toggle-released-holds"
            />
            <span>Show Released History</span>
          </label>

          <ClinicalGatedAction
            :permitted="canPlaceHold"
            :reason="placeGateReason"
          >
            <template #default="{ disabled }">
              <button
                type="button"
                class="auditor-btn auditor-btn--primary"
                :disabled="disabled"
                data-testid="btn-place-legal-hold"
                @click="openPlaceModal"
              >
                Place Legal Hold
              </button>
            </template>
          </ClinicalGatedAction>
        </div>
      </div>

      <div
        v-if="mutationError"
        class="provenance-inline-alert"
        role="alert"
        data-testid="legal-hold-mutation-error"
      >
        <strong>Governance Action Failed:</strong> {{ mutationError }}
      </div>

      <div
        v-if="holdsQuery.isLoading.value"
        class="binders-card__empty"
        role="status"
      >
        <div class="spinner" />
        <span>Loading legal holds from Cadence Core...</span>
      </div>

      <div
        v-else-if="holdsQuery.isError.value"
        class="provenance-inline-alert"
        role="alert"
        data-testid="legal-holds-error"
      >
        <strong>Unable to Load Legal Holds:</strong> {{ holdsErrorMessage }}
      </div>

      <div v-else-if="holds.length === 0" class="provenance-empty-wrap">
        <EmptyState
          icon="shield-check"
          title="No Legal Holds Recorded"
          :message="
            includeReleased
              ? 'No active or historical legal holds exist for this tenant.'
              : 'No active legal holds are currently in effect. Toggle Show Released History to inspect historical holds.'
          "
        />
      </div>

      <div v-else class="binders-table-wrap">
        <ClinicalDataTable
          :columns="legalHoldColumns"
          :data="holds"
          row-key="hold_id"
          caption="Legal holds governing record disposition"
          :row-class="getHoldRowClass"
          data-testid="legal-holds-table"
        >
          <template #cell-scope_key="{ row }">
            <span class="tabular-nums">{{ row.scope_key }}</span>
          </template>
          <template #cell-status="{ row }">
            <span
              :class="
                isHoldActive(row)
                  ? 'provenance-status--active'
                  : 'provenance-status--released'
              "
            >
              {{ row.status }}
            </span>
          </template>
          <template #cell-placed_at_utc="{ row }">
            <ClinicalTimestamp
              :value="row.placed_at_utc"
              :time-zone="localTimeZone"
            />
          </template>
          <template #cell-actions="{ row }">
            <div class="provenance-row-actions">
              <ClinicalGatedAction
                v-if="isHoldActive(row)"
                :permitted="canReleaseHold"
                :reason="releaseGateReason"
              >
                <template #default="{ disabled }">
                  <button
                    type="button"
                    class="auditor-btn auditor-btn--secondary provenance-btn-sm"
                    :disabled="disabled"
                    :data-testid="`btn-release-hold-${row.hold_id}`"
                    @click="openReleaseModal(row)"
                  >
                    Release Hold
                  </button>
                </template>
              </ClinicalGatedAction>
              <span v-else class="provenance-muted-dash" aria-label="Released">
                —
              </span>
            </div>
          </template>
        </ClinicalDataTable>
      </div>
    </section>

    <DispositionDecisionsCard
      :local-time-zone="localTimeZone"
      @inspect="selectedDecision = $event"
    />

    <PlaceLegalHoldModal
      :is-open="showPlaceModal"
      :default-study-code="defaultStudyCode"
      @close="showPlaceModal = false"
      @mutation-error="mutationError = $event"
    />

    <ReleaseLegalHoldModal
      :target="releaseTarget"
      @close="releaseTarget = null"
      @mutation-error="mutationError = $event"
    />

    <DispositionProvenanceDrawer
      :decision="selectedDecision"
      @close="selectedDecision = null"
    />
  </div>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import {
  ClinicalDataTable,
  ClinicalGatedAction,
  ClinicalTimestamp,
  EmptyState,
} from "ui/components";
import {
  formatKernelProvenanceError,
  useLegalHoldCapabilitiesQuery,
  useLegalHoldsQuery,
  type KernelDispositionDecision,
  type KernelLegalHold,
} from "../../composables/useKernelProvenanceQueries";
import DispositionDecisionsCard from "./DispositionDecisionsCard.vue";
import DispositionProvenanceDrawer from "./DispositionProvenanceDrawer.vue";
import PlaceLegalHoldModal from "./PlaceLegalHoldModal.vue";
import ReleaseLegalHoldModal from "./ReleaseLegalHoldModal.vue";

withDefaults(
  defineProps<{
    defaultStudyCode?: string;
  }>(),
  {
    defaultStudyCode: "ONC-2026-041",
  }
);

const localTimeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";

const includeReleased = ref(false);
const holdsQuery = useLegalHoldsQuery(includeReleased);
const capabilitiesQuery = useLegalHoldCapabilitiesQuery();

const holds = computed(() => holdsQuery.data.value ?? []);
const canPlaceHold = computed(
  () => capabilitiesQuery.data.value?.canPlace === true
);
const canReleaseHold = computed(
  () => capabilitiesQuery.data.value?.canRelease === true
);
const placeGateReason = computed(
  () =>
    capabilitiesQuery.data.value?.placeReason ||
    "Placing a legal hold requires QA custodian governance authority."
);
const releaseGateReason = computed(
  () =>
    capabilitiesQuery.data.value?.releaseReason ||
    "Releasing a legal hold requires QA custodian governance authority."
);
const holdsErrorMessage = computed(() =>
  holdsQuery.error.value
    ? formatKernelProvenanceError(
        holdsQuery.error.value,
        "Unable to load legal holds."
      )
    : ""
);

const mutationError = ref<string | null>(null);
const selectedDecision = ref<KernelDispositionDecision | null>(null);
const showPlaceModal = ref(false);
const releaseTarget = ref<KernelLegalHold | null>(null);

const legalHoldColumns = [
  { key: "scope", label: "Scope" },
  { key: "scope_key", label: "Scope Key", cardRole: "identifier" as const },
  { key: "status", label: "Status", cardRole: "status" as const },
  { key: "reason", label: "Reason" },
  { key: "placed_by", label: "Placed By" },
  { key: "placed_at_utc", label: "Placed At (UTC / Local)" },
  { key: "actions", label: "Actions", align: "right" as const },
];

function isHoldActive(hold: KernelLegalHold): boolean {
  return String(hold.status || "").toLowerCase() === "active";
}

function getHoldRowClass(row: KernelLegalHold): string {
  return isHoldActive(row) ? "" : "provenance-row--released";
}

function openPlaceModal() {
  mutationError.value = null;
  showPlaceModal.value = true;
}

function openReleaseModal(hold: KernelLegalHold) {
  mutationError.value = null;
  releaseTarget.value = hold;
}
</script>
