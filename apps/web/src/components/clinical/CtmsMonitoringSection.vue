<template>
  <section
    id="ctms-monitoring-section"
    class="card ctms-section"
    aria-labelledby="ctms-monitoring-title"
  >
    <div class="section-header-row">
      <div>
        <h3 id="ctms-monitoring-title" class="card-title" tabindex="-1">
          Monitoring visits
        </h3>
        <p class="section-subtitle">
          Schedule monitoring visits, record structured trip findings, compile
          Part 11 signed visit letters, and complete supervisory sign-off.
        </p>
      </div>
    </div>

    <CtmsSectionScopeBar
      v-model:study="studyInput"
      v-model:site="siteInput"
      prefix="monitoring"
      form-id="monitoring-scope-form"
      aria-label="Monitoring visits scope"
      :show-study-input="!isStudyLocked"
      site-placeholder="Site code (optional)"
      :assigned-studies="assignedStudies"
      :assigned-sites="assignedSites"
      submit-id="btn-load-monitoring-visits"
      :submit-label="loading ? 'Loading...' : 'Load visits'"
      :submit-disabled="!studyInput.trim() || loading"
      :scope-guidance="scopeGuidance"
      :load-error="loadError"
      :idle-message="
        !loaded && !loading
          ? 'Select a study to view monitoring visits within your assigned scope.'
          : ''
      "
      @submit="loadVisits"
    />

    <template v-if="loaded">
      <p
        v-if="!canSignOff"
        id="ctms-visit-signoff-role-note"
        class="muted-status"
        role="note"
      >
        {{ MONITORING_VISIT_SIGNOFF_ROLE_REASON }}
      </p>
      <p
        v-if="!canSchedule"
        id="ctms-visit-schedule-role-note"
        class="muted-status"
        role="note"
      >
        {{ MONITORING_LETTER_COMPILE_ROLE_REASON }}
      </p>

      <p v-if="!visits.length" class="muted-status">
        No monitoring visits scheduled yet for this scope.
      </p>
      <ClinicalDataTable
        v-else
        hide-header
        plain
        labelled-by="ctms-monitoring-title"
        wrapper-class="table-wrap"
        table-id="monitoring-visits-table"
        table-class="data-table"
        :columns="visitColumns"
        :data="visits"
        row-key="id"
      >
        <template #cell-site_id="{ row: visit }">
          <strong>{{ visit.site_id }}</strong>
        </template>
        <template #cell-visit_type="{ row: visit }">
          {{ formatClinicalEnum(visit.visit_type) }}
        </template>
        <template #cell-cra_id="{ row: visit }">
          {{ visit.cra_id }}
        </template>
        <template #cell-scheduled_date="{ row: visit }">
          {{ formatIsoDateShort(visit.scheduled_date) }}
        </template>
        <template #cell-status="{ row: visit }">
          <span
            class="status-pill"
            :class="`visit-${visit.status.toLowerCase()}`"
          >
            {{ formatClinicalStatus(visit.status) }}
          </span>
        </template>
        <template #cell-findings="{ row: visit }">
          {{ visit.findings?.length ?? 0 }}
        </template>
        <template #cell-actions="{ row: visit }">
          <div class="action-cell">
            <button
              :id="`btn-visit-letters-${visit.id}`"
              type="button"
              class="btn btn-secondary btn-sm"
              @click="viewLetters(visit)"
            >
              Letters<span class="sr-only">
                for {{ visit.visit_type }} visit at {{ visit.site_id }}</span
              >
            </button>
            <button
              v-if="canSchedule"
              :data-testid="`btn-compile-letter-${visit.id}`"
              type="button"
              class="btn btn-secondary btn-sm"
              @click="prepareCompileLetter(visit)"
            >
              Compile letter<span class="sr-only">
                for {{ visit.visit_type }} visit at {{ visit.site_id }}</span
              >
            </button>
            <button
              v-if="canComplete && visit.status === 'SCHEDULED'"
              :data-testid="`btn-complete-visit-${visit.id}`"
              type="button"
              class="btn btn-secondary btn-sm"
              @click="prepareComplete(visit)"
            >
              Complete<span class="sr-only">
                {{ visit.visit_type }} visit at {{ visit.site_id }}</span
              >
            </button>
            <button
              v-if="canSignOff && visit.status === 'COMPLETED'"
              :data-testid="`btn-signoff-visit-${visit.id}`"
              type="button"
              class="btn btn-primary btn-sm"
              @click="prepareSignOff(visit)"
            >
              Sign off<span class="sr-only">
                {{ visit.visit_type }} visit at {{ visit.site_id }}</span
              >
            </button>
          </div>
        </template>
      </ClinicalDataTable>

      <div
        v-if="compiledLetters.length"
        id="ctms-compiled-letters-container"
        class="mutation-card"
      >
        <h4>Compiled GxP visit letters</h4>
        <ul class="letter-list">
          <li
            v-for="item in compiledLetters"
            :key="item.letterId"
            class="letter-item"
          >
            <div class="card-subheader">
              <div>
                <strong>{{ formatClinicalEnum(item.letterType) }}</strong> ·
                <span>{{ formatClinicalStatus(item.status) }}</span>
                <span v-if="item.etmfDocumentId"> · Filed in eTMF</span>
                <SupportDetails
                  summary-label="Filing &amp; seal details"
                  :detail="formatCompiledLetterDetail(item)"
                  :reference="item.pdfSha256Hash || item.letterId"
                />
              </div>
              <button
                :data-testid="`btn-download-letter-${item.letterId}`"
                type="button"
                class="btn btn-secondary btn-sm"
                @click="downloadCompiledLetter(item)"
              >
                Download PDF
              </button>
            </div>
          </li>
        </ul>
      </div>

      <div
        v-if="selectedLettersVisit"
        id="monitoring-letters-panel"
        class="mutation-card"
      >
        <div class="card-subheader">
          <h4>
            Generated letters for {{ selectedLettersVisit.site_id }} ({{
              formatClinicalEnum(selectedLettersVisit.visit_type)
            }})
          </h4>
          <button
            id="btn-close-monitoring-letters"
            type="button"
            class="btn btn-secondary btn-sm"
            @click="closeLettersPanel"
          >
            Close
          </button>
        </div>
        <p v-if="!letters.length" class="muted-status">
          No generated letters available for this visit yet.
        </p>
        <ul v-else class="letter-list">
          <li v-for="letter in letters" :key="letter.id" class="letter-item">
            <strong>{{ formatClinicalEnum(letter.letter_type) }}</strong> ·
            {{ formatIsoDateShort(letter.created_at) }}
            <pre class="letter-body">{{ letter.rendered_content }}</pre>
          </li>
        </ul>
      </div>

      <div
        v-if="activeCompleteVisit && canComplete"
        id="modal-complete-visit"
        class="mutation-card"
      >
        <h4>
          Complete {{ activeCompleteVisit.visit_type }} visit for
          {{ activeCompleteVisit.site_id }}
        </h4>
        <div class="form-row">
          <ClinicalInput
            id="complete-visit-date"
            v-model="completeActualDate"
            label="Actual date"
            type="date"
            density="compact"
            :show-query-flag="false"
          />
          <ClinicalInput
            id="complete-finding-desc"
            v-model="completeFindingDesc"
            label="Quick observation"
            type="text"
            placeholder="Describe any monitoring observation"
            density="compact"
            :show-query-flag="false"
          />
          <button
            id="btn-add-visit-finding"
            type="button"
            class="btn btn-secondary btn-sm"
            @click="addStructuredFinding"
          >
            + Add structured finding
          </button>
        </div>

        <div
          v-for="(finding, idx) in structuredFindings"
          :key="idx"
          class="form-row"
        >
          <ClinicalInput
            :id="`finding-text-${idx}`"
            v-model="finding.text"
            :label="`Finding ${idx + 1}`"
            type="text"
            placeholder="Monitoring finding description"
            density="compact"
            :show-query-flag="false"
          />
          <ClinicalInput
            :id="`finding-severity-${idx}`"
            v-model="finding.severity"
            as="select"
            label="Severity"
            density="compact"
            :show-query-flag="false"
          >
            <option value="MINOR">Minor</option>
            <option value="MAJOR">Major</option>
            <option value="CRITICAL">Critical</option>
          </ClinicalInput>
          <ClinicalInput
            :id="`finding-resolution-${idx}`"
            v-model="finding.resolution_status"
            as="select"
            label="Resolution"
            density="compact"
            :show-query-flag="false"
          >
            <option value="OPEN">Open</option>
            <option value="IN_PROGRESS">In progress</option>
            <option value="RESOLVED">Resolved</option>
          </ClinicalInput>
          <button
            type="button"
            class="btn btn-secondary btn-sm"
            @click="removeStructuredFinding(idx)"
          >
            Remove
          </button>
        </div>

        <div class="form-row">
          <ClinicalInput
            id="complete-visit-reason"
            v-model="completeReason"
            label="Reason for change"
            type="text"
            placeholder="Trip completion summary"
            density="compact"
            :show-query-flag="false"
          />
          <button
            id="btn-confirm-complete-visit"
            type="button"
            class="btn btn-primary"
            :disabled="!completeActualDate || !completeReason.trim() || saving"
            @click="confirmComplete"
          >
            {{ saving ? "Saving..." : "Submit completion" }}
          </button>
          <button
            type="button"
            class="btn btn-secondary"
            @click="cancelComplete"
          >
            Cancel
          </button>
        </div>
      </div>

      <div
        v-if="activeCompileVisit && canSchedule"
        id="modal-compile-letter"
        class="mutation-card"
      >
        <h4>
          Compile GxP visit letter for {{ activeCompileVisit.site_id }} ({{
            activeCompileVisit.visit_type
          }})
        </h4>
        <div class="form-row">
          <ClinicalInput
            id="compile-letter-template"
            v-model="compileTemplateName"
            as="select"
            label="Template"
            density="compact"
            :show-query-flag="false"
          >
            <option value="confirmation_letter">Confirmation letter</option>
            <option value="follow_up_letter">Follow-up letter</option>
          </ClinicalInput>
          <label class="checkbox-inline">
            <input
              id="compile-letter-finalize"
              v-model="compileFinalize"
              type="checkbox"
            />
            Finalize with Part 11 signature &amp; eTMF filing
          </label>
          <ClinicalInput
            id="compile-letter-reason"
            v-model="compileReason"
            label="Reason for change"
            type="text"
            placeholder="Reason for issuing visit letter"
            density="compact"
            :show-query-flag="false"
          />
          <button
            id="btn-confirm-compile-letter"
            type="button"
            class="btn btn-primary"
            :disabled="!compileReason.trim() || saving"
            @click="confirmCompileLetter"
          >
            {{ saving ? "Compiling..." : "Compile letter" }}
          </button>
          <button
            type="button"
            class="btn btn-secondary"
            @click="cancelCompileLetter"
          >
            Cancel
          </button>
        </div>
      </div>

      <div v-if="activeSignOffVisit && canSignOff" class="mutation-card">
        <h4>
          Supervisory sign-off for {{ activeSignOffVisit.site_id }} ({{
            activeSignOffVisit.visit_type
          }})
        </h4>
        <div class="form-row">
          <ClinicalInput
            id="signoff-visit-reason"
            v-model="signOffReason"
            label="Endorsement rationale"
            type="text"
            placeholder="Supervisory review endorsement"
            density="compact"
            :show-query-flag="false"
          />
          <button
            id="btn-confirm-signoff-visit"
            type="button"
            class="btn btn-primary"
            :disabled="!signOffReason.trim() || saving"
            @click="confirmSignOff"
          >
            {{ saving ? "Signing..." : "Confirm sign-off" }}
          </button>
          <button
            type="button"
            class="btn btn-secondary"
            @click="cancelSignOff"
          >
            Cancel
          </button>
        </div>
      </div>

      <form
        v-if="canSchedule"
        id="schedule-visit-form"
        class="mutation-card"
        @submit.prevent="scheduleVisit"
      >
        <h4>Schedule monitoring visit</h4>
        <div class="form-row">
          <ClinicalInput
            id="new-visit-site"
            v-model="newSiteId"
            label="Site"
            type="text"
            placeholder="Site code"
            density="compact"
            :show-query-flag="false"
          />
          <ClinicalInput
            id="new-visit-type"
            v-model="newVisitType"
            as="select"
            label="Type"
            density="compact"
            :show-query-flag="false"
          >
            <option value="SIV">Site Initiation (SIV)</option>
            <option value="IMV">Interim Monitoring (IMV)</option>
            <option value="COV">Close-Out (COV)</option>
          </ClinicalInput>
          <ClinicalInput
            id="new-visit-cra"
            v-model="newCraId"
            label="Monitor ID"
            type="text"
            placeholder="cra_monitor"
            density="compact"
            :show-query-flag="false"
          />
          <ClinicalInput
            id="new-visit-date"
            v-model="newScheduledDate"
            label="Scheduled date"
            type="date"
            density="compact"
            :show-query-flag="false"
          />
          <ClinicalInput
            id="new-visit-reason"
            v-model="newReason"
            label="Reason for change"
            type="text"
            placeholder="Scheduling justification"
            density="compact"
            :show-query-flag="false"
          />
          <button
            id="btn-schedule-visit"
            type="submit"
            class="btn btn-primary"
            :disabled="
              !studyInput.trim() ||
              !newSiteId.trim() ||
              !newCraId.trim() ||
              !newScheduledDate ||
              !newReason.trim() ||
              saving
            "
          >
            {{ saving ? "Scheduling..." : "Schedule visit" }}
          </button>
        </div>
      </form>
    </template>
    <ClinicalSignatureModal
      v-if="
        liveMonitoring.pendingAtlasReport.value &&
        liveMonitoring.atlasReportAttestation.value
      "
      :is-open="Boolean(liveMonitoring.pendingAtlasReport.value)"
      :attestation="liveMonitoring.atlasReportAttestation.value!"
      :username="liveMonitoring.signerUsername.value"
      :submitting="saving"
      :error="liveMonitoring.atlasReportModalError.value"
      :teleport="false"
      @cancel="liveMonitoring.cancelLiveReport()"
      @submit="liveMonitoring.submitAtlasReportSignature"
    />
    <SignatureCaptureModal
      v-if="letterAttestation"
      is-open
      :attestation="letterAttestation"
      action-url="/api/v1/ctms/letters/compile"
      semantic-action="ctms.letter.compile"
      fallback-focus="#ctms-monitoring-title"
      :on-sign="compileLetter"
      @cancel="letterAttestation = null"
    />
  </section>
