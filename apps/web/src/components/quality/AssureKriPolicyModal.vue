<script setup lang="ts">
import { reactive, ref, watch } from "vue";
import { ClinicalModal } from "ui/components";
import { createIdempotencyKey } from "../../composables/useAssureKriQueries";

const props = defineProps<{
  modelValue: boolean;
  submitting: boolean;
}>();

const emit = defineEmits<{
  (e: "update:modelValue", value: boolean): void;
  (
    e: "submit",
    payload: {
      policyCode: string;
      title: string;
      measureType: string;
      denominatorUnit: string;
      groupingLevel: string;
      comparisonMethod: string;
      warningThreshold: number;
      severeThreshold: number;
      minimumAccrualSupport: number;
      weight: number;
      reasonForChange: string;
      idempotencyKey: string;
    }
  ): void;
}>();

const submissionIdempotencyKey = ref(createIdempotencyKey("assure-kri-policy"));

const policyForm = reactive({
  policyCode: "",
  title: "",
  measureType: "Proportion",
  denominatorUnit: "Participants",
  groupingLevel: "Site",
  comparisonMethod: "ZScore",
  warningThreshold: 0.05,
  severeThreshold: 0.075,
  minimumAccrualSupport: 5,
  weight: 1,
  reasonForChange: "",
});

watch(
  () => props.modelValue,
  (open) => {
    if (!open) return;
    submissionIdempotencyKey.value = createIdempotencyKey("assure-kri-policy");
    Object.assign(policyForm, {
      policyCode: "",
      title: "",
      measureType: "Proportion",
      denominatorUnit: "Participants",
      groupingLevel: "Site",
      comparisonMethod: "ZScore",
      warningThreshold: 0.05,
      severeThreshold: 0.075,
      minimumAccrualSupport: 5,
      weight: 1,
      reasonForChange: "",
    });
  },
  { immediate: true }
);
</script>

<template>
  <ClinicalModal
    :model-value="modelValue"
    title="New KRI Policy"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <form
      id="form-create-kri-policy"
      class="assure-form"
      @submit.prevent="
        emit('submit', {
          ...policyForm,
          idempotencyKey: submissionIdempotencyKey,
        })
      "
    >
      <div class="assure-field-row">
        <div class="assure-field">
          <label for="kri-policy-code">Policy Code</label>
          <input
            id="kri-policy-code"
            v-model="policyForm.policyCode"
            class="assure-input"
            required
            placeholder="KRI-PD-01"
          />
        </div>
        <div class="assure-field">
          <label for="kri-grouping-level">Grouping Level</label>
          <select
            id="kri-grouping-level"
            v-model="policyForm.groupingLevel"
            class="assure-input"
          >
            <option value="Site">Site</option>
            <option value="Country">Country</option>
            <option value="Region">Region</option>
          </select>
        </div>
      </div>
      <div class="assure-field">
        <label for="kri-policy-title">Policy Title</label>
        <input
          id="kri-policy-title"
          v-model="policyForm.title"
          class="assure-input"
          required
          placeholder="Protocol Deviation Rate"
        />
      </div>
      <div class="assure-field-row">
        <div class="assure-field">
          <label for="kri-warning-threshold">Warning Threshold (ratio)</label>
          <input
            id="kri-warning-threshold"
            v-model.number="policyForm.warningThreshold"
            type="number"
            step="0.005"
            min="0"
            class="assure-input assure-tabular"
            required
          />
        </div>
        <div class="assure-field">
          <label for="kri-severe-threshold">Severe Threshold (ratio)</label>
          <input
            id="kri-severe-threshold"
            v-model.number="policyForm.severeThreshold"
            type="number"
            step="0.005"
            min="0"
            class="assure-input assure-tabular"
            required
          />
        </div>
      </div>
      <div class="assure-field-row">
        <div class="assure-field">
          <label for="kri-min-accrual">Minimum Accrual Support</label>
          <input
            id="kri-min-accrual"
            v-model.number="policyForm.minimumAccrualSupport"
            type="number"
            min="1"
            class="assure-input assure-tabular"
            required
          />
        </div>
        <div class="assure-field">
          <label for="kri-weight">Risk Weight</label>
          <input
            id="kri-weight"
            v-model.number="policyForm.weight"
            type="number"
            step="0.1"
            min="0.1"
            class="assure-input assure-tabular"
            required
          />
        </div>
      </div>
      <div class="assure-field">
        <label for="kri-policy-reason">Reason for Change</label>
        <input
          id="kri-policy-reason"
          v-model="policyForm.reasonForChange"
          class="assure-input"
          required
          placeholder="Register ICH E6(R3) central monitoring policy"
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
          {{ submitting ? "Saving..." : "Create KRI Policy" }}
        </button>
      </div>
    </form>
  </ClinicalModal>
</template>
