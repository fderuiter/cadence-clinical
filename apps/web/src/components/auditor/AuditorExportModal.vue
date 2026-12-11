<template>
  <ClinicalModal
    :is-open="true"
    :teleport="false"
    :dismissible="!submitting"
    size="sm"
    backdrop-class="modal-backdrop"
    dialog-class="modal-content card"
    :title="
      mode === 'binder' ? 'Assemble Inspection Binder' : 'Export Inspection Log'
    "
    :aria-label="
      mode === 'binder'
        ? 'Assemble Inspection Binder Modal'
        : 'Export Inspection Log Modal'
    "
    close-label="Close modal"
    @close="emit('close')"
  >
    <template v-if="mode === 'binder'">
      <p class="modal-subtitle">
        Generates an archival ISO 19005-2 PDF/A-2b inspection binder anchored to
        the PostgreSQL Merkle audit chain and signed under 21 CFR Part 11.
      </p>

      <div v-if="submitError" class="modal-error" role="alert">
        {{ submitError }}
      </div>

      <div class="modal-field">
        <label for="binder-study-select" class="modal-label">
          Clinical Study
        </label>
        <select
          id="binder-study-select"
          v-model="selectedStudyCode"
          class="modal-input"
        >
          <option
            v-for="study in studyOptions"
            :key="study.code"
            :value="study.code"
          >
            {{ study.code }} · {{ study.title }}
          </option>
        </select>
      </div>

      <div class="modal-field">
        <label for="binder-signer-name" class="modal-label">
          Attesting Signer Name (21 CFR 11.50)
        </label>
        <input
          id="binder-signer-name"
          v-model="signerDisplayName"
          type="text"
          class="modal-input"
          placeholder="Dr. Elena Vance"
        />
      </div>

      <div class="modal-field">
        <label for="binder-reason" class="modal-label">
          Signing Meaning &amp; Reason for Assembly
        </label>
        <textarea
          id="binder-reason"
          v-model="reasonForChange"
          rows="2"
          class="modal-input"
          placeholder="FDA BIMO pre-inspection evidence package attestation"
        />
      </div>

      <div class="modal-field">
        <label for="binder-sig-token" class="modal-label">
          Single-Use Step-Up Signature Token (X-Sig-Token)
        </label>
        <input
          id="binder-sig-token"
          v-model="sigToken"
          type="password"
          autocomplete="one-time-code"
          class="modal-input"
          placeholder="Enter single-use 21 CFR Part 11 step-up token"
        />
      </div>
    </template>

    <template v-else>
      <fieldset class="modal-fieldset">
        <legend class="modal-label">Export Format</legend>
        <div class="modal-radio-row">
          <label
            for="auditor-export-format-csv"
            class="touch-target-interactive modal-radio"
          >
            <input
              id="auditor-export-format-csv"
              v-model="exportFormat"
              type="radio"
              value="CSV"
            />
            CSV
          </label>
          <label
            for="auditor-export-format-json"
            class="touch-target-interactive modal-radio"
          >
            <input
              id="auditor-export-format-json"
              v-model="exportFormat"
              type="radio"
              value="JSON"
            />
            JSON
          </label>
        </div>
      </fieldset>

      <fieldset class="modal-fieldset">
        <legend class="modal-label">Date Range Bounds</legend>
        <div class="grid-2-responsive" style="margin-top: 8px">
          <div>
            <label for="auditor-export-start-date" class="modal-sublabel">
              Start Date
            </label>
            <input
              id="auditor-export-start-date"
              v-model="startDate"
              type="date"
              class="export-start-date modal-input touch-target-interactive"
            />
          </div>
          <div>
            <label for="auditor-export-end-date" class="modal-sublabel">
              End Date
            </label>
            <input
              id="auditor-export-end-date"
              v-model="endDate"
              type="date"
              class="export-end-date modal-input touch-target-interactive"
            />
          </div>
        </div>
      </fieldset>
    </template>

    <template #footer>
      <button
        type="button"
        class="btn btn-secondary touch-target-interactive"
        :disabled="submitting"
        @click="emit('close')"
      >
        Cancel
      </button>
      <button
        type="button"
        class="btn binder-primary-btn touch-target-interactive"
        :disabled="submitting || (mode === 'binder' && !canAssemble)"
        @click="handleSubmit"
      >
        <template v-if="mode === 'binder'">
          {{ submitting ? "Assembling PDF/A-2b..." : "Sign & Assemble Binder" }}
        </template>
        <template v-else>
          {{ submitting ? "Exporting..." : "Download Export" }}
        </template>
      </button>
    </template>
  </ClinicalModal>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import { ClinicalModal } from "ui";