</template>

<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import {
  ClinicalDataTable,
  ClinicalInput,
  type Part11AttestationContext,
} from "ui/components";
import { handoffFocus, useInlineFocusHandoff } from "ui/composables";
import {
  ctmsApi,
  type GeneratedVisitLetter,
  type MonitoringFindingCreate,
  type MonitoringVisit,
  type VisitLetterCompilationResult,
} from "../../api/ctmsApi";
import {
  MONITORING_LETTER_COMPILE_ROLE_REASON,
  MONITORING_VISIT_SIGNOFF_ROLE_REASON,
  canCompleteMonitoringVisits,
  canScheduleMonitoringVisits,
  canSignOffMonitoringVisits,
} from "../../canvas/authority";
import {
  formatIsoDateShort,
  scopedWorkspaceSectionProps,
  useScopedWorkspaceSection,
} from "../../composables/useScopedWorkspaceSection";
import {
  formatClinicalEnum,
  formatClinicalStatus,
} from "../../utils/clinicalLabels";
import { useLiveMonitoringController } from "../../composables/atlas/useLiveMonitoringController";
import {
  buildWorkspaceAttestation,
  formatShortRevisionLabel,
} from "../../features/signatures/attestation";
import {
  LazyClinicalSignatureModal as ClinicalSignatureModal,
  LazySignatureCaptureModal as SignatureCaptureModal,
} from "../../composables/atlas/lazyLoaders";
import {
  buildVisitReportHandoffTargets,
  downloadBlobFile,
  formatCompiledLetterDetail,
  MONITORING_VISIT_COLUMNS as visitColumns,
  type StructuredFindingDraft,
} from "../../composables/atlas/liveAtlasMappers";
import SupportDetails from "../canvas/SupportDetails.vue";
import CtmsSectionScopeBar from "./CtmsSectionScopeBar.vue";
import "./ctmsWorkspaceSection.css";

