<template>
  <ClinicalDrawer
    :is-open="isOpen"
    :teleport="false"
    title="Run Amendment Blast-Radius Analysis"
    subtitle="Simulate protocol amendment impact before activating a new version."
    @close="emit('close')"
  >
    <form
      id="blueprint-amendment-impact-form"
      class="blueprint-drawer-form"
      @submit.prevent="submit"
    >
      <ClinicalInput
        id="blueprint-impact-baseline-version"
        v-model="baselineVersion"
        label="Baseline version"
        placeholder="1.0"
        density="compact"
        :show-query-flag="false"
        required
      />
      <ClinicalInput
        id="blueprint-impact-target-version"
        v-model="targetVersion"
        label="Target version"
        placeholder="2.0"
        density="compact"
        :show-query-flag="false"
        required
      />
      <ClinicalInput
        id="blueprint-impact-baseline-visits"
        v-model="baselineVisits"
        label="Baseline visits (comma-separated)"
        density="compact"
        :show-query-flag="false"
      />
      <ClinicalInput
        id="blueprint-impact-target-visits"
        v-model="targetVisits"
        label="Target visits (comma-separated)"
        density="compact"
        :show-query-flag="false"
      />
      <ClinicalInput
        id="blueprint-impact-baseline-forms"
        v-model="baselineForms"
        label="Baseline forms (comma-separated)"
        density="compact"
        :show-query-flag="false"
      />
      <ClinicalInput
        id="blueprint-impact-target-forms"
        v-model="targetForms"
        label="Target forms (comma-separated)"
        density="compact"
        :show-query-flag="false"
      />
      <ClinicalInput
        id="blueprint-impact-reason"
        v-model="reasonForChange"
        label="Reason for change (21 CFR Part 11)"
        placeholder="Evaluate amendment impact prior to governance release"
        density="compact"
        :show-query-flag="false"
        required
      />
      <p
        v-if="errorMessage"
        id="blueprint-impact-error"
        class="blueprint-error-note"
        role="alert"
      >
        {{ errorMessage }}
      </p>
      <div class="blueprint-drawer-actions">
        <button
          id="btn-submit-blueprint-impact"
          type="submit"
          class="btn blueprint-primary-btn"
          :disabled="
            pending ||
            !baselineVersion.trim() ||
            !targetVersion.trim() ||
            !reasonForChange.trim()
          "
        >
          {{ pending ? "Analyzing..." : "Run impact analysis" }}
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
  baselineVersionHint?: string | null;
  targetVersionHint?: string | null;
}>();

const emit = defineEmits<{
  close: [];
  submit: [
    payload: {
      baselineVersion: string;
      targetVersion: string;
      baselineVisits: string[];
      targetVisits: string[];
      baselineForms: string[];
      targetForms: string[];
      reasonForChange: string;
    },
  ];
}>();

const baselineVersion = ref(props.baselineVersionHint?.trim() || "1.0");
const targetVersion = ref(props.targetVersionHint?.trim() || "2.0");
const baselineVisits = ref("Screening, Day 1, Week 4");
const targetVisits = ref("Screening, Day 1, Week 4, Week 8");
const baselineForms = ref("Demographics, Vitals");
const targetForms = ref("Demographics, Vitals, ECG");
const reasonForChange = ref("");

function parseCsv(value: string): string[] {
  return value
    .split(",")
    .map((item) => item.trim())
    .filter(Boolean);
}

function submit() {
  emit("submit", {
    baselineVersion: baselineVersion.value.trim(),
    targetVersion: targetVersion.value.trim(),
    baselineVisits: parseCsv(baselineVisits.value),
    targetVisits: parseCsv(targetVisits.value),
    baselineForms: parseCsv(baselineForms.value),
    targetForms: parseCsv(targetForms.value),
    reasonForChange: reasonForChange.value.trim(),
  });
}
</script>
