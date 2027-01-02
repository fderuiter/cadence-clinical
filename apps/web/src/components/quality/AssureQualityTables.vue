<script setup lang="ts">
import { ClinicalDataTable } from "ui/components";
import type {
  AssureCapaSummary,
  CtqFactorSummary,
} from "../../composables/useAssureQualityQueries";
import {
  CAPA_TABLE_COLUMNS,
  CTQ_TABLE_COLUMNS,
  capaStatusBadgeClass,
  formatUtcTimestamp,
  riskBadgeClass,
  severityBadgeClass,
} from "./assureQualityFormatting";

defineProps<{
  canWriteCtq: boolean;
  canWriteCapa: boolean;
  ctqFactors: CtqFactorSummary[];
  capas: AssureCapaSummary[];
}>();

const emit = defineEmits<{
  (e: "open-ctq-modal"): void;
  (e: "open-capa-modal"): void;
  (e: "close-capa", capa: AssureCapaSummary): void;
}>();
</script>

<template>
  <div class="assure-column">
    <section class="assure-card" aria-labelledby="assure-ctq-heading">
      <div class="assure-card-header">
        <div>
          <h2 id="assure-ctq-heading" class="assure-card-title">
            Critical to Quality (CTQ) Factors
          </h2>
          <p class="assure-card-subtitle">
            ICH E8(R1) / E6(R3) registered quality tolerance limits
          </p>
        </div>
        <button
          v-if="canWriteCtq"
          id="btn-register-ctq"
          type="button"
          class="assure-btn assure-btn-primary"
          @click="emit('open-ctq-modal')"
        >
          Register CTQ Factor
        </button>
      </div>
      <div class="assure-card-body">
        <ClinicalDataTable
          plain
          density="compact"
          :interactive-rows="false"
          title="Critical to Quality Factors"
          aria-label="Critical to Quality Factors"
          :columns="CTQ_TABLE_COLUMNS"
          :data="ctqFactors"
          row-key="factor_id"
          empty-message="No CTQ factors registered for this study."
        >
          <template #cell-factor_code="{ row }">
            <span class="assure-mono">{{ row.factor_code }}</span>
          </template>
          <template #cell-risk_level="{ row }">
            <span :class="riskBadgeClass(row.risk_level)">
              {{ row.risk_level }}
            </span>
          </template>
          <template #cell-registered_at_utc="{ row }">
            <span class="assure-tabular">
              {{ formatUtcTimestamp(row.registered_at_utc) }}
            </span>
          </template>
        </ClinicalDataTable>
      </div>
    </section>

    <section class="assure-card" aria-labelledby="assure-capa-heading">
      <div class="assure-card-header">
        <div>
          <h2 id="assure-capa-heading" class="assure-card-title">
            CAPA Tracking
          </h2>
          <p class="assure-card-subtitle">
            Corrective and preventive actions with governed closure
          </p>
        </div>
        <button
          v-if="canWriteCapa"
          id="btn-open-capa"
          type="button"
          class="assure-btn assure-btn-primary"
          :disabled="ctqFactors.length === 0"
          @click="emit('open-capa-modal')"
        >
          Open CAPA Record
        </button>
      </div>
      <div class="assure-card-body">
        <ClinicalDataTable
          plain
          density="compact"
          :interactive-rows="false"
          title="CAPA Records"
          aria-label="CAPA Records"
          :columns="CAPA_TABLE_COLUMNS"
          :data="capas"
          row-key="capa_id"
          empty-message="No CAPA records opened for this study."
        >
          <template #cell-capa_code="{ row }">
            <span class="assure-mono">{{ row.capa_code }}</span>
          </template>
          <template #cell-severity="{ row }">
            <span :class="severityBadgeClass(row.severity)">
              {{ row.severity }}
            </span>
          </template>
          <template #cell-status="{ row }">
            <span :class="capaStatusBadgeClass(row.status)">
              {{ row.status }}
            </span>
          </template>
          <template #cell-opened_at_utc="{ row }">
            <span class="assure-tabular">
              {{ formatUtcTimestamp(row.opened_at_utc) }}
            </span>
          </template>
          <template #cell-actions="{ row }">
            <button
              v-if="
                canWriteCapa && (row.status || '').toLowerCase() !== 'closed'
              "
              type="button"
              class="assure-btn assure-btn-link"
              :data-testid="`close-capa-${row.capa_code}`"
              @click="emit('close-capa', row)"
            >
              Close
            </button>
            <span
              v-else-if="(row.status || '').toLowerCase() === 'closed'"
              class="assure-card-subtitle"
              >Closed</span
            >
            <span v-else class="assure-card-subtitle">—</span>
          </template>
        </ClinicalDataTable>
      </div>
    </section>
  </div>
</template>
