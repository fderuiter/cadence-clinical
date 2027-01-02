<template>
  <section
    class="auditor-portal"
    aria-label="Regulatory Auditor and Inspection Portal"
  >
    <!-- Page Header -->
    <div v-if="!embedded" class="auditor-portal__header">
      <h1 class="auditor-portal__title">
        Regulatory Auditor &amp; Inspection Portal
      </h1>
      <button
        type="button"
        class="auditor-portal__cta"
        @click="showAssembleModal = true"
      >
        <ClinicalIcon name="file-signature" :size="16" />
        <span>Assemble Inspection Binder</span>
      </button>
    </div>
    <div v-else class="auditor-portal__header">
      <h2 class="auditor-portal__title">Persisted Inspection Binders</h2>
      <button
        type="button"
        class="auditor-portal__cta"
        @click="showAssembleModal = true"
      >
        <ClinicalIcon name="file-signature" :size="16" />
        <span>Assemble Inspection Binder</span>
      </button>
    </div>

    <div v-if="downloadError" class="auditor-portal__error" role="alert">
      <strong>Download Failed:</strong> {{ downloadError }}
    </div>

    <div class="auditor-portal__layout">
      <!-- Primary Column: Chain Verification Strip + Inspection Binders Table -->
      <div class="auditor-portal__main">
        <AuditChainVerificationBanner
          v-if="!embedded"
          :integrity="integrityData"
          :loading="integrityQuery.isFetching.value"
          @verify="handleVerifyLedgerChain"
        />

        <!-- Assembled Inspection Binders Table -->
        <div class="binders-card">
          <div class="binders-card__header">
            <h2 class="binders-card__title">Assembled Inspection Binders</h2>
            <span class="binders-card__meta tabular-nums">
              {{ binders.length }} Sealed
              {{ binders.length === 1 ? "Binder" : "Binders"
              }}<template v-if="activeStudyCode">
                · Study {{ activeStudyCode }}</template
              >
            </span>
          </div>

          <div v-if="bindersQuery.isLoading.value" class="binders-card__empty">
            <div class="spinner" />
            <span>Loading persisted PDF/A-2b inspection binders...</span>
          </div>

          <div v-else-if="binders.length === 0" class="binders-card__empty">
            No inspection binders have been assembled yet for this study. Use
            <strong>Assemble Inspection Binder</strong> to generate a 21 CFR
            Part 11 signed PDF/A-2b evidence package.
          </div>

          <div v-else class="binders-table-wrap">
            <ClinicalDataTable
              :columns="binderColumns"
              :data="binders"
              row-key="binder_id"
              caption="Assembled PDF/A-2b inspection binders"
              :row-class="getBinderRowClass"
              @row-click="selectBinderForVerification"
            >
              <template #cell-binder_code="{ row }">
                <span class="binders-table__code tabular-nums">
                  {{ row.binder_code }}
                </span>
              </template>
              <template #cell-scope="{ row }">
                <span class="tabular-nums">
                  {{ row.ctq_factor_count }} CtQ ·
                  {{ row.open_capa_count }} Open CAPA
                </span>
              </template>
              <template #cell-is_study_locked="{ row }">
                {{ row.is_study_locked ? "Locked" : "Active" }}
              </template>
              <template #cell-assembled_at_utc="{ row }">
                <span class="binders-table__time tabular-nums">
                  {{ formatSealedAt(row.assembled_at_utc) }}
                </span>
              </template>
              <template #cell-actions="{ row }">
                <div class="binders-table__actions" @click.stop>
                  <button
                    type="button"
                    class="binders-table__action-download"
                    :disabled="downloadingBinderId === row.binder_id"
                    @click="handleDownloadBinder(row)"
                  >
                    {{
                      downloadingBinderId === row.binder_id
                        ? "Downloading..."
                        : "Download PDF/A-2b"
                    }}
                  </button>
                  <button
                    type="button"
                    class="binders-table__action-verify"
                    @click="selectBinderForVerification(row)"
                  >
                    Verify
                  </button>
                </div>
              </template>
            </ClinicalDataTable>
          </div>
        </div>
      </div>

      <!-- Right 420px Slide-Over Tamper Verification Drawer -->
      <BinderVerificationDrawer
        v-if="selectedBinder"
        :binder="selectedBinder"
        :verification="verificationQuery.data.value ?? null"
        :loading="verificationQuery.isFetching.value"
        :downloading="downloadingBinderId === selectedBinder.binder_id"
        :error-message="verificationErrorMessage"
        @close="selectedBinder = null"
        @download="handleDownloadBinder"
      />
    </div>

    <!-- Assemble Inspection Binder Modal -->
    <AuditorExportModal
      v-if="showAssembleModal"
      mode="binder"
      :default-study-code="activeStudyCode"
      @close="showAssembleModal = false"
      @assembled="handleBinderAssembled"
    />
  </section>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import { ClinicalDataTable, ClinicalIcon } from "ui/components";