import {
  useAssembleInspectionBinderMutation,
  type InspectionBinderSummary,
} from "../../composables/useAuditorQueries";
import { useAuditorStore } from "../../stores/auditor";
import "./auditorPortal.css";

interface StudyOption {
  key: string;
  code: string;
  title: string;
}

const props = withDefaults(
  defineProps<{
    mode?: "binder" | "log";
    defaultStudyCode?: string;
    defaultSignerName?: string;
  }>(),
  {
    mode: "log",
    defaultStudyCode: "ONC-2026-041",
    defaultSignerName: "Dr. Elena Vance",
  }
);

const emit = defineEmits<{
  (e: "close"): void;
  (e: "assembled", binder: InspectionBinderSummary): void;
}>();

const auditorStore = useAuditorStore();
const assembleMutation = useAssembleInspectionBinderMutation();

const studyOptions: StudyOption[] = [
  {
    key: "01944c8a-0000-7000-8000-000000000041",
    code: "ONC-2026-041",
    title: "Phase III Solid Tumor",
  },
  {
    key: "01944c8a-0000-7000-8000-000000000012",
    code: "CARD-2026-012",
    title: "Phase II Heart Failure",
  },
];

const selectedStudyCode = ref(props.defaultStudyCode || studyOptions[0].code);
const signerDisplayName = ref(props.defaultSignerName || "Dr. Elena Vance");
const reasonForChange = ref(
  "FDA BIMO pre-inspection regulatory evidence binder attestation"
);
const sigToken = ref("");
const submitError = ref<string | null>(null);

const exportFormat = ref<"CSV" | "JSON">("CSV");
const startDate = ref(auditorStore.filters.dateRange.start);
const endDate = ref(auditorStore.filters.dateRange.end);
const exportingLog = ref(false);

const submitting = computed(
  () => exportingLog.value || assembleMutation.isPending.value
);

const canAssemble = computed(
  () =>
    signerDisplayName.value.trim().length > 0 &&
    reasonForChange.value.trim().length > 0 &&
    sigToken.value.trim().length > 0
);

async function handleSubmit() {
  submitError.value = null;
  if (props.mode === "binder") {
    const selectedStudy =
      studyOptions.find((s) => s.code === selectedStudyCode.value) ||
      studyOptions[0];
    try {
      const binder = await assembleMutation.mutateAsync({
        study_key: selectedStudy.key,
        study_code: selectedStudy.code,
        signer_display_name: signerDisplayName.value.trim(),
        reason_for_change: reasonForChange.value.trim(),
        sig_token: sigToken.value.trim(),
      });
      emit("assembled", binder);
      emit("close");
    } catch (err: unknown) {
      submitError.value =
        err instanceof Error
          ? err.message
          : "Failed to assemble inspection binder.";
    }
    return;
  }

  exportingLog.value = true;
  try {
    auditorStore.setFilters({
      dateRange: {
        start: startDate.value,
        end: endDate.value,
      },
    });
    await auditorStore.fetchAuditLogs();
    await auditorStore.exportAuditTrail(exportFormat.value);
    emit("close");
  } catch (err: unknown) {
    submitError.value =
      err instanceof Error ? err.message : "Failed to export audit log.";
  } finally {
    exportingLog.value = false;
  }
}
</script>
