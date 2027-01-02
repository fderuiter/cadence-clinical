<template>
  <section
    class="auditor-portal"
    aria-label="Regulatory Auditor and Inspection Portal"
  >
    <!-- Page Header -->
    <div class="auditor-portal__header">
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

    <div v-if="downloadError" class="auditor-portal__error" role="alert">
      <strong>Download Failed:</strong> {{ downloadError }}
    </div>

    <div class="auditor-portal__layout">
      <!-- Primary Column: Chain Verification Strip + Tabbed Portal Views -->
      <div class="auditor-portal__main">
        <AuditChainVerificationBanner
          :integrity="integrityData"
          :loading="integrityQuery.isFetching.value"
          @verify="handleVerifyLedgerChain"
        />

        <ClinicalTabs
          v-model="activeTab"
          :tabs="portalTabs"
          variant="underline"
          aria-label="Regulatory Auditor Portal Sections"
          list-class="auditor-portal__tabs"
          id-prefix="auditor-portal"
        />

        <div
          v-if="activeTab === 'binders'"
          id="auditor-portal-panel-binders"
          role="tabpanel"
          aria-labelledby="auditor-portal-tab-binders"
        >
          <!-- Assembled Inspection Binders Table -->
          <div class="binders-card">
            <div class="binders-card__header">
              <h2 class="binders-card__title">Assembled Inspection Binders</h2>
              <span class="binders-card__meta tabular-nums">
                {{ binders.length }} Sealed
                {{ binders.length === 1 ? "Binder" : "Binders" }} · Study
                {{ activeStudyCode }}
              </span>
            </div>

            <div
              v-if="bindersQuery.isLoading.value"
              class="binders-card__empty"
            >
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

        <div
          v-else-if="activeTab === 'checkpoints'"
          id="auditor-portal-panel-checkpoints"
          role="tabpanel"
          aria-labelledby="auditor-portal-tab-checkpoints"
        >
          <SignedAuditCheckpointPanel />
        </div>

        <div
          v-else
          id="auditor-portal-panel-legal-holds"
          role="tabpanel"
          aria-labelledby="auditor-portal-tab-legal-holds"
        >
          <LegalHoldsGovernancePanel :default-study-code="activeStudyCode" />
        </div>
      </div>

      <!-- Right 420px Slide-Over Tamper Verification Drawer -->
      <BinderVerificationDrawer
        v-if="activeTab === 'binders' && selectedBinder"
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
import { computed, defineAsyncComponent, ref } from "vue";
import { ClinicalDataTable, ClinicalIcon, ClinicalTabs } from "ui/components";
import {
  downloadInspectionBinderFile,
  useAuditIntegrityQuery,
  useInspectionBindersQuery,
  useVerifyInspectionBinderQuery,
  type InspectionBinderSummary,
} from "../../composables/useAuditorQueries";
import AuditChainVerificationBanner from "./AuditChainVerificationBanner.vue";
import {
  AUDITOR_PORTAL_TABS as portalTabs,
  formatBinderSealedAt as formatSealedAt,
  INSPECTION_BINDER_COLUMNS as binderColumns,
} from "./inspectionBinderTableConfig";
import "./auditorPortal.css";

const AuditorExportModal = defineAsyncComponent(
  () => import("./AuditorExportModal.vue")
);
const BinderVerificationDrawer = defineAsyncComponent(
  () => import("./BinderVerificationDrawer.vue")
);
const LegalHoldsGovernancePanel = defineAsyncComponent(
  () => import("./LegalHoldsGovernancePanel.vue")
);
const SignedAuditCheckpointPanel = defineAsyncComponent(
  () => import("./SignedAuditCheckpointPanel.vue")
);

const activeTab = ref<"binders" | "checkpoints" | "legal-holds">("binders");

function getBinderRowClass(row: InspectionBinderSummary): string {
  return selectedBinder.value?.binder_id === row.binder_id
    ? "binders-table__row--selected"
    : "";
}

const studyKeyRef = computed<string | undefined>(() => undefined);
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
const binders = computed(() => bindersQuery.data.value?.items ?? []);

const activeStudyCode = computed(
  () => binders.value[0]?.study_code || "ONC-2026-041"
);

const verificationErrorMessage = computed(() => {
  const err = verificationQuery.error.value;
  if (!err) return null;
  return err instanceof Error ? err.message : String(err);
});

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