/** The meaning shown to the signer and printed on the finalized letter. */
const LETTER_SIGNING_PURPOSE = "Monitoring Visit Report Issuance";

type MonitoringVisitRow = MonitoringVisit & {
  findings?: Array<{
    text: string;
    severity: string;
    resolution_status?: string | null;
  }> | null;
};

const props = defineProps(scopedWorkspaceSectionProps);
const workspace = useScopedWorkspaceSection(props, {
  onStudyPropChange: () => void loadVisits(),
  fallbackErrorTitle: "Monitoring visits could not be loaded",
  fallbackErrorMessage: "Monitoring visits could not be loaded.",
});
const {
  authStore,
  toasts,
  isStudyLocked,
  syncActiveScope,
  recordLoadFailure,
  assignedStudies,
  assignedSites,
  studyInput,
  siteInput,
  newSiteId,
  loading,
  loaded,
  saving,
  loadError,
  scopeGuidance,
} = workspace;

const canSchedule = computed(() => canScheduleMonitoringVisits(authStore));
const canComplete = computed(() => canCompleteMonitoringVisits(authStore));
const canSignOff = computed(() => canSignOffMonitoringVisits(authStore));

const visits = ref<MonitoringVisitRow[]>([]);
const tenantId = computed(() =>
  typeof authStore.identity?.tenantId === "string"
    ? authStore.identity.tenantId.trim()
    : ""
);
const liveMonitoring = useLiveMonitoringController({
  studyInput,
  siteInput,
  tenantId,
  saving,
  onReportFiled: async (completed) => {
    activeCompleteVisit.value = null;
    completeReason.value = "";
    structuredFindings.value = [];
    await loadVisits();
    saving.value = false;
    void completeHandoff.handoff(
      buildVisitReportHandoffTargets(completed.visitId)
    );
  },
});
const newVisitType = ref("IMV");
const newCraId = ref(authStore.userId || "cra_monitor");
const newScheduledDate = ref("");
const newReason = ref("");

