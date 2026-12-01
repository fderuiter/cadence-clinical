<template>
  <div id="soa-mobile-cards" class="soa-mobile-cards">
    <article
      v-for="(col, colIdx) in soa.columns"
      :key="`card-${col.activity_id}`"
      class="soa-visit-card"
      :class="{
        'soa-visit-card--selected': selectedVisitId === col.activity_id,
      }"
      :data-visit-id="col.activity_id"
    >
      <header class="soa-card-header">
        <div>
          <span class="soa-card-epoch">{{ epochNameFor(col.epoch_id) }}</span>
          <h3 class="soa-card-title">
            <button
              :id="`soa-mobile-col-${col.activity_id}`"
              type="button"
              class="soa-card-visit-btn"
              :aria-pressed="
                selectedVisitId === col.activity_id && !selectedSpecId
              "
              @click="emit('columnClick', col)"
            >
              {{ col.name }}
            </button>
          </h3>
        </div>
        <span class="soa-card-window numeric">
          {{ formatSoaVisitTiming(col) }}
        </span>
      </header>
      <div v-if="col.locations?.length" class="soa-card-locations">
        Locations: {{ col.locations.join(", ") }}
      </div>
      <ul class="soa-card-forms">
        <li
          v-for="row in rowsForColumn(colIdx)"
          :key="`card-${col.activity_id}-${row.collection_spec_id}`"
          class="soa-card-form-item"
          :class="{
            'is-selected':
              selectedVisitId === col.activity_id &&
              selectedSpecId === row.collection_spec_id,
          }"
        >
          <button
            :id="`soa-mobile-cell-${row.collection_spec_id}-${col.activity_id}`"
            type="button"
            class="soa-card-form-btn"
            :aria-pressed="
              selectedVisitId === col.activity_id &&
              selectedSpecId === row.collection_spec_id
            "
            @focus="emit('cellFocus', row, col)"
            @click="emit('cellClick', row, col)"
          >
            <Check :size="14" aria-hidden="true" />
            <span>{{ row.name }}</span>
          </button>

          <component
            :is="linkTag"
            v-if="cellConductLocation(row, col)"
            :id="`soa-mobile-conduct-${row.collection_spec_id}-${col.activity_id}`"
            data-testid="soa-mobile-cell-conduct-link"
            class="soa-card-conduct-link"
            v-bind="linkPropsFor(cellConductLocation(row, col)!)"
            :aria-label="conductLabelFor(row, col)"
          >
            <ExternalLink :size="14" :stroke-width="1.75" aria-hidden="true" />
            <span>Open form</span>
          </component>
        </li>
      </ul>
    </article>

    <article
      v-if="unscheduledRows.length"
      class="soa-visit-card"
      data-visit-id="unscheduled"
    >
      <header class="soa-card-header">
        <div>
          <span class="soa-card-epoch">Event-driven / log</span>
          <h3 class="soa-card-title">Unscheduled forms</h3>
        </div>
      </header>
      <ul class="soa-card-forms">
        <li
          v-for="row in unscheduledRows"
          :key="`unsched-${row.collection_spec_id}`"
          class="soa-card-form-item"
          :class="{
            'is-selected':
              !selectedVisitId && selectedSpecId === row.collection_spec_id,
          }"
        >
          <button
            :id="`soa-mobile-unsched-${row.collection_spec_id}`"
            type="button"
            class="soa-card-form-btn"
            :aria-pressed="
              !selectedVisitId && selectedSpecId === row.collection_spec_id
            "
            @focus="emit('rowFocus', row)"
            @click="emit('rowClick', row)"
          >
            <Repeat :size="14" aria-hidden="true" />
            <span>{{ row.name }}</span>
          </button>

          <component
            :is="linkTag"
            v-if="cellConductLocation(row, null)"
            :id="`soa-mobile-conduct-${row.collection_spec_id}-unscheduled`"
            data-testid="soa-mobile-unsched-conduct-link"
            class="soa-card-conduct-link"
            v-bind="linkPropsFor(cellConductLocation(row, null)!)"
            :aria-label="conductLabelFor(row, null)"
          >
            <ExternalLink :size="14" :stroke-width="1.75" aria-hidden="true" />
            <span>Open form</span>
          </component>
        </li>
      </ul>
    </article>
  </div>
