<!-- apps/web/src/views/AuditorView.vue -->
<template>
  <div class="auditor-workspace" style="padding: 20px">
    <div
      class="inspection-banner"
      style="
        background: var(--semantic-color-info-bg-soft);
        padding: 12px 16px;
        border-left: 4px solid var(--accent);
        border-radius: 4px;
        margin-bottom: 20px;
        display: flex;
        justify-content: space-between;
        align-items: center;
        font-size: 13px;
      "
    >
      <span
        class="badge badge-info"
        style="
          font-weight: bold;
          background: var(--accent);
          color: var(--semantic-color-text-on-accent);
          padding: 4px 8px;
          border-radius: 4px;
        "
        >REGULATORY INSPECTION MODE</span
      >
      <span
        >Session Expires: {{ auditorStore.inspectionSession?.expiresAt }}</span
      >
    </div>
    <header
      class="workspace-header"
      style="
        display: flex;
        justify-content: space-between;
        align-items: center;
        margin-bottom: 20px;
      "
    >
      <h1 style="margin: 0; font-size: 20px; font-weight: 600">
        Regulatory Audit &amp; Inspection Trail
      </h1>
      <button class="btn btn-secondary" @click="showExportModal = true">
        Export Inspection Log
      </button>
    </header>
    <ClinicalLiveRegion
      region-id="auditor-workspace-status"
      variant="sr-only"
      politeness="polite"
      :message="auditorStatusMessage"
    />
    <div class="workspace-body">
      <AuditTrailViewer :events="auditorStore.auditEvents" />
    </div>
    <AuditorExportModal
      v-if="showExportModal"
      @close="showExportModal = false"
    />
  </div>
</template>

<script setup>
import { ref, onMounted, watch } from "vue";
import { ClinicalLiveRegion, useStatusAnnouncer } from "ui";
import { useAuditorStore } from "@/stores/auditor";
import AuditTrailViewer from "@/components/auditor/AuditTrailViewer.vue";
import AuditorExportModal from "@/components/auditor/AuditorExportModal.vue";

const auditorStore = useAuditorStore();
const showExportModal = ref(false);

const {
  politeMessage: auditorStatusMessage,
  announcePolite: announceAuditorStatus,
} = useStatusAnnouncer({ debounceMs: 150 });

watch(
  () => auditorStore.auditEvents?.length ?? 0,
  (count) => {
    announceAuditorStatus(
      count === 0
        ? "No regulatory audit trail events match the active filters."
        : `Showing ${count} regulatory audit trail ${count === 1 ? "event" : "events"}.`
    );
  },
  { immediate: true }
);

onMounted(() => {
  auditorStore.fetchAuditLogs();
});
</script>