const activeCompleteVisit = ref<MonitoringVisitRow | null>(null);
const completeActualDate = ref("");
const completeFindingDesc = ref("");
const structuredFindings = ref<StructuredFindingDraft[]>([]);
const completeReason = ref("");

const activeCompileVisit = ref<MonitoringVisitRow | null>(null);
const compileTemplateName = ref("follow_up_letter");
const compileFinalize = ref(true);
/** Set while the shared password and one-time-code dialog is open to finalize a letter. */
const letterAttestation = ref<Part11AttestationContext | null>(null);
const compileReason = ref("");
const compiledLetters = ref<VisitLetterCompilationResult[]>([]);

const activeSignOffVisit = ref<MonitoringVisitRow | null>(null);
const signOffReason = ref("");

const selectedLettersVisit = ref<MonitoringVisitRow | null>(null);
const letters = ref<GeneratedVisitLetter[]>([]);

const completeHandoff = useInlineFocusHandoff({
  openTarget: "#complete-visit-date",
  closeFallback: "#ctms-monitoring-title",
  scrollIfOffscreen: true,
});
const compileHandoff = useInlineFocusHandoff({
  openTarget: "#compile-letter-template",
  closeFallback: "#ctms-monitoring-title",
  scrollIfOffscreen: true,
});
const signOffHandoff = useInlineFocusHandoff({
  openTarget: "#signoff-visit-reason",
  closeFallback: "#ctms-monitoring-title",
  scrollIfOffscreen: true,
});
const lettersHandoff = useInlineFocusHandoff({
  openTarget: "#btn-close-monitoring-letters",
  closeFallback: "#ctms-monitoring-title",
  scrollIfOffscreen: true,
});

