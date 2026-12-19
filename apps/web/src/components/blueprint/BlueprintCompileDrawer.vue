<template>
  <ClinicalDrawer
    :is-open="isOpen"
    :teleport="false"
    title="Compile Blueprint Protocol Snapshot"
    subtitle="Persist an immutable USDM protocol compilation artifact with 21 CFR Part 11 audit trail."
    @close="emit('close')"
  >
    <form
      id="blueprint-compile-form"
      class="blueprint-drawer-form"
      @submit.prevent="submit"
    >
      <ClinicalInput
        id="blueprint-compile-version"
        v-model="draftVersion"
        label="Protocol version"
        placeholder="1.0"
        density="compact"
        :show-query-flag="false"
        required
      />
      <ClinicalInput
        id="blueprint-compile-activities"
        v-model="draftActivities"
        label="Schedule of Activities (comma-separated)"
        placeholder="Screening, Day 1 Dosing, Week 4 Assessment"
        density="compact"
        :show-query-flag="false"
      />
      <ClinicalInput
        id="blueprint-compile-edit-checks"
        v-model="draftEditChecks"
        label="Edit-check rule IDs (comma-separated)"
        placeholder="EC-VITALS-001, EC-CONSENT-002"
        density="compact"
        :show-query-flag="false"
      />
      <ClinicalInput
        id="blueprint-compile-reason"
        v-model="draftReason"
        label="Reason for change (21 CFR Part 11)"
        placeholder="Compile verified USDM protocol snapshot"
        density="compact"
        :show-query-flag="false"
        required
      />
      <p
        v-if="errorMessage"
        id="blueprint-compile-error"
        class="blueprint-error-note"
        role="alert"
      >
        {{ errorMessage }}
      </p>
      <div class="blueprint-drawer-actions">
        <button
          id="btn-submit-blueprint-compile"
          type="submit"
          class="btn blueprint-primary-btn"
          :disabled="pending || !draftVersion.trim() || !draftReason.trim()"
        >
          {{ pending ? "Compiling..." : "Persist compilation" }}
        </button>
        <button
          type="button"
          class="btn btn-secondary"
          :disabled="pending"
          @click="emit('close')"
        >
          Cancel
        </button>
      </div>
    </form>
  </ClinicalDrawer>
</template>

<script setup lang="ts">
import { ref } from "vue";
import { ClinicalDrawer, ClinicalInput } from "ui/components";

const props = defineProps<{
  isOpen: boolean;
  pending: boolean;
  errorMessage: string;
  initialVersion?: string | null;
  defaultActivities?: string[];
  defaultEditChecks?: string[];
}>();

const emit = defineEmits<{
  close: [];
  submit: [
    payload: {
      protocolVersion: string;
      scheduleOfActivities: string[];
      editCheckRuleIds: string[];
      reasonForChange: string;
    },
  ];
}>();

const draftVersion = ref(props.initialVersion?.trim() || "1.0");
const draftActivities = ref(
  (props.defaultActivities ?? ["Screening", "Baseline", "End of Study"]).join(
    ", "
  )
);
const draftEditChecks = ref(
  (props.defaultEditChecks ?? ["EC-CONSENT-001"]).join(", ")
);
const draftReason = ref("");

function parseCsv(value: string): string[] {
  return value
    .split(",")
    .map((item) => item.trim())
    .filter(Boolean);
}

function submit() {
  emit("submit", {
    protocolVersion: draftVersion.value.trim(),
    scheduleOfActivities: parseCsv(draftActivities.value),
    editCheckRuleIds: parseCsv(draftEditChecks.value),
    reasonForChange: draftReason.value.trim(),
  });
}
</script>
