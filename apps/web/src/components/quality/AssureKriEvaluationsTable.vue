<script setup lang="ts">
import { ClinicalDataTable } from "ui/components";
import type { KriSignalEvaluationSummary } from "../../composables/useAssureKriQueries";
import { formatUtcTimestamp } from "./assureQualityFormatting";
import {
  KRI_EVALUATION_COLUMNS,
  formatRatePercent,
  formatScore,
  formatSignalSummary,
  formatSignedDelta,
  signalToneClass,
} from "./assureKriFormatting";

export interface KriEvaluationTableRow extends KriSignalEvaluationSummary {
  policy_label: string;
}

defineProps<{
  rows: readonly KriEvaluationTableRow[];
  hasPolicies: boolean;
  canWriteKri: boolean;
  canEvaluateKri: boolean;
}>();

defineEmits<{
  (e: "new-policy"): void;
  (e: "map-measure"): void;
  (e: "evaluate-signals"): void;
  (e: "select-evaluation", row: KriEvaluationTableRow): void;
}>();
</script>

<template>
  <section class="assure-card" aria-labelledby="assure-kri-evaluations-heading">
    <div class="assure-card-header">
      <h2 id="assure-kri-evaluations-heading" class="assure-card-title">
        KRI Signal Evaluations
      </h2>
      <div class="assure-header-actions">
        <button
          v-if="canWriteKri"
          id="btn-new-kri-policy"
          type="button"
          class="assure-btn assure-btn-secondary"
          @click="$emit('new-policy')"
        >
          New KRI Policy
        </button>
        <button
          v-if="canWriteKri"
          id="btn-map-kri-measure"
          type="button"
          class="assure-btn assure-btn-secondary"
          :disabled="!hasPolicies"
          @click="$emit('map-measure')"
        >
          Map Measure
        </button>
        <button
          v-if="canEvaluateKri"
          id="btn-evaluate-kri-signals"
          type="button"
          class="assure-btn assure-btn-primary"
          :disabled="!hasPolicies"
          @click="$emit('evaluate-signals')"
        >
          Evaluate Signals
        </button>
      </div>
    </div>
    <div class="assure-card-body">
      <ClinicalDataTable
        plain
        density="compact"
        :interactive-rows="true"
        title="KRI Signal Evaluations"
        aria-label="KRI Signal Evaluations"
        :columns="KRI_EVALUATION_COLUMNS"
        :data="[...rows]"
        row-key="evaluation_id"
        empty-message="No KRI signal evaluations recorded for this study."
        @row-click="$emit('select-evaluation', $event)"
      >
        <template #cell-policy_label="{ row }">
          <span class="assure-tabular">{{ row.policy_label }}</span>
        </template>
        <template #cell-snapshot_label="{ row }">
          <span class="assure-tabular">{{ row.snapshot_label }}</span>
        </template>
        <template #cell-study_mean_rate="{ row }">
          <span class="assure-tabular">
            {{ formatRatePercent(row.study_mean_rate) }}
          </span>
        </template>
        <template #cell-composite_risk_score="{ row }">
          <span class="assure-tabular">
            {{ formatScore(row.composite_risk_score) }}
          </span>
        </template>
        <template #cell-delta_from_prior_composite_score="{ row }">
          <span class="assure-tabular" :class="signalToneClass(row)">
            {{ formatSignedDelta(row.delta_from_prior_composite_score) }}
          </span>
        </template>
        <template #cell-signals="{ row }">
          <span :class="signalToneClass(row)">
            {{ formatSignalSummary(row) }}
          </span>
        </template>
        <template #cell-evaluated_at_utc="{ row }">
          <span class="assure-tabular">
            {{ formatUtcTimestamp(row.evaluated_at_utc) }}
          </span>
        </template>
      </ClinicalDataTable>
    </div>
  </section>
</template>