async function loadVisits() {
  const study = studyInput.value.trim();
  const site = siteInput.value.trim();
  if (!study) return;

  syncActiveScope(study, site);
  if (site) newSiteId.value = site;

  loading.value = true;
  loadError.value = "";
  scopeGuidance.value = "";

  try {
    if (liveMonitoring.isLiveAtlasMonitoringScope.value) {
      const liveResult = await liveMonitoring.loadLiveVisits(study, site);
      if (liveResult.guidance) {
        visits.value = [];
        loaded.value = false;
        scopeGuidance.value = liveResult.guidance;
        return;
      }
      visits.value = liveResult.visits as MonitoringVisitRow[];
      loaded.value = true;
      return;
    }
    visits.value = await ctmsApi.listMonitoringVisits({
      studyId: study,
      siteId: site || undefined,
    });
    loaded.value = true;
  } catch (err) {
    visits.value = [];
    recordLoadFailure(err, study, site);
  } finally {
    loading.value = false;
  }
}

async function scheduleVisit() {
  const study = studyInput.value.trim();
  const site = newSiteId.value.trim();
  const reason = newReason.value.trim();
  if (
    !study ||
    !site ||
    !newCraId.value.trim() ||
    !newScheduledDate.value ||
    !reason
  ) {
    return;
  }
  saving.value = true;
  try {
    let displaySite = site;
    if (liveMonitoring.isLiveAtlasMonitoringScope.value) {
      const scheduled = await liveMonitoring.scheduleLiveVisit({
        study,
        site,
        visitType: newVisitType.value,
        monitorActorId: newCraId.value.trim(),
        scheduledDateUtc: `${newScheduledDate.value}T09:00:00Z`,
        reasonForChange: reason,
      });
      displaySite = scheduled.siteDisplayCode;
    } else {
      await ctmsApi.scheduleMonitoringVisit(
        {
          study_id: study,
          site_id: site,
          cra_id: newCraId.value.trim(),
          visit_type: newVisitType.value,
          scheduled_date: `${newScheduledDate.value}T09:00:00Z`,
          reason_for_change: reason,
        },
        reason
      );
    }
    newReason.value = "";
    toasts.push({
      tone: "success",
      title: "Monitoring visit scheduled",
      message: `${newVisitType.value} scheduled for ${displaySite}.`,
    });
    await loadVisits();
  } catch (err) {
    toasts.apiError("Visit could not be scheduled", err);
  } finally {
    saving.value = false;
  }
}

