<script setup lang="ts">
import { defineAsyncComponent, ref } from "vue";
import { ClinicalTabs } from "ui/components";
import AssureGovernanceRail from "./AssureGovernanceRail.vue";
import AssureQualityModals from "./AssureQualityModals.vue";
import AssureQualityTables from "./AssureQualityTables.vue";
import { useAssureQualityWorkbench } from "./useAssureQualityWorkbench";
import "./assureQualityWorkbench.css";

const SignatureCaptureModal = defineAsyncComponent(
  () => import("../SignatureCaptureModal.vue")
);
const AssureKriMonitoringPanel = defineAsyncComponent(
  () => import("./AssureKriMonitoringPanel.vue")
);
const AssureReleaseDispositionPanel = defineAsyncComponent(
  () => import("./AssureReleaseDispositionPanel.vue")
);

const QUALITY_TABS = [
  {
    id: "ctq-capa",
    label: "CTQ & CAPA",
    dataTestid: "tab-assure-ctq-capa",
    panelId: "assure-panel-ctq-capa",
  },
  {
    id: "kri",
    label: "KRI Monitoring",
    dataTestid: "tab-assure-kri",
    panelId: "assure-panel-kri",
  },
  {
    id: "disposition",
    label: "Release Disposition",
    dataTestid: "tab-assure-disposition",
    panelId: "assure-panel-disposition",
  },
];

const activeTab = ref("ctq-capa");
const wb = useAssureQualityWorkbench();
const { scope } = wb;
</script>

<template>
  <section class="assure-workbench" aria-labelledby="assure-quality-heading">
    <header class="assure-header">
      <div>
        <h1 id="assure-quality-heading" class="assure-header-title">
          Quality management
        </h1>
        <div class="assure-header-meta">
          <span class="assure-scope-chip">
            {{ scope.studyDisplayLabel.value }}
          </span>
          <span class="assure-scope-chip">
            {{ scope.siteDisplayLabel.value }}
          </span>
          <span>Timestamps in UTC (Local: {{ scope.timezoneLabel }})</span>
        </div>
      </div>
      <button
        type="button"
        class="assure-btn assure-btn-secondary"
        :disabled="!scope.studyKey.value || wb.ctqQuery.isFetching.value"
        @click="wb.handleRefresh"
      >
        Refresh
      </button>
    </header>

    <div
      v-if="wb.banner.value"
      role="status"
      :class="
        wb.banner.value.tone === 'success'
          ? 'assure-banner assure-banner-success'
          : 'assure-banner assure-banner-error'
      "
    >
      {{ wb.banner.value.text }}
    </div>

    <div class="assure-grid">
      <div class="assure-column">
        <ClinicalTabs
          v-model="activeTab"
          :tabs="QUALITY_TABS"
          variant="underline"
          aria-label="Quality management sections"
          list-class="assure-tabs"
        />
        <div
          id="assure-panel-ctq-capa"
          role="tabpanel"
          :hidden="activeTab !== 'ctq-capa'"
        >
          <AssureQualityTables
            v-if="activeTab === 'ctq-capa'"
            :can-write-ctq="scope.canWriteCtq.value"
            :can-write-capa="scope.canWriteCapa.value"
            :ctq-factors="wb.ctqFactors.value"
            :capas="wb.capas.value"
            @open-ctq-modal="wb.ctqModalOpen.value = true"
            @open-capa-modal="wb.capaModalOpen.value = true"
            @close-capa="wb.closeCapaTarget.value = $event"
          />
        </div>
        <div
          id="assure-panel-kri"
          role="tabpanel"
          :hidden="activeTab !== 'kri'"
        >
          <AssureKriMonitoringPanel
            v-if="activeTab === 'kri'"
            :study-key="scope.studyKey.value"
            :tenant-key="scope.tenantKey.value"
            :capas="wb.capas.value"
            :can-read-kri="scope.canReadKri.value"
            :can-write-kri="scope.canWriteKri.value"
            :can-evaluate-kri="scope.canEvaluateKri.value"
            :can-review-kri="scope.canReviewKri.value"
            @notify="wb.setBanner($event.tone, $event.text)"
          />
        </div>
        <div
          id="assure-panel-disposition"
          role="tabpanel"
          :hidden="activeTab !== 'disposition'"
        >
          <AssureReleaseDispositionPanel
            v-if="activeTab === 'disposition'"
            :study-key="scope.studyKey.value"
            :tenant-key="scope.tenantKey.value"
            :timezone-label="scope.timezoneLabel"
            :capas="wb.capas.value"
            :can-read-disposition="scope.canReadDisposition.value"
            :can-write-disposition="scope.canWriteDisposition.value"
            :can-read-kri="scope.canReadKri.value"
            :build-disposition-attestation="
              (v, d) => scope.buildQualityAttestation('disposition', v, d)
            "
            @notify="wb.setBanner($event.tone, $event.text)"
          />
        </div>
      </div>

      <AssureGovernanceRail
        :can-evaluate-lock-readiness="scope.canEvaluateLockReadiness.value"
        :can-enforce-lock="scope.canEnforceLock.value"
        :can-export-inspection-binder="scope.canExportInspectionBinder.value"
        :readiness="wb.readiness.value"
        :lock-result="wb.lockResult.value"
        :binder-result="wb.binderResult.value"
        :latest-disposition="wb.latestDisposition.value"
        :evaluating-readiness="wb.evalReadinessMutation.isPending.value"
        :locking-study="wb.lockStudyMutation.isPending.value"
        :assembling-binder="wb.binderMutation.isPending.value"
        @evaluate-readiness="wb.handleEvaluateReadiness"
        @request-lock="wb.signatureAction.value = 'lock'"
        @request-binder="wb.signatureAction.value = 'binder'"
      />
    </div>

    <AssureQualityModals
      v-model:ctq-modal-open="wb.ctqModalOpen.value"
      v-model:capa-modal-open="wb.capaModalOpen.value"
      :close-capa-target="wb.closeCapaTarget.value"
      :ctq-factors="wb.ctqFactors.value"
      :submitting-ctq="wb.registerCtqMutation.isPending.value"
      :submitting-capa="wb.openCapaMutation.isPending.value"
      :closing-capa="wb.closeCapaMutation.isPending.value"
      @cancel-close-capa="wb.closeCapaTarget.value = null"
      @submit-ctq="wb.handleRegisterCtq"
      @submit-capa="wb.handleOpenCapa"
      @submit-close-capa="wb.handleCloseCapa"
    />
    <SignatureCaptureModal
      v-if="wb.signatureAction.value"
      :is-open="Boolean(wb.signatureAction.value)"
      :attestation="wb.qualitySignConfig.value.attestation"
      :action-url="wb.qualitySignConfig.value.url"
      :semantic-action="wb.qualitySignConfig.value.semantic"
      :on-sign="wb.handleSignedQualityAction"
      @cancel="wb.signatureAction.value = null"
      @success="wb.signatureAction.value = null"
    />
  </section>
</template>
