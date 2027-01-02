<script setup lang="ts">
import { ClinicalDataTable } from "ui/components";
import type { KriPolicySummary } from "../../composables/useAssureKriQueries";
import { KRI_POLICY_COLUMNS, formatRatePercent } from "./assureKriFormatting";

defineProps<{
  policies: readonly KriPolicySummary[];
  mappingCountByPolicyId: ReadonlyMap<string, number>;
}>();
</script>

<template>
  <section class="assure-card" aria-labelledby="assure-kri-policies-heading">
    <div class="assure-card-header">
      <h2 id="assure-kri-policies-heading" class="assure-card-title">
        Active KRI Policies &amp; Mappings
      </h2>
    </div>
    <div class="assure-card-body">
      <ClinicalDataTable
        plain
        density="compact"
        :interactive-rows="false"
        title="Active KRI Policies and Mappings"
        aria-label="Active KRI Policies and Mappings"
        :columns="KRI_POLICY_COLUMNS"
        :data="[...policies]"
        row-key="policy_id"
        empty-message="No KRI policies configured for this study."
      >
        <template #cell-policy_code="{ row }">
          <span class="assure-mono">{{ row.policy_code }}</span>
        </template>
        <template #cell-warning_threshold="{ row }">
          <span class="assure-tabular">
            {{ formatRatePercent(row.warning_threshold) }}
          </span>
        </template>
        <template #cell-severe_threshold="{ row }">
          <span class="assure-tabular">
            {{ formatRatePercent(row.severe_threshold) }}
          </span>
        </template>
        <template #cell-mapping_summary="{ row }">
          <span class="assure-tabular">
            {{ mappingCountByPolicyId.get(row.policy_id) ?? 0 }} mapped
          </span>
        </template>
      </ClinicalDataTable>
    </div>
  </section>
</template>
