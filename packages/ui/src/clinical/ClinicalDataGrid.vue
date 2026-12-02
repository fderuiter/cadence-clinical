<script setup lang="ts">
import { computed } from "vue";

import ClinicalDataTable from "../components/clinical/ClinicalDataTable.vue";
import type {
  ClinicalGridColumn,
  ClinicalGridPage,
  ClinicalGridRow,
} from "./grid-contracts";

const props = defineProps<{
  title: string;
  rowLabel: string;
  columns: readonly ClinicalGridColumn[];
  rows: readonly ClinicalGridRow[];
  page: ClinicalGridPage;
  busy?: boolean;
}>();
const emit = defineEmits<{ "page-change": [page: number] }>();

const tableColumns = computed(() => [
  { key: "label", label: props.rowLabel, rowHeader: true },
  ...props.columns.map((column) => ({
    key: `cell:${column.key}`,
    label: column.label,
    align: column.numeric ? "right" : "left",
  })),
]);
const tableRows = computed(() =>
  props.rows.map((row) => ({
    key: row.key,
    label: row.label,
    ...Object.fromEntries(
      props.columns.map((column) => [
        `cell:${column.key}`,
        row.cells[column.key],
      ])
    ),
  }))
);
const rowOffset = computed(
  () =>
    (props.page.number - 1) * props.page.size + (props.page.windowStart ?? 0)
);

function rowAttributes(_row: unknown, index: number) {
  return { "aria-rowindex": rowOffset.value + index + 2 };
}
</script>

<template>
  <ClinicalDataTable
    :title="title"
    :columns="tableColumns"
    :data="tableRows"
    :page="page.number"
    :page-size="page.size"
    :total-records="page.totalRecords"
    :virtual-row-count="page.totalRecords + 1"
    :aria-busy="busy"
    :row-attrs="rowAttributes"
    :interactive-rows="false"
    heading-level="h2"
    mobile-mode="scroll"
    row-key="key"
    density="compact"
    external-pagination
    plain
    @page-change="emit('page-change', $event)"
  >
    <template #empty>
      <span role="status" aria-live="polite" aria-atomic="true">
        <template v-if="busy">Loading records…</template>
      </span>
      <span v-if="!busy">No records in this view.</span>
    </template>
  </ClinicalDataTable>
</template>