function prepareComplete(visit: MonitoringVisit) {
  completeHandoff.rememberTrigger(
    `[data-testid="btn-complete-visit-${visit.id}"]`
  );
  activeCompileVisit.value = null;
  activeSignOffVisit.value = null;
  activeCompleteVisit.value = visit;
  completeActualDate.value = new Date().toISOString().slice(0, 10);
  completeFindingDesc.value = "";
  structuredFindings.value = [];
  completeReason.value = "";
  void completeHandoff.handoff("#complete-visit-date", {
    scrollIfOffscreen: true,
  });
}

function cancelComplete() {
  const visitId = activeCompleteVisit.value?.id;
  activeCompleteVisit.value = null;
  completeReason.value = "";
  void completeHandoff.restoreTrigger([
    visitId ? `[data-testid="btn-complete-visit-${visitId}"]` : null,
    "#ctms-monitoring-title",
  ]);
}

function addStructuredFinding() {
  structuredFindings.value.push({
    text: "",
    severity: "MINOR",
    resolution_status: "OPEN",
  });
}

function removeStructuredFinding(index: number) {
  structuredFindings.value.splice(index, 1);
  const remaining = structuredFindings.value.length;
  void handoffFocus(
    remaining > 0
      ? [
          `#finding-text-${Math.min(index, remaining - 1)}`,
          "#btn-add-visit-finding",
        ]
      : ["#btn-add-visit-finding", "#complete-visit-date"]
  );
}

