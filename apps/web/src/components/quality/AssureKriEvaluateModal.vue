<script setup lang="ts">
import { reactive, ref, watch } from "vue";
import { ClinicalModal } from "ui/components";
import {
  createIdempotencyKey,
  type KriObservationInput,
  type KriPolicySummary,
} from "../../composables/useAssureKriQueries";

const props = defineProps<{
  modelValue: boolean;
  policies: readonly KriPolicySummary[];
  submitting: boolean;
}>();

const emit = defineEmits<{
  (e: "update:modelValue", value: boolean): void;
  (
    e: "submit",
    payload: {
      policyId: string;
      snapshotLabel: string;
      observations: KriObservationInput[];
      reasonForChange: string;
      idempotencyKey: string;
    }
  ): void;
}>();

interface SiteObservationRow {
  groupCode: string;
  participantKey: string;
  numerator: number;
  denominator: number;
}

const submissionIdempotencyKey = ref(
  createIdempotencyKey("assure-kri-evaluate")
);

const form = reactive({
  policyId: "",
  snapshotLabel: "",
  reasonForChange: "",
  rows: [] as SiteObservationRow[],
});

watch(
  () => props.modelValue,
  (open) => {
    if (!open) return;
    submissionIdempotencyKey.value = createIdempotencyKey(
      "assure-kri-evaluate"
    );
    form.policyId = props.policies[0]?.policy_id ?? "";
    form.snapshotLabel = "";
    form.reasonForChange = "";
    form.rows = [
      {
        groupCode: "Site 104 Boston",
        participantKey: "SUBJ-104-001",
        numerator: 1,
        denominator: 10,
      },
    ];
  },
  { immediate: true }
);

function addObservationRow(): void {
  form.rows.push({
    groupCode: "",
    participantKey: "",
    numerator: 0,
    denominator: 1,
  });
}

function removeObservationRow(index: number): void {
  if (form.rows.length <= 1) return;
  form.rows.splice(index, 1);
}

function handleSubmit(): void {
  const observations: KriObservationInput[] = form.rows
    .filter((row) => row.groupCode.trim() && row.participantKey.trim())
    .map((row) => ({
      group_code: row.groupCode.trim(),
      participant_key: row.participantKey.trim(),
      qualifies: true,
      numerator_contribution: Number(row.numerator) || 0,
      denominator_contribution: Number(row.denominator) || 1,
    }));
  emit("submit", {
    policyId: form.policyId,
    snapshotLabel: form.snapshotLabel.trim(),
    observations,
    reasonForChange: form.reasonForChange.trim(),
    idempotencyKey: submissionIdempotencyKey.value,
  });
}
</script>

<template>
  <ClinicalModal
    :model-value="modelValue"
    title="Evaluate KRI Signals"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <form
      id="form-evaluate-kri-signals"
      class="assure-form"
      @submit.prevent="handleSubmit"
    >
      <div class="assure-field">
        <label for="kri-eval-policy">KRI Policy</label>
        <select
          id="kri-eval-policy"
          v-model="form.policyId"
          class="assure-input"
          required
        >
          <option
            v-for="policy in policies"
            :key="policy.policy_id"
            :value="policy.policy_id"
          >
            {{ policy.policy_code }} — {{ policy.title }}
          </option>
        </select>
      </div>
      <div class="assure-field">
        <label for="kri-eval-snapshot">Snapshot Label</label>
        <input
          id="kri-eval-snapshot"
          v-model="form.snapshotLabel"
          class="assure-input"
          required
          placeholder="Q4-2026"
        />
      </div>

      <div class="assure-field">
        <div class="assure-inline-header">
          <span class="assure-field-label">Site Observations</span>
          <button
            type="button"
            class="assure-btn assure-btn-link"
            @click="addObservationRow"
          >
            Add Site Row
          </button>
        </div>
        <div
          v-for="(row, index) in form.rows"
          :key="index"
          class="assure-obs-row"
        >
          <input
            v-model="row.groupCode"
            class="assure-input"
            :aria-label="`Site group ${index + 1}`"
            placeholder="Site 104 Boston"
            required
          />
          <input
            v-model="row.participantKey"
            class="assure-input"
            :aria-label="`Participant code ${index + 1}`"
            placeholder="SUBJ-104-001"
            required
          />
          <input
            v-model.number="row.numerator"
            type="number"
            min="0"
            step="1"
            class="assure-input assure-tabular"
            :aria-label="`Numerator ${index + 1}`"
            required
          />
          <input
            v-model.number="row.denominator"
            type="number"
            min="1"
            step="1"
            class="assure-input assure-tabular"
            :aria-label="`Denominator ${index + 1}`"
            required
          />
          <button
            v-if="form.rows.length > 1"
            type="button"
            class="assure-btn assure-btn-link"
            @click="removeObservationRow(index)"
          >
            Remove
          </button>
        </div>
      </div>

      <div class="assure-field">
        <label for="kri-eval-reason">Reason for Change</label>
        <input
          id="kri-eval-reason"
          v-model="form.reasonForChange"
          class="assure-input"
          required
          placeholder="Scheduled central monitoring signal evaluation"
        />
      </div>

      <div class="assure-modal-footer">
        <button
          type="button"
          class="assure-btn"
          @click="emit('update:modelValue', false)"
        >
          Cancel
        </button>
        <button
          type="submit"
          class="assure-btn assure-btn-primary"
          :disabled="submitting"
        >
          {{ submitting ? "Evaluating..." : "Evaluate Signals" }}
        </button>
      </div>
    </form>
  </ClinicalModal>
</template>
