<template>
  <dl class="observation-summary">
    <dt>Concept</dt>
    <dd data-testid="observation-concept">
      <NodeRefChip
        v-if="normalizedConceptRef"
        :node-ref="normalizedConceptRef"
      />
      <template v-else>{{ concept }}</template>
    </dd>
    <dt>Current value</dt>
    <dd
      data-testid="observation-value"
      class="tabular-nums"
      :data-tabular-nums="isTabularObservation ? 'true' : undefined"
    >
      {{ isGroup ? "Group container (valueless)" : formattedValue }}
    </dd>
    <template v-if="parentGroupRef">
      <dt>Parent group</dt>
      <dd data-testid="observation-parent-group">
        <NodeRefChip :node-ref="parentGroupRef" />
      </dd>
    </template>
    <template v-if="encounter">
      <dt>Encounter</dt>
      <dd
        data-testid="observation-encounter"
        class="observation-timestamp tabular-nums"
      >
        <span data-testid="observation-encounter-type">
          {{ encounter.encounter_type }}
        </span>
        ·
        <ClinicalTimestamp
          :value="encounter.occurred_at"
          :time-zone="observedTimeZone"
        />
        ·
        <NodeRefChip :node-ref="encounter.participant_ref" />
      </dd>
    </template>
    <dt>Version</dt>
    <dd data-testid="observation-version" class="tabular-nums">
      {{ version }}
    </dd>
    <dt>Observed</dt>
    <dd
      data-testid="observation-observed-at"
      class="observation-timestamp tabular-nums"
    >
      <ClinicalTimestamp
        :value="observedAt"
        :time-zone="observedTimeZone"
        :source-offset-minutes="observedOffsetMinutes"
        show-source-offset
      />
    </dd>
    <template v-if="latestRevisionRecordedAt">
      <dt>Recorded</dt>
      <dd
        data-testid="observation-recorded-at"
        class="observation-timestamp tabular-nums"
      >
        <ClinicalTimestamp
          :value="latestRevisionRecordedAt"
          :time-zone="latestRevisionTimeZone"
          :source-offset-minutes="latestRevisionOffsetMinutes"
        />
      </dd>
    </template>
    <dt>Source verification</dt>
    <dd data-testid="observation-sdv">
      <span
        :class="sdvSummaryBadge.badgeClass"
        data-testid="observation-sdv-badge"
      >
        {{ sdvSummaryBadge.label }}
      </span>
      <span
        v-if="sdvSummaryBadge.meta"
        class="observation-sdv-meta tabular-nums"
      >
        {{ sdvSummaryBadge.meta }}
      </span>
    </dd>
    <dt>Status</dt>
    <dd data-testid="observation-status">
      <template v-if="locks.length > 0">
        <span
          v-for="held in locks"
          :key="String(held.lock_id)"
          class="observation-lock tabular-nums"
        >
          {{ held.kind }} at {{ lockScopeLabel(held.scope) }} by
          <NodeRefChip
            v-if="normalizeLookupNodeRef(String(held.locked_by))"
            :node-ref="normalizeLookupNodeRef(String(held.locked_by))!"
          />
          <template v-else>{{ held.locked_by }}</template>
          at
          <ClinicalTimestamp :value="held.locked_at" />
        </span>
      </template>
      <span v-else-if="!canCorrect" data-testid="observation-readonly">
        Read-only
      </span>
      <template v-else> Open for correction </template>
    </dd>
  </dl>
</template>

<script setup lang="ts">
import { ClinicalTimestamp } from "ui/clinical";
import NodeRefChip from "../canvas/NodeRefChip.vue";
import { normalizeLookupNodeRef } from "../../canvas/nodeResolver";
import { lockScopeLabel } from "../../composables/useObservationViewModel";

export interface ObservationSummaryEncounter {
  encounter_ref: string;
  encounter_type: string;
  occurred_at: string;
  participant_ref: string;
}

export interface ObservationSummaryLock {
  lock_id: string | number;
  kind: string;
  scope: unknown;
  locked_by: string;
  locked_at: string;
}

export interface ObservationSummarySdvBadge {
  label: string;
  badgeClass?: string;
  meta?: string | null;
}

defineProps<{
  concept: string;
  normalizedConceptRef: string | null;
  isGroup: boolean;
  formattedValue: string;
  isTabularObservation: boolean;
  parentGroupRef?: string | null;
  encounter?: ObservationSummaryEncounter | null;
  version: number | string;
  observedAt: string;
  observedTimeZone?: string | null;
  observedOffsetMinutes?: number | null;
  latestRevisionRecordedAt?: string | null;
  latestRevisionTimeZone?: string | null;
  latestRevisionOffsetMinutes?: number | null;
  sdvSummaryBadge: ObservationSummarySdvBadge;
  locks: readonly ObservationSummaryLock[];
  canCorrect: boolean;
}>();
</script>

<style scoped src="./observationView.css"></style>
<style scoped>
[data-testid="observation-concept"],
[data-testid="observation-value"],
.observation-timestamp {
  font-family: var(--semantic-font-mono);
}

[data-testid="observation-value"] {
  font-variant-numeric: tabular-nums;
}
</style>
