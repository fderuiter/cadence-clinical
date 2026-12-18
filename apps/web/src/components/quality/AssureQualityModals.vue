<script setup lang="ts">
import { reactive, watch } from "vue";
import { ClinicalModal } from "ui/components";
import AssureCtqModal from "./AssureCtqModal.vue";
import type {
  AssureCapaSummary,
  CtqFactorSummary,
} from "../../composables/useAssureQualityQueries";

const props = defineProps<{
  ctqModalOpen: boolean;
  capaModalOpen: boolean;
  closeCapaTarget: AssureCapaSummary | null;
  ctqFactors: readonly CtqFactorSummary[];
  submittingCtq: boolean;
  submittingCapa: boolean;
  closingCapa: boolean;
}>();

const emit = defineEmits<{
  (e: "update:ctqModalOpen", value: boolean): void;
  (e: "update:capaModalOpen", value: boolean): void;
  (e: "cancel-close-capa"): void;
  (
    e: "submit-ctq",
    payload: {
      factorCode: string;
      title: string;
      riskLevel: string;
      toleranceLimit: string;
      reasonForChange: string;
    }
  ): void;
  (
    e: "submit-capa",
    payload: {
      ctqFactorId: string;
      capaCode: string;
      severity: string;
      summary: string;
      reasonForChange: string;
    }
  ): void;
  (e: "submit-close-capa", resolutionReason: string): void;
}>();

const capaForm = reactive({
  ctqFactorId: "",
  capaCode: "",
  severity: "Major",
  summary: "",
  reasonForChange: "",
});
const closeCapaReason = reactive({ value: "" });

watch(
  () => props.capaModalOpen,
  (open) => {
    if (!open) return;
    Object.assign(capaForm, {
      ctqFactorId: props.ctqFactors[0]?.factor_id ?? "",
      capaCode: "",
      severity: "Major",
      summary: "",
      reasonForChange: "",
    });
  }
);

watch(
  () => props.closeCapaTarget,
  (target) => {
    if (target) closeCapaReason.value = "";
  }
);
</script>

<template>
  <AssureCtqModal
    :model-value="ctqModalOpen"
    :submitting="submittingCtq"
    @update:model-value="emit('update:ctqModalOpen', $event)"
    @submit="emit('submit-ctq', $event)"
  />

  <ClinicalModal
    :model-value="capaModalOpen"
    title="Open CAPA Record"
    @update:model-value="emit('update:capaModalOpen', $event)"
  >
    <form
      id="form-open-capa"
      class="assure-form"
      @submit.prevent="emit('submit-capa', { ...capaForm })"
    >
      <div class="assure-field">
        <label for="capa-ctq-factor">Linked CTQ Factor</label>
        <select
          id="capa-ctq-factor"
          v-model="capaForm.ctqFactorId"
          class="assure-input"
          required
        >
          <option
            v-for="factor in ctqFactors"
            :key="factor.factor_id"
            :value="factor.factor_id"
          >
            {{ factor.factor_code }} — {{ factor.title }}
          </option>
        </select>
      </div>
      <div class="assure-field">
        <label for="capa-code">CAPA Code</label>
        <input
          id="capa-code"
          v-model="capaForm.capaCode"
          class="assure-input"
          required
          placeholder="CAPA-2026-041"
        />
      </div>
      <div class="assure-field">
        <label for="capa-severity">Severity</label>
        <select
          id="capa-severity"
          v-model="capaForm.severity"
          class="assure-input"
        >
          <option value="Minor">Minor</option>
          <option value="Major">Major</option>
          <option value="Critical">Critical</option>
        </select>
      </div>
      <div class="assure-field">
        <label for="capa-summary">Summary</label>
        <input
          id="capa-summary"
          v-model="capaForm.summary"
          class="assure-input"
          required
          placeholder="Site 104 Consent Versioning"
        />
      </div>
      <div class="assure-field">
        <label for="capa-reason">Reason for Change (X-Change-Reason)</label>
        <input
          id="capa-reason"
          v-model="capaForm.reasonForChange"
          class="assure-input"
          required
          placeholder="Monitoring visit finding"
        />
      </div>
      <div class="assure-modal-footer">
        <button
          type="button"
          class="assure-btn"
          @click="emit('update:capaModalOpen', false)"
        >
          Cancel
        </button>
        <button
          type="submit"
          class="assure-btn assure-btn-primary"
          :disabled="submittingCapa"
        >
          {{ submittingCapa ? "Opening..." : "Open CAPA" }}
        </button>
      </div>
    </form>
  </ClinicalModal>

  <ClinicalModal
    :model-value="Boolean(closeCapaTarget)"
    :title="`Close ${closeCapaTarget?.capa_code || 'CAPA'}`"
    @update:model-value="if (!$event) emit('cancel-close-capa');"
  >
    <form
      id="form-close-capa"
      class="assure-form"
      @submit.prevent="emit('submit-close-capa', closeCapaReason.value)"
    >
      <div class="assure-field">
        <label for="capa-close-reason">
          Resolution Reason (X-Change-Reason)
        </label>
        <input
          id="capa-close-reason"
          v-model="closeCapaReason.value"
          class="assure-input"
          required
          placeholder="Verified site retraining and re-consent"
        />
      </div>
      <div class="assure-modal-footer">
        <button
          type="button"
          class="assure-btn"
          @click="emit('cancel-close-capa')"
        >
          Cancel
        </button>
        <button
          type="submit"
          class="assure-btn assure-btn-primary"
          :disabled="closingCapa"
        >
          {{ closingCapa ? "Closing..." : "Confirm CAPA Closure" }}
        </button>
      </div>
    </form>
  </ClinicalModal>
</template>
