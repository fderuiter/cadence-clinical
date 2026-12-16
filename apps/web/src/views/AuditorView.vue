<!-- apps/web/src/views/AuditorView.vue -->
<template>
  <main class="auditor-workspace">
    <!-- Assure Slate-Gold Inspection Mode Banner -->
    <section
      class="inspection-banner"
      role="status"
      aria-label="Regulatory Inspection Mode"
    >
      <span class="inspection-banner__dot" aria-hidden="true" />
      <span class="inspection-banner__text tabular-nums">
        Regulatory Inspection Mode · Session Expires {{ formattedExpiry }}
      </span>
    </section>

    <!-- Page Header -->
    <header class="auditor-workspace__header">
      <h1 class="auditor-workspace__title">
        Regulatory Audit &amp; Inspection Trail
      </h1>
      <div class="auditor-workspace__actions">
        <button
          type="button"
          class="auditor-btn auditor-btn--secondary"
          @click="openModal('log')"
        >
          Export Inspection Log
        </button>
        <button
          type="button"
          class="auditor-btn auditor-btn--primary"
          @click="openModal('binder')"
        >
          Sign &amp; Assemble Binder
        </button>
      </div>
    </header>

    <!-- Per-Schema GxP Audit Chain Verification -->
    <AuditChainVerificationBanner
      :integrity="integrityQuery.data.value ?? null"
      :loading="integrityQuery.isFetching.value"
      @verify="handleVerifyLedger"
    />

    <!-- Error Alert -->
    <div v-if="auditErrorMessage" class="auditor-portal__error" role="alert">
      <strong>Audit Evidence Error:</strong> {{ auditErrorMessage }}
    </div>

    <!-- Live Kernel Audit Trail & Part 11 Signature Receipts -->
    <div class="workspace-body">
      <AuditTrailViewer
        :events="filteredEntries"
        :loading="evidenceQuery.isLoading.value"
      />
    </div>

    <AuditorExportModal
      v-if="activeModalMode"
      :mode="activeModalMode"
      :default-study-code="auditorStore.selectedStudyId"
      :merkle-root-digest="integrityQuery.data.value?.merkle_root_sha256 || ''"
      :entries="filteredEntries"
      @close="activeModalMode = null"
      @assembled="handleBinderAssembled"
    />
  </main>
</template>

<script setup lang="ts">
import { computed, defineAsyncComponent, ref } from "vue";
import AuditTrailViewer from "@/components/auditor/AuditTrailViewer.vue";
import "@/components/auditor/auditorPortal.css";
import {
  correlateAuditEntriesWithReceipts,
  useAuditIntegrityQuery,
  useCoreSignatureReceiptsQuery,
  useKernelAuditEvidenceQuery,
  type AuditLogParams,
  type CoreSignatureReceiptQueryParams,
} from "@/composables/useAuditorQueries";
import { useAuditorStore } from "@/stores/auditor";

const AuditChainVerificationBanner = defineAsyncComponent(
  () => import("@/components/auditor/AuditChainVerificationBanner.vue")
);
const AuditorExportModal = defineAsyncComponent(
  () => import("@/components/auditor/AuditorExportModal.vue")
);

const auditorStore = useAuditorStore();
const activeModalMode = ref<"log" | "binder" | null>(null);
const localTimeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";

const evidenceParams = computed<AuditLogParams>(() => ({
  scope: auditorStore.filters.scope || undefined,
  actor: auditorStore.filters.user.trim() || undefined,
  from: auditorStore.filters.dateRange.start || undefined,
  to: auditorStore.filters.dateRange.end || undefined,
  limit: 100,
}));

const receiptParams = computed<CoreSignatureReceiptQueryParams>(() => ({
  signer_id: auditorStore.filters.user.trim() || undefined,
  from: auditorStore.filters.dateRange.start || undefined,
  to: auditorStore.filters.dateRange.end || undefined,
  limit: 100,
}));

const integrityQuery = useAuditIntegrityQuery();
const evidenceQuery = useKernelAuditEvidenceQuery(evidenceParams);
const receiptsQuery = useCoreSignatureReceiptsQuery(receiptParams);

const correlatedEntries = computed(() =>
  correlateAuditEntriesWithReceipts(
    evidenceQuery.data.value?.entries ?? [],
    receiptsQuery.data.value?.items ?? [],
    evidenceQuery.data.value?.latest_checkpoint?.entry_count ?? null
  )
);

const filteredEntries = computed(() => {
  const actionFilter = auditorStore.filters.eventType.trim().toUpperCase();
  if (!actionFilter) return correlatedEntries.value;
  return correlatedEntries.value.filter(
    (entry) => (entry.action || "").toUpperCase() === actionFilter
  );
});

const auditErrorMessage = computed(() => {
  const err = evidenceQuery.error.value;
  if (!err) return null;
  return err instanceof Error ? err.message : String(err);
});

const formattedExpiry = computed(() => {
  const raw = auditorStore.inspectionSession?.expiresAt;
  if (!raw) return `— (${localTimeZone})`;
  const parsed = new Date(raw);
  if (Number.isNaN(parsed.getTime())) return `${raw} (${localTimeZone})`;
  const utc = parsed.toISOString().replace("T", " ").slice(0, 16) + " UTC";
  return `${utc} (${localTimeZone})`;
});

function openModal(mode: "log" | "binder"): void {
  activeModalMode.value = mode;
}

function handleVerifyLedger(): void {
  integrityQuery.refetch();
}

function handleBinderAssembled(): void {
  integrityQuery.refetch();
  evidenceQuery.refetch();
  receiptsQuery.refetch();
}
</script>
