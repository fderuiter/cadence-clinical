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
        Regulatory Inspection Mode<template v-if="formattedExpiry">
          · Session Expires {{ formattedExpiry }}</template
        >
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

    <!-- Unified Auditor Tabs: Live Trail + Persisted PDF/A-2b Binders -->
    <div class="workspace-body">
      <ClinicalTabs
        v-model="activeTab"
        :tabs="AUDITOR_TABS"
        variant="underline"
        aria-label="Regulatory inspection views"
      />
      <div
        id="auditor-panel-trail"
        role="tabpanel"
        :hidden="activeTab !== 'trail'"
      >
        <AuditTrailViewer
          v-if="activeTab === 'trail'"
          :events="filteredEntries"
          :loading="evidenceQuery.isLoading.value"
        />
      </div>
      <div
        id="auditor-panel-binders"
        role="tabpanel"
        :hidden="activeTab !== 'binders'"
      >
        <InspectionBinderPortalSection
          v-if="activeTab === 'binders'"
          embedded
          :study-key="activeStudyKey"
          :study-code="activeStudyCode"
        />
      </div>
    </div>

    <AuditorExportModal
      v-if="activeModalMode"
      :mode="activeModalMode"
      :default-study-code="activeStudyCode"
      :merkle-root-digest="integrityQuery.data.value?.merkle_root_sha256 || ''"
      :entries="filteredEntries"
      @close="activeModalMode = null"
      @assembled="handleBinderAssembled"
    />
  </main>
</template>

<script setup lang="ts">
import { computed, defineAsyncComponent, ref } from "vue";
import { useRoute } from "vue-router";
import { ClinicalTabs } from "ui/components";
import AuditTrailViewer from "@/components/auditor/AuditTrailViewer.vue";
import "@/components/auditor/auditorPortal.css";
import {
  AUDITOR_STUDY_OPTIONS,
  auditorQueryClient,
  correlateAuditEntriesWithReceipts,
  useAuditIntegrityQuery,
  useCoreSignatureReceiptsQuery,
  useKernelAuditEvidenceQuery,
  type AuditLogParams,
  type CoreSignatureReceiptQueryParams,
} from "@/composables/useAuditorQueries";
import { useAuditorStore } from "@/stores/auditor";
import { useAuthStore } from "@/stores/auth";

const AuditChainVerificationBanner = defineAsyncComponent(
  () => import("@/components/auditor/AuditChainVerificationBanner.vue")
);
const AuditorExportModal = defineAsyncComponent(
  () => import("@/components/auditor/AuditorExportModal.vue")
);
const InspectionBinderPortalSection = defineAsyncComponent(
  () => import("@/components/auditor/InspectionBinderPortalSection.vue")
);

const AUDITOR_TABS = [
  {
    id: "trail",
    label: "Audit & Signature Trail",
    dataTestid: "tab-auditor-trail",
    panelId: "auditor-panel-trail",
  },
  {
    id: "binders",
    label: "Persisted Inspection Binders",
    dataTestid: "tab-auditor-binders",
    panelId: "auditor-panel-binders",
  },
];

const UUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const route = useRoute();
const auditorStore = useAuditorStore();
const authStore = useAuthStore();
const activeTab = ref("trail");
const activeModalMode = ref<"log" | "binder" | null>(null);
const localTimeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";

const activeStudyCode = computed(() => {
  const query = route?.query;
  const candidate = String(query?.studyCode ?? query?.studyId ?? "").trim();
  return candidate && !UUID_PATTERN.test(candidate) ? candidate : "";
});

const activeStudyKey = computed(() => {
  const query = route?.query;
  const qKey = String(query?.studyKey ?? "").trim();
  if (qKey) return qKey;
  const qId = String(query?.studyId ?? "").trim();
  if (UUID_PATTERN.test(qId)) return qId;
  if (!activeStudyCode.value) return "";
  const match = AUDITOR_STUDY_OPTIONS.find(
    (s) => s.code.toLowerCase() === activeStudyCode.value.toLowerCase()
  );
  return match?.key ?? "";
});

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
  const raw = authStore.tokenExpiresAt;
  if (typeof raw !== "number" || !Number.isFinite(raw) || raw <= 0) {
    return null;
  }
  const parsed = new Date(raw);
  if (Number.isNaN(parsed.getTime())) return null;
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
  auditorQueryClient.invalidateQueries({
    queryKey: ["auditor", "binders"],
  });
}
</script>