import {
  downloadInspectionBinderFile,
  useAuditIntegrityQuery,
  useInspectionBindersQuery,
  useVerifyInspectionBinderQuery,
  type InspectionBinderSummary,
} from "../../composables/useAuditorQueries";
import AuditChainVerificationBanner from "./AuditChainVerificationBanner.vue";
import AuditorExportModal from "./AuditorExportModal.vue";
import BinderVerificationDrawer from "./BinderVerificationDrawer.vue";
import "./auditorPortal.css";

const props = withDefaults(
  defineProps<{
    embedded?: boolean;
    studyKey?: string;
    studyCode?: string;
  }>(),
  {
    embedded: false,
    studyKey: "",
    studyCode: "",
  }
);

const binderColumns = [
  { key: "binder_code", label: "Binder Code", cardRole: "identifier" as const },
  { key: "format", label: "Format" },
  { key: "scope", label: "Scope" },
  { key: "is_study_locked", label: "Lock State", cardRole: "status" as const },
  { key: "signer_display_name", label: "Signed By" },
  { key: "assembled_at_utc", label: "Sealed At (UTC / Local)" },
  { key: "actions", label: "Actions", align: "right" as const },
];

function getBinderRowClass(row: InspectionBinderSummary): string {
  return selectedBinder.value?.binder_id === row.binder_id
    ? "binders-table__row--selected"
    : "";
}

const studyKeyRef = computed<string | undefined>(() => {
  if (!props.embedded) return undefined;
  return props.studyKey?.trim() || props.studyCode?.trim() || undefined;
});
const integrityQuery = useAuditIntegrityQuery();
const bindersQuery = useInspectionBindersQuery(studyKeyRef);

const selectedBinder = ref<InspectionBinderSummary | null>(null);
const selectedBinderId = computed(
  () => selectedBinder.value?.binder_id ?? null
);
const verificationQuery = useVerifyInspectionBinderQuery(selectedBinderId);

const showAssembleModal = ref(false);
const downloadingBinderId = ref<string | null>(null);
const downloadError = ref<string | null>(null);

const integrityData = computed(() => integrityQuery.data.value ?? null);
const binders = computed(() => {
  const items = bindersQuery.data.value?.items ?? [];
  if (!props.embedded) return items;
  const expectedKey = props.studyKey?.trim().toLowerCase();
  const expectedCode = props.studyCode?.trim().toLowerCase();
  if (!expectedKey && !expectedCode) return items;
  return items.filter((item) => {
    const itemKey = (item.study_key || "").trim().toLowerCase();
    const itemCode = (item.study_code || "").trim().toLowerCase();
    if (expectedKey && itemKey) return itemKey === expectedKey;
    if (expectedCode && itemCode) return itemCode === expectedCode;
    return true;
  });
});

const activeStudyCode = computed(
  () => props.studyCode?.trim() || binders.value[0]?.study_code || ""
);

const verificationErrorMessage = computed(() => {
  const err = verificationQuery.error.value;
  if (!err) return null;
  return err instanceof Error ? err.message : String(err);
});

function formatSealedAt(iso: string): string {
  const parsed = new Date(iso);
  if (Number.isNaN(parsed.getTime())) return iso;
  const utc = parsed.toISOString().replace("T", " ").slice(0, 16) + " UTC";
  try {
    const localTime = new Intl.DateTimeFormat("en-US", {
      hour: "2-digit",
      minute: "2-digit",
      hour12: false,
      timeZoneName: "short",
    }).format(parsed);
    return `${utc} / ${localTime}`;
  } catch {
    return utc;
  }
}

function handleVerifyLedgerChain() {
  integrityQuery.refetch();
}

function selectBinderForVerification(binder: InspectionBinderSummary) {
  selectedBinder.value = binder;
  verificationQuery.refetch();
}

function handleBinderAssembled(binder: InspectionBinderSummary) {
  selectedBinder.value = binder;
  bindersQuery.refetch();
}

async function handleDownloadBinder(binder: InspectionBinderSummary) {
  downloadError.value = null;
  downloadingBinderId.value = binder.binder_id;
  try {
    const { blob, filename } = await downloadInspectionBinderFile(
      binder.binder_id,
      binder.binder_code
    );
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = filename || `${binder.binder_code}.pdf`;
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    URL.revokeObjectURL(url);
  } catch (err: unknown) {
    downloadError.value =
      err instanceof Error
        ? err.message
        : "Unable to download PDF/A-2b binder.";
  } finally {
    downloadingBinderId.value = null;
  }
}
</script>