async function confirmComplete() {
  const visit = activeCompleteVisit.value;
  const reason = completeReason.value.trim();
  if (!visit || !completeActualDate.value || !reason || !canComplete.value) {
    return;
  }

  const findings: MonitoringFindingCreate[] = [];
  if (completeFindingDesc.value.trim()) {
    findings.push({
      text: completeFindingDesc.value.trim(),
      severity: "MINOR",
      resolution_status: "OPEN",
    });
  }
  for (const item of structuredFindings.value) {
    if (item.text.trim()) {
      findings.push({
        text: item.text.trim(),
        severity: item.severity,
        resolution_status: item.resolution_status,
      });
    }
  }

  if (liveMonitoring.isLiveAtlasMonitoringScope.value) {
    liveMonitoring.queueLiveReport({
      visitId: visit.id,
      visitType: visit.visit_type,
      siteDisplayCode: visit.site_id,
      findings,
      reasonForChange: reason,
    });
    return;
  }

  saving.value = true;
  try {
    await ctmsApi.completeMonitoringVisit(
      visit.id,
      {
        actual_date: `${completeActualDate.value}T17:00:00Z`,
        findings,
        reason_for_change: reason,
      },
      reason
    );
    activeCompleteVisit.value = null;
    completeReason.value = "";
    structuredFindings.value = [];
    toasts.push({
      tone: "success",
      title: "Monitoring visit completed",
      message: `${visit.visit_type} completed for ${visit.site_id}.`,
    });
    await loadVisits();
    saving.value = false;
    void completeHandoff.handoff(buildVisitReportHandoffTargets(visit.id));
  } catch (err) {
    toasts.apiError("Visit could not be completed", err);
  } finally {
    saving.value = false;
  }
}

function prepareCompileLetter(visit: MonitoringVisit) {
  compileHandoff.rememberTrigger(
    `[data-testid="btn-compile-letter-${visit.id}"]`
  );
  activeCompleteVisit.value = null;
  activeSignOffVisit.value = null;
  activeCompileVisit.value = visit;
  compileTemplateName.value =
    visit.status === "SCHEDULED" ? "confirmation_letter" : "follow_up_letter";
  compileFinalize.value = true;
  compileReason.value = "";
  void compileHandoff.handoff("#compile-letter-template", {
    scrollIfOffscreen: true,
  });
}

function cancelCompileLetter() {
  const visitId = activeCompileVisit.value?.id;
  activeCompileVisit.value = null;
  void compileHandoff.restoreTrigger([
    visitId ? `[data-testid="btn-compile-letter-${visitId}"]` : null,
    "#ctms-monitoring-title",
  ]);
}

function resolveSignerUsername(visit: MonitoringVisit): string {
  return (
    authStore.identity?.username ||
    authStore.user?.username ||
    authStore.userId ||
    visit.cra_id
  );
}

async function confirmCompileLetter() {
  const visit = activeCompileVisit.value;
  if (!visit || !compileReason.value.trim() || !canSchedule.value) return;
  if (compileFinalize.value) {
    letterAttestation.value = buildWorkspaceAttestation({
      authStore,
      username: resolveSignerUsername(visit),
      recordTitle: `${formatClinicalEnum(compileTemplateName.value)} · ${visit.visit_type} visit`,
      recordType: "Monitoring visit letter",
      recordVersion: formatShortRevisionLabel(visit.version_index),
      recordScope: visit.site_id,
      reasons: [LETTER_SIGNING_PURPOSE],
    });
    return;
  }
  saving.value = true;
  try {
    await compileLetter();
  } catch (err) {
    toasts.apiError("Visit letter could not be compiled", err);
  } finally {
    saving.value = false;
  }
}

