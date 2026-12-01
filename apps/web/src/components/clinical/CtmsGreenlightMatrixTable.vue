<template>
  <ClinicalDataTable
    hide-header
    plain
    labelled-by="greenlight-matrix-heading"
    wrapper-class="table-wrap"
    table-class="data-table"
    :columns="columns"
    :data="rows"
    row-key="site_id"
  >
    <template #cell-select="{ row }">
      <input
        :checked="selectedSites.includes(row.site_id)"
        type="checkbox"
        :value="row.site_id"
        :disabled="
          !row.is_compliant || isGateCertifiedStatus(row.overall_status)
        "
        :aria-label="`Select ${row.site_id} for batch certification`"
        @change="toggleSite(row.site_id, $event)"
      />
    </template>
    <template #cell-site_id="{ row }">
      <strong>{{ row.site_id }}</strong>
    </template>
    <template #cell-overall_status="{ row }">
      <span
        class="gate-badge"
        :class="`gate-${row.overall_status.toLowerCase()}`"
      >
        {{ formatClinicalStatus(row.overall_status) }}
      </span>
    </template>
    <template #cell-facets="{ row }">
      <span class="tabular-nums">
        {{ countSatisfiedFacets(row) }} / {{ totalFacets }}
      </span>
    </template>
    <template #cell-reasons="{ row }">
      <span v-if="(row.unfulfilled_reasons ?? []).length">
        {{ (row.unfulfilled_reasons ?? []).join("; ") }}
      </span>
      <span v-else class="text-ok">None</span>
    </template>
    <template #cell-certified="{ row }">
      <span v-if="row.greenlight_certified_by">
        {{ row.greenlight_certified_by }}
      </span>
      <span v-else class="muted-inline">—</span>
    </template>
  </ClinicalDataTable>
</template>

<script setup lang="ts">
import { ClinicalDataTable } from "ui";
import type { SiteGreenlightGate } from "../../api/ctmsApi";
import { formatClinicalStatus } from "../../utils/clinicalLabels";
import "./ctmsWorkspaceSection.css";

interface MatrixColumn {
  key: string;
  label: string;
  rowHeader?: boolean;
  sticky?: string;
  cardRole?: string;
  mono?: boolean;
  sortable?: boolean;
  fullWidth?: boolean;
}

const props = defineProps<{
  columns: MatrixColumn[];
  rows: SiteGreenlightGate[];
  selectedSites: string[];
}>();

const emit = defineEmits<{
  (e: "update:selectedSites", next: string[]): void;
}>();

const totalFacets = 6;

function isGateCertifiedStatus(status?: string | null): boolean {
  const normalized = String(status ?? "")
    .trim()
    .toUpperCase();
  return normalized === "APPROVED" || normalized === "CERTIFIED";
}

function countSatisfiedFacets(gate: SiteGreenlightGate): number {
  return [
    gate.facet_regulatory_irb,
    gate.facet_cta_budget,
    gate.facet_eisf_baseline,
    gate.facet_doa_log,
    gate.facet_staff_training,
    gate.facet_ip_release,
  ].filter(Boolean).length;
}

function toggleSite(siteId: string, event: Event): void {
  const checked = Boolean((event.target as HTMLInputElement | null)?.checked);
  const current = props.selectedSites;
  if (checked) {
    if (!current.includes(siteId)) {
      emit("update:selectedSites", [...current, siteId]);
    }
  } else {
    emit(
      "update:selectedSites",
      current.filter((id) => id !== siteId)
    );
  }
}
</script>

<style scoped>
.gate-badge {
  padding: 3px 9px;
  border-radius: 999px;
  font-size: 0.75rem;
  font-weight: 700;
}

.gate-approved,
.gate-certified,
.gate-ready {
  background: var(--semantic-color-success-bg);
  color: var(--semantic-color-success-dark);
}

.gate-blocked,
.gate-pending {
  background: var(--semantic-color-warning-bg-badge);
  color: var(--semantic-color-warning-text);
}

.muted-inline {
  color: var(--semantic-color-text-subtle);
}
</style>
