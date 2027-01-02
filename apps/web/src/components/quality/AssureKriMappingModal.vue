<script setup lang="ts">
import { reactive, ref, watch } from "vue";
import { ClinicalModal } from "ui/components";
import {
  createIdempotencyKey,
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
      mappingCode: string;
      inputDomain: string;
      participantIdField: string;
      groupField: string;
      numeratorExpression: string;
      denominatorExpression: string;
      reasonForChange: string;
      idempotencyKey: string;
    }
  ): void;
}>();

const submissionIdempotencyKey = ref(
  createIdempotencyKey("assure-kri-mapping")
);

const mappingForm = reactive({
  policyId: "",
  mappingCode: "",
  inputDomain: "ProtocolDeviations",
  participantIdField: "subject_key",
  groupField: "site_code",
  numeratorExpression: "deviation_count",
  denominatorExpression: "enrolled_count",
  reasonForChange: "",
});

watch(
  () => props.modelValue,
  (open) => {
    if (!open) return;
    submissionIdempotencyKey.value = createIdempotencyKey("assure-kri-mapping");
    Object.assign(mappingForm, {
      policyId: props.policies[0]?.policy_id ?? "",
      mappingCode: "",
      inputDomain: "ProtocolDeviations",
      participantIdField: "subject_key",
      groupField: "site_code",
      numeratorExpression: "deviation_count",
      denominatorExpression: "enrolled_count",
      reasonForChange: "",
    });
  },
  { immediate: true }
);
</script>

<template>
  <ClinicalModal
    :model-value="modelValue"
    title="Map KRI Measure"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <form
      id="form-create-kri-mapping"
      class="assure-form"
      @submit.prevent="
        emit('submit', {
          ...mappingForm,
          idempotencyKey: submissionIdempotencyKey,
        })
      "
    >
      <div class="assure-field">
        <label for="kri-mapping-policy">KRI Policy</label>
        <select
          id="kri-mapping-policy"
          v-model="mappingForm.policyId"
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
      <div class="assure-field-row">
        <div class="assure-field">
          <label for="kri-mapping-code">Mapping Code</label>
          <input
            id="kri-mapping-code"
            v-model="mappingForm.mappingCode"
            class="assure-input"
            required
            placeholder="MAP-PD-01"
          />
        </div>
        <div class="assure-field">
          <label for="kri-mapping-domain">Input Domain</label>
          <input
            id="kri-mapping-domain"
            v-model="mappingForm.inputDomain"
            class="assure-input"
            required
            placeholder="ProtocolDeviations"
          />
        </div>
      </div>
      <div class="assure-field-row">
        <div class="assure-field">
          <label for="kri-mapping-numerator">Numerator Expression</label>
          <input
            id="kri-mapping-numerator"
            v-model="mappingForm.numeratorExpression"
            class="assure-input"
            required
          />
        </div>
        <div class="assure-field">
          <label for="kri-mapping-denominator">Denominator Expression</label>
          <input
            id="kri-mapping-denominator"
            v-model="mappingForm.denominatorExpression"
            class="assure-input"
            required
          />
        </div>
      </div>
      <div class="assure-field">
        <label for="kri-mapping-reason">Reason for Change</label>
        <input
          id="kri-mapping-reason"
          v-model="mappingForm.reasonForChange"
          class="assure-input"
          required
          placeholder="Configure source measure mapping"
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
          {{ submitting ? "Saving..." : "Save Measure Mapping" }}
        </button>
      </div>
    </form>
  </ClinicalModal>
</template>