</template>

<script setup lang="ts">
import { computed, getCurrentInstance } from "vue";
import type { RouteLocationRaw } from "vue-router";
import { Check, ExternalLink, Repeat } from "lucide-vue-next";
import type {
  KernelScheduleOfActivities,
  KernelSoaColumn,
  KernelSoaRow,
} from "../../api/kernelApi";
import { formatSoaVisitTiming } from "./soaInspectorContext";

const props = defineProps<{
  soa: KernelScheduleOfActivities;
  selectedVisitId?: string;
  selectedSpecId?: string;
  participantLabel?: string | null;
  newFormCellLocationFor?:
    | ((specId: string, visitId?: string | null) => RouteLocationRaw | null)
    | null;
}>();

const emit = defineEmits<{
  columnClick: [col: KernelSoaColumn];
  rowClick: [row: KernelSoaRow];
  rowFocus: [row: KernelSoaRow];
  cellClick: [row: KernelSoaRow, col: KernelSoaColumn];
  cellFocus: [row: KernelSoaRow, col: KernelSoaColumn];
}>();

const instance = getCurrentInstance();
const routerLinkComponent = instance?.appContext.components.RouterLink ?? null;
const linkTag = computed(() => routerLinkComponent ?? "a");

const unscheduledRows = computed(() =>
  (props.soa.rows ?? []).filter((r) => !r.columns || r.columns.length === 0)
);

function epochNameFor(epochId: string): string {
  return props.soa.epochs?.find((e) => e.epoch_id === epochId)?.name ?? epochId;
}

function rowsForColumn(colIdx: number): KernelSoaRow[] {
  return (props.soa.rows ?? []).filter((r) =>
    (r.columns ?? []).some((idx) => Number(idx) === colIdx)
  );
}

function cellConductLocation(
  row: KernelSoaRow,
  col: KernelSoaColumn | null
): RouteLocationRaw | null {
  if (!props.newFormCellLocationFor) return null;
  return props.newFormCellLocationFor(
    row.collection_spec_id,
    col ? col.activity_id : null
  );
}

function linkPropsFor(loc: RouteLocationRaw) {
  if (routerLinkComponent) return { to: loc };
  return { href: typeof loc === "string" ? loc : "#" };
}

function conductLabelFor(
  row: KernelSoaRow,
  col: KernelSoaColumn | null
): string {
  const visitPart = col ? ` at ${col.name}` : "";
  const subjPart = props.participantLabel
    ? ` for ${props.participantLabel}`
    : "";
  return `Open new ${row.name} form${visitPart}${subjPart}`;
}
</script>

<style scoped>
.soa-mobile-cards {
  display: none;
  flex-direction: column;
  gap: 10px;
}

.numeric {
  font-variant-numeric: tabular-nums;
}

.soa-visit-card {
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 10px 12px;
  background: var(--semantic-color-surface);
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.soa-visit-card--selected {
  border-color: var(--accent, var(--semantic-color-interactive-primary));
}

.soa-card-header {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 8px;
}

.soa-card-epoch,
.soa-card-locations,
.soa-card-window {
  font-size: 0.78rem;
  color: var(--neutral-dark);
}

.soa-card-title {
  margin: 2px 0 0;
  font-size: 0.95rem;
}

.soa-card-visit-btn,
.soa-card-form-btn {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-height: 44px;
  padding: 4px 6px;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: inherit;
  font-weight: 600;
  cursor: pointer;
}

.soa-card-forms {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.soa-card-form-item {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  border-radius: 6px;
}

.soa-card-form-item.is-selected {
  background: var(--neutral-light);
}

.soa-card-conduct-link {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  min-height: 44px;
  padding: 4px 8px;
  border-radius: 6px;
  border: 1px solid var(--accent, var(--semantic-color-interactive-primary));
  color: var(--accent, var(--semantic-color-interactive-primary));
  font-size: 0.8rem;
  font-weight: 600;
  text-decoration: none;
}

@media (max-width: 480px) {
  .soa-mobile-cards {
    display: flex;
  }
}
</style>
