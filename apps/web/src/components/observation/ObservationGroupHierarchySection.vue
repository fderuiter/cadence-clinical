<template>
  <section
    class="observation-group-section"
    data-testid="observation-group-members-section"
    aria-labelledby="observation-group-members-heading"
  >
    <h3 id="observation-group-members-heading">Group members</h3>
    <p v-if="loading" role="status">Loading group members…</p>
    <p v-else-if="error" class="observation-error-summary" role="alert">
      {{ error }}
    </p>
    <p
      v-else-if="members.length === 0"
      data-testid="observation-group-members-empty"
    >
      No visible members recorded for this observation group.
    </p>
    <ClinicalDataTable
      v-else
      plain
      hide-header
      density="compact"
      :interactive-rows="false"
      :page-size="Math.max(members.length, 25)"
      title="Observation group members"
      aria-label="Observation group members"
      wrapper-class="observation-table-scroll"
      wrapper-test-id="observation-group-members-scroll"
      table-class="observation-group-members"
      table-test-id="observation-group-members"
      :columns="memberColumns"
      :data="members"
      row-key="ref"
    >
      <template #cell-concept="{ row: member }">
        <span
          :style="{ paddingLeft: `${Math.max(0, member.depth - 1) * 16}px` }"
        >
          <NodeRefChip
            v-if="member.conceptNodeRef"
            :node-ref="member.conceptNodeRef"
          />
          <template v-else>{{ member.concept }}</template>
        </span>
      </template>
      <template #cell-kind="{ row: member }">
        <span
          :class="
            member.isGroup
              ? 'clinical-badge clinical-badge--draft'
              : 'clinical-badge clinical-badge--verified'
          "
        >
          {{ member.isGroup ? "Group" : "Value" }}
        </span>
      </template>
      <template #cell-formattedValue="{ row: member }">
        <span class="tabular-nums">{{ member.formattedValue }}</span>
      </template>
      <template #cell-observedAt="{ row: member }">
        <ClinicalTimestamp
          :value="member.observedAt"
          :time-zone="member.observedTimeZone"
          :source-offset-minutes="member.observedOffsetMinutes"
        />
      </template>
    </ClinicalDataTable>
  </section>
</template>

<script setup lang="ts">
import { ClinicalDataTable } from "ui/components";
import { ClinicalTimestamp } from "ui/clinical";
import NodeRefChip from "../canvas/NodeRefChip.vue";
import type { ObservationGroupMemberRow } from "../../composables/useObservationHierarchy";

defineProps<{
  members: ObservationGroupMemberRow[];
  loading: boolean;
  error: string | null;
}>();

const memberColumns = [
  { key: "concept", label: "Concept" },
  { key: "kind", label: "Type" },
  { key: "formattedValue", label: "Value", mono: true },
  { key: "observedAt", label: "Observed", mono: true },
  { key: "version", label: "Version", mono: true },
];
</script>
