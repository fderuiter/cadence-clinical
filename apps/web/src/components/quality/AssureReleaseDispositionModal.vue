<script setup lang="ts">
import { reactive, ref, watch } from "vue";
import { ClinicalModal } from "ui/components";
import { createIdempotencyKey } from "../../composables/useAssureKriQueries";

export interface ReleaseDispositionDraft {
  useRevision: string;
  riskLevel: string;
  controlEvidenceSummary: string;
  residualRiskRationale: string;
  requiredActivitiesSatisfied: boolean;
  reasonForChange: string;
  idempotencyKey: string;
}

const props = defineProps<{
  modelValue: boolean;
}>();

const emit = defineEmits<{
  (e: "update:modelValue", value: boolean): void;
  (e: "submit", draft: ReleaseDispositionDraft): void;
}>();

const submissionIdempotencyKey = ref(
  createIdempotencyKey("assure-release-disposition")
);

const form = reactive({
  useRevision: "",
  riskLevel: "Medium",
  controlEvidenceSummary: "",
  residualRiskRationale: "",
  requiredActivitiesSatisfied: true,
  reasonForChange: "",
});

watch(
  () => props.modelValue,
  (open) => {
    if (!open) return;
    submissionIdempotencyKey.value = createIdempotencyKey(
      "assure-release-disposition"
    );
    Object.assign(form, {
      useRevision: "",
      riskLevel: "Medium",
      controlEvidenceSummary: "",
      residualRiskRationale: "",
      requiredActivitiesSatisfied: true,
      reasonForChange: "",
    });
  },
  { immediate: true }
);

function handleSubmit(): void {
  emit("submit", {
    useRevision: form.useRevision.trim(),
    riskLevel: form.riskLevel.trim(),
    controlEvidenceSummary: form.controlEvidenceSummary.trim(),
    residualRiskRationale: form.residualRiskRationale.trim(),
    requiredActivitiesSatisfied: form.requiredActivitiesSatisfied,
    reasonForChange: form.reasonForChange.trim(),
    idempotencyKey: submissionIdempotencyKey.value,
  });
}
</script>

<template>
  <ClinicalModal
    :model-value="modelValue"
    title="Record Release Disposition"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <form
      id="form-release-disposition"
      class="assure-form"
      @submit.prevent="handleSubmit"
    >
      <div class="assure-field-row">
        <div class="assure-field">
          <label for="disp-use-revision">Use Revision</label>
          <input
            id="disp-use-revision"
            v-model="form.useRevision"
            class="assure-input"
            required
            placeholder="REL-2026-Q4.1"
          />
        </div>
        <div class="assure-field">
          <label for="disp-risk-level">Risk Level</label>
          <select
            id="disp-risk-level"
            v-model="form.riskLevel"
            class="assure-input"
          >
            <option value="Low">Low</option>
            <option value="Medium">Medium</option>
            <option value="High">High</option>
          </select>
        </div>
      </div>
      <div class="assure-field">
        <label for="disp-evidence">Control Evidence Summary</label>
        <input
          id="disp-evidence"
          v-model="form.controlEvidenceSummary"
          class="assure-input"
          placeholder="All targeted SDV and CAPA verifications reviewed"
        />
      </div>
      <div class="assure-field">
        <label for="disp-rationale">Residual Risk Rationale</label>
        <textarea
          id="disp-rationale"
          v-model="form.residualRiskRationale"
          class="assure-input assure-textarea"
          rows="3"
          required
          placeholder="Document residual risk acceptance and quality posture..."
        />
      </div>
      <div class="assure-checkbox-row">
        <input
          id="disp-activities-satisfied"
          v-model="form.requiredActivitiesSatisfied"
          type="checkbox"
        />
        <label for="disp-activities-satisfied">
          Required quality verification activities satisfied
        </label>
      </div>
      <div class="assure-field">
        <label for="disp-reason">Reason for Change</label>
        <input
          id="disp-reason"
          v-model="form.reasonForChange"
          class="assure-input"
          required
          placeholder="Sponsor QA Part 11 release disposition attestation"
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
        <button type="submit" class="assure-btn assure-btn-primary">
          Continue to Part 11 Signature
        </button>
      </div>
    </form>
  </ClinicalModal>
</template>