/** Compiles the letter, finalized when a signature token is given. Failures are thrown to the caller. */
async function compileLetter(sigToken?: string) {
  const visit = activeCompileVisit.value;
  const reason = compileReason.value.trim();
  if (!visit || !reason || !canSchedule.value) return false;
  const signerUsername = resolveSignerUsername(visit);

  const compiled = await ctmsApi.compileVisitLetter(
    compileTemplateName.value,
    {
      craId: visit.cra_id || signerUsername,
      createdAt: new Date().toISOString(),
      studyId: visit.study_id || studyInput.value.trim(),
      siteId: visit.site_id,
      visitType: visit.visit_type,
      scheduledDate: visit.scheduled_date,
      actualDate: visit.actual_date ?? null,
      findings: (visit.findings ?? []).map((f) => ({
        text: f.text,
        severity: f.severity,
        resolutionStatus: f.resolution_status || "OPEN",
      })),
      visitId: visit.id,
      finalize: Boolean(sigToken),
      signerName: sigToken ? signerUsername : null,
      signingPurpose: sigToken ? LETTER_SIGNING_PURPOSE : null,
      investigatorEmail: null,
      reasonForChange: reason,
    },
    {
      changeReason: reason,
      sigToken,
    }
  );

  compiledLetters.value = [
    compiled,
    ...compiledLetters.value.filter((c) => c.letterId !== compiled.letterId),
  ];
  letterAttestation.value = null;
  activeCompileVisit.value = null;
  compileReason.value = "";
  toasts.push({
    tone: "success",
    title: "Visit letter compiled",
    message: `${compiled.letterId} (${compiled.status}) compiled.`,
  });
  saving.value = false;
  void compileHandoff.handoff([
    `[data-testid="btn-download-letter-${compiled.letterId}"]`,
    "#ctms-compiled-letters-container button:not([disabled])",
    `[data-testid="btn-compile-letter-${visit.id}"]`,
    `[id="btn-visit-letters-${visit.id}"]`,
    "#ctms-monitoring-title",
  ]);
}

async function downloadCompiledLetter(letter: VisitLetterCompilationResult) {
  try {
    const blob = await ctmsApi.downloadVisitLetterPdf(letter.letterId);
    downloadBlobFile(`${letter.letterType}_${letter.letterId}.pdf`, blob);
  } catch (err) {
    toasts.apiError("Visit letter PDF could not be downloaded", err);
  }
}

function prepareSignOff(visit: MonitoringVisit) {
  signOffHandoff.rememberTrigger(
    `[data-testid="btn-signoff-visit-${visit.id}"]`
  );
  activeCompleteVisit.value = null;
  activeCompileVisit.value = null;
  activeSignOffVisit.value = visit;
  signOffReason.value = "";
  void signOffHandoff.handoff("#signoff-visit-reason", {
    scrollIfOffscreen: true,
  });
}

function cancelSignOff() {
  const visitId = activeSignOffVisit.value?.id;
  activeSignOffVisit.value = null;
  signOffReason.value = "";
  void signOffHandoff.restoreTrigger([
    visitId ? `[data-testid="btn-signoff-visit-${visitId}"]` : null,
    "#ctms-monitoring-title",
  ]);
}

async function confirmSignOff() {
  const visit = activeSignOffVisit.value;
  const reason = signOffReason.value.trim();
  if (!visit || !reason || !canSignOff.value) return;

  saving.value = true;
  try {
    await ctmsApi.signOffMonitoringVisit(visit.id, reason);
    activeSignOffVisit.value = null;
    signOffReason.value = "";
    toasts.push({
      tone: "success",
      title: "Supervisory sign-off recorded",
      message: `${visit.visit_type} visit for ${visit.site_id} signed off.`,
    });
    await loadVisits();
    saving.value = false;
    void signOffHandoff.handoff([
      `[data-testid="btn-compile-letter-${visit.id}"]`,
      `[id="btn-visit-letters-${visit.id}"]`,
      "#ctms-monitoring-title",
    ]);
  } catch (err) {
    toasts.apiError("Supervisory sign-off failed", err);
  } finally {
    saving.value = false;
  }
}

async function viewLetters(visit: MonitoringVisit) {
  lettersHandoff.rememberTrigger(`[id="btn-visit-letters-${visit.id}"]`);
  selectedLettersVisit.value = visit;
  letters.value = [];
  void lettersHandoff.handoff("#btn-close-monitoring-letters", {
    scrollIfOffscreen: true,
  });
  try {
    letters.value = await ctmsApi.listMonitoringVisitLetters(visit.id);
  } catch (err) {
    toasts.apiError("Monitoring visit letters could not be loaded", err);
  }
}

function closeLettersPanel() {
  const visitId = selectedLettersVisit.value?.id;
  selectedLettersVisit.value = null;
  void lettersHandoff.restoreTrigger([
    visitId ? `[id="btn-visit-letters-${visitId}"]` : null,
    "#ctms-monitoring-title",
  ]);
}

onMounted(() => {
  if (studyInput.value.trim()) {
    void loadVisits();
  }
});
</script>

<style scoped src="./ctmsMonitoringSection.css"></style>
