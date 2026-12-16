<template>
  <div>
    <ClinicalModal
      v-if="!showSignatureModal"
      :is-open="true"
      :teleport="false"
      :dismissible="!submitting"
      size="sm"
      backdrop-class="modal-backdrop"
      dialog-class="modal-content card"
      :title="
        mode === 'binder'
          ? 'Assemble Inspection Binder'
          : 'Export Inspection Log'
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
          Generates an archival ISO 19005-2 PDF/A-2b inspection binder anchored
          to the PostgreSQL Merkle audit chain and signed under 21 CFR Part 11
          via authenticated step-up attestation.
        </p>
        <div v-if="submitError" class="modal-error" role="alert">
          {{ submitError }}
        </div>
        <div class="modal-field">
          <label for="binder-study-select" class="modal-label"
            >Clinical Study</label
          >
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
      </template>

      <template v-else>
        <div v-if="submitError" class="modal-error" role="alert">
          {{ submitError }}
        </div>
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
              <label for="auditor-export-start-date" class="modal-sublabel"
                >Start Date</label
              >
              <input
                id="auditor-export-start-date"
                v-model="startDate"
                type="date"
                class="export-start-date modal-input touch-target-interactive"
              />
            </div>
            <div>
              <label for="auditor-export-end-date" class="modal-sublabel"
                >End Date</label
              >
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
          {{ submitButtonLabel }}
        </button>
      </template>
    </ClinicalModal>

    <SignatureCaptureModal
      v-if="mode === 'binder' && showSignatureModal"
      :is-open="showSignatureModal"
      :attestation="binderAttestation"
      action-url="/api/v1/assure/inspection-binder"
      semantic-action="assure.inspection_binder.assemble"
      :on-sign="handleSignedBinderAssembly"
      @cancel="showSignatureModal = false"
      @success="handleSignatureSuccess"
    />
  </div>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import { ClinicalModal } from "ui/components";
import {
  AUDITOR_STUDY_OPTIONS,
  downloadAttributedAuditExport,
  fetchAttributedAuditExportEntries,
  useAssembleInspectionBinderMutation,
  type AttributedAuditEntry,
  type InspectionBinderSummary,
} from "../../composables/useAuditorQueries";
import SignatureCaptureModal from "../../features/signatures/components/SignatureCaptureModal.vue";
import { useAuditorStore } from "../../stores/auditor";
import { useAuthStore } from "../../stores/auth.js";
import { buildBinderAttestation } from "./binderAttestation";
import "./auditorPortal.css";

const props = withDefaults(
  defineProps<{
    mode?: "binder" | "log";
    defaultStudyCode?: string;
    merkleRootDigest?: string;
    entries?: ReadonlyArray<AttributedAuditEntry>;
  }>(),
  {
    mode: "log",
    defaultStudyCode: "ONC-2026-041",
    merkleRootDigest: "",
    entries: undefined,
  }
);

const emit = defineEmits<{
  (e: "close"): void;
  (e: "assembled", binder: InspectionBinderSummary): void;
}>();

const auditorStore = useAuditorStore();
const authStore = useAuthStore();
const assembleMutation = useAssembleInspectionBinderMutation();
const studyOptions = AUDITOR_STUDY_OPTIONS;

const selectedStudyCode = ref(props.defaultStudyCode || studyOptions[0].code);
const reasonForChange = ref(
  "FDA BIMO pre-inspection regulatory evidence binder attestation"
);
const submitError = ref<string | null>(null);
const showSignatureModal = ref(false);
const exportFormat = ref<"CSV" | "JSON">("CSV");
const startDate = ref(auditorStore.filters.dateRange.start);
const endDate = ref(auditorStore.filters.dateRange.end);
const exportingLog = ref(false);

const selectedStudy = computed(
  () =>
    studyOptions.find((s) => s.code === selectedStudyCode.value) ||
    studyOptions[0]
);

const binderAttestation = computed(() =>
  buildBinderAttestation(
    authStore as unknown as Record<string, unknown>,
    selectedStudy.value.code,
    props.merkleRootDigest
  )
);

const submitting = computed(
  () => exportingLog.value || assembleMutation.isPending.value
);
const canAssemble = computed(() => reasonForChange.value.trim().length > 0);

const submitButtonLabel = computed(() => {
  if (props.mode === "binder") {
    return submitting.value
      ? "Assembling PDF/A-2b..."
      : "Sign & Assemble Binder";
  }
  return submitting.value ? "Exporting..." : "Download Export";
});

async function handleSignedBinderAssembly(
  sigToken: string,
  _meaningCode: string,
  metadata: { signerName: string }
): Promise<InspectionBinderSummary> {
  return assembleMutation.mutateAsync({
    study_key: selectedStudy.value.key,
    study_code: selectedStudy.value.code,
    signer_display_name:
      metadata.signerName ||
      binderAttestation.value.authenticatedSigner.fullName,
    reason_for_change: reasonForChange.value.trim(),
    sig_token: sigToken,
  });
}

function handleSignatureSuccess(result: unknown): void {
  showSignatureModal.value = false;
  if (result && typeof result === "object") {
    emit("assembled", result as InspectionBinderSummary);
  }
  emit("close");
}

async function handleSubmit(): Promise<void> {
  submitError.value = null;
  if (props.mode === "binder") {
    showSignatureModal.value = true;
    return;
  }
  exportingLog.value = true;
  try {
    const sameDates =
      startDate.value === auditorStore.filters.dateRange.start &&
      endDate.value === auditorStore.filters.dateRange.end;
    const entries =
      props.entries?.length && sameDates
        ? props.entries
        : await fetchAttributedAuditExportEntries({
            scope: auditorStore.filters.scope || undefined,
            actor: auditorStore.filters.user || undefined,
            from: startDate.value || undefined,
            to: endDate.value || undefined,
          });
    auditorStore.setFilters({
      dateRange: { start: startDate.value, end: endDate.value },
    });
    downloadAttributedAuditExport(entries, exportFormat.value);
    emit("close");
  } catch (err: unknown) {
    submitError.value =
      err instanceof Error ? err.message : "Failed to export audit log.";
  } finally {
    exportingLog.value = false;
  }
}
</script>
