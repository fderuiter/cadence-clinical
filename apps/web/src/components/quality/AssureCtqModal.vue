<script setup lang="ts">
import { reactive, watch } from "vue";
import { ClinicalModal } from "ui/components";

const props = defineProps<{
  modelValue: boolean;
  submitting: boolean;
}>();

const emit = defineEmits<{
  (e: "update:modelValue", value: boolean): void;
  (
    e: "submit",
    payload: {
      factorCode: string;
      title: string;
      riskLevel: string;
      toleranceLimit: string;
      reasonForChange: string;
    }
  ): void;
}>();

const form = reactive({
  factorCode: "",
  title: "",
  riskLevel: "Medium",
  toleranceLimit: "",
  reasonForChange: "",
});

watch(
  () => props.modelValue,
  (open) => {
    if (!open) return;
    Object.assign(form, {
      factorCode: "",
      title: "",
      riskLevel: "Medium",
      toleranceLimit: "",
      reasonForChange: "",
    });
  }
);
</script>

<template>
  <ClinicalModal
    :model-value="modelValue"
    title="Register Critical-to-Quality Factor"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <form
      id="form-register-ctq"
      class="assure-form"
      @submit.prevent="emit('submit', { ...form })"
    >
      <div class="assure-field">
        <label for="ctq-factor-code">Factor Code</label>
        <input
          id="ctq-factor-code"
          v-model="form.factorCode"
          class="assure-input"
          required
          placeholder="CTQ-01"
        />
      </div>
      <div class="assure-field">
        <label for="ctq-title">Factor Title</label>
        <input
          id="ctq-title"
          v-model="form.title"
          class="assure-input"
          required
          placeholder="Informed Consent Verification"
        />
      </div>
      <div class="assure-field">
        <label for="ctq-risk-level">Risk Level</label>
        <select
          id="ctq-risk-level"
          v-model="form.riskLevel"
          class="assure-input"
        >
          <option value="Low">Low</option>
          <option value="Medium">Medium</option>
          <option value="High">High</option>
        </select>
      </div>
      <div class="assure-field">
        <label for="ctq-tolerance">Tolerance Limit</label>
        <input
          id="ctq-tolerance"
          v-model="form.toleranceLimit"
          class="assure-input"
          required
          placeholder="0% deviation"
        />
      </div>
      <div class="assure-field">
        <label for="ctq-reason">Reason for Change (X-Change-Reason)</label>
        <input
          id="ctq-reason"
          v-model="form.reasonForChange"
          class="assure-input"
          required
          placeholder="Protocol Amendment 2 quality baseline"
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
          {{ submitting ? "Registering..." : "Register CTQ Factor" }}
        </button>
      </div>
    </form>
  </ClinicalModal>
</template>
