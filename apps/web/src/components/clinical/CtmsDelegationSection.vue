<template>
  <section
    id="ctms-delegation-section"
    class="card ctms-section"
    aria-labelledby="ctms-delegation-title"
  >
    <div class="section-header-row">
      <div>
        <h3 id="ctms-delegation-title" class="card-title" tabindex="-1">
          Delegation log
        </h3>
        <p class="section-subtitle">
          Site staff duty delegations, Principal Investigator Part 11 sign-off,
          revocations, and compliant PDF export.
        </p>
      </div>
      <button
        v-if="loaded"
        id="btn-export-doa-pdf"
        type="button"
        class="btn btn-secondary"
        :disabled="!siteInput.trim() || exporting"
        @click="prepareExportPdf"
      >
        {{ exporting ? "Exporting..." : "Export PDF" }}
      </button>
    </div>

    <CtmsSectionScopeBar
      v-model:site="siteInput"
      prefix="delegation"
      form-id="delegation-scope-form"
      aria-label="Delegation log scope"
      :show-study-input="false"
      :assigned-sites="assignedSites"
      submit-id="btn-load-doa"
      :submit-label="loading ? 'Loading...' : 'Load delegation log'"
      :submit-disabled="!siteInput.trim() || loading"
      :scope-guidance="scopeGuidance"
      :load-error="loadError"
      :idle-message="
        !loaded && !loading
          ? 'Enter a site code within your assigned scope to view its Delegation of Authority log.'
          : ''
      "
      @submit="loadDoaLog"
    />

    <template v-if="loaded && doaLog">
      <p v-if="doaLog.pi_name" class="pi-banner">
        Principal Investigator: <strong>{{ doaLog.pi_name }}</strong>
      </p>

      <p v-if="!doaLog.delegated_staff.length" class="muted-status">
        No delegated staff entries recorded for site {{ doaLog.site_id }}.
      </p>
      <ClinicalDataTable
        v-else
        hide-header
        plain
        labelled-by="ctms-delegation-title"
        wrapper-class="table-wrap"
        table-id="doa-staff-table"
        table-class="data-table"
        :columns="doaColumns"
        :data="doaLog.delegated_staff"
        row-key="record_id"
      >
        <template #cell-staff_user_id="{ row: rec }">
          <strong>{{ rec.staff_user_id }}</strong>
        </template>
        <template #cell-task_codes="{ row: rec }">
          {{
            rec.task_codes
              .map((code: string) => formatClinicalEnum(code))
              .join(", ")
          }}
        </template>
        <template #cell-start_date="{ row: rec }">
          {{ rec.start_date }}
        </template>
        <template #cell-status="{ row: rec }">
          <span
            class="status-pill"
            :class="`doa-${delegationStatus(rec).toLowerCase()}`"
          >
            {{ formatClinicalStatus(delegationStatus(rec)) }}
          </span>
        </template>
        <template #cell-actions="{ row: rec }">
          <div class="action-cell">
            <button
              v-if="
                canSignOff && delegationStatus(rec) === 'PENDING_PI_SIGNATURE'
              "
              :id="`btn-doa-signoff-${rec.record_id}`"
              type="button"
              class="btn btn-primary btn-sm"
              @click="prepareSignOff(rec)"
            >
              PI sign-off<span class="sr-only">
                for {{ rec.staff_user_id }}</span
              >
            </button>
            <button
              v-if="canManage && delegationStatus(rec) !== 'REVOKED'"
              :id="`btn-doa-revoke-${rec.record_id}`"
              type="button"
              class="btn btn-secondary btn-sm"
              @click="prepareRevoke(rec)"
            >
              Revoke<span class="sr-only">
                delegation for
                {{ rec.staff_user_id }}</span
              >
            </button>
          </div>
        </template>
      </ClinicalDataTable>

      <p
        v-if="
          !canSignOff &&
          doaLog.delegated_staff.some(
            (r) => delegationStatus(r) === 'PENDING_PI_SIGNATURE'
          )
        "
        id="doa-pi-separation-note"
        class="readonly-note"
      >
        Separation of duties: Principal Investigator signature is required to
        activate pending delegations.
      </p>

      <div v-if="showExportPrompt" id="doa-export-card" class="mutation-card">
        <h4>21 CFR Part 11 signed DoA PDF export ({{ siteInput.trim() }})</h4>
        <div class="form-row">
          <ClinicalInput
            id="doa-export-credential"
            v-model="exportCredential"
            label="Step-up credential"
            type="password"
            autocomplete="current-password"
            placeholder="Re-enter account credential"
            density="compact"
            :show-query-flag="false"
          />
          <button
            id="btn-confirm-doa-export"
            type="button"
            class="btn btn-primary"
            :disabled="!siteInput.trim() || !exportCredential || exporting"
            @click="confirmExportPdf"
          >
            {{ exporting ? "Exporting..." : "Sign & export PDF" }}
          </button>
          <button
            id="btn-cancel-doa-export"
            type="button"
            class="btn btn-secondary"
            :disabled="exporting"
            @click="cancelExportPdf"
          >
            Cancel
          </button>
        </div>
      </div>

      <div v-if="activeSignOffRecord && canSignOff" class="mutation-card">
        <h4>
          Principal Investigator sign-off for
          {{ activeSignOffRecord.staff_user_id }}
        </h4>
        <div class="form-row">
          <ClinicalInput
            id="doa-signoff-reason"
            v-model="signOffReason"
            label="Part 11 attestation"
            type="text"
            placeholder="I attest this staff member is qualified for the delegated tasks"
            density="compact"
            :show-query-flag="false"
          />
          <ClinicalInput
            id="doa-signoff-credential"
            v-model="signOffCredential"
            label="Step-up credential"
            type="password"
            autocomplete="current-password"
            placeholder="Re-enter account credential"
            density="compact"
            :show-query-flag="false"
          />
          <button
            id="btn-confirm-doa-signoff"
            type="button"
            class="btn btn-primary"
            :disabled="!signOffReason.trim() || !signOffCredential || saving"
            @click="confirmSignOff"
          >
            {{ saving ? "Signing..." : "Sign delegation" }}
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

      <div v-if="activeRevokeRecord && canManage" class="mutation-card">
        <h4>
          Revoke delegation for
          {{ activeRevokeRecord.staff_user_id }}
        </h4>
        <div class="form-row">
          <ClinicalInput
            id="doa-revoke-reason"
            v-model="revokeReason"
            label="Revocation justification"
            type="text"
            placeholder="Reason for revoking delegated tasks"
            density="compact"
            :show-query-flag="false"
          />
          <button
            id="btn-confirm-doa-revoke"
            type="button"
            class="btn btn-primary"
            :disabled="!revokeReason.trim() || saving"
            @click="confirmRevoke"
          >
            {{ saving ? "Revoking..." : "Confirm revocation" }}
          </button>
          <button type="button" class="btn btn-secondary" @click="cancelRevoke">
            Cancel
          </button>
        </div>
      </div>

      <form
        v-if="canManage"
        id="delegate-task-form"
        class="mutation-card"
        @submit.prevent="submitDelegation"
      >
        <h4>Delegate trial tasks</h4>
        <div class="form-row">
          <ClinicalInput
            id="del-staff-user"
            v-model="newStaffUserId"
            label="Staff user ID"
            type="text"
            placeholder="crc_staff_01"
            density="compact"
            :show-query-flag="false"
          />
          <ClinicalInput
            id="del-task-select"
            v-model="newTaskCode"
            as="select"
            label="Primary duty"
            density="compact"
            :show-query-flag="false"
          >
            <option value="SUBJECT_INFORMED_CONSENT">
              Subject Informed Consent
            </option>
            <option value="CRF_DATA_ENTRY">Case Report Form Entry</option>
            <option value="SUBJECT_SCREENING">Participant Screening</option>
            <option value="SAE_REPORTING">Safety Event Reporting</option>
            <option value="IP_DISPENSING">Investigational Supply</option>
          </ClinicalInput>
          <ClinicalInput
            id="del-start-date"
            v-model="newStartDate"
            label="Start date"
            type="date"
            density="compact"
            :show-query-flag="false"
          />
          <ClinicalInput
            id="del-change-reason"
            v-model="newReason"
            label="Reason for change"
            type="text"
            placeholder="Justification for delegating duty"
            density="compact"
            :show-query-flag="false"
          />
          <button
            id="btn-delegate-task"
            type="submit"
            class="btn btn-primary"
            :disabled="
              !siteInput.trim() ||
              !newStaffUserId.trim() ||
              !newStartDate ||
              !newReason.trim() ||
              saving
            "
          >
            {{ saving ? "Submitting..." : "Delegate duty" }}
          </button>
        </div>
      </form>
    </template>
    <ClinicalSignatureModal
      v-if="
        Boolean(liveDoa.pendingAtlasDoaAction.value) &&
        Boolean(liveDoa.atlasDoaAttestation.value)
      "
      :is-open="Boolean(liveDoa.pendingAtlasDoaAction.value)"
      :attestation="liveDoa.atlasDoaAttestation.value!"
      :username="resolveSignerUsername()"
      :submitting="saving"
      :error="liveDoa.atlasDoaModalError.value"
      :teleport="false"
      @cancel="liveDoa.pendingAtlasDoaAction.value = null"
      @submit="liveDoa.submitAtlasDoaSignature"
    />
  </section>
</template>

<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { ClinicalDataTable, ClinicalInput } from "ui/components";
import { useInlineFocusHandoff } from "ui/composables";
import { ctmsApi, type DelegationRecord, type DoaLog } from "../../api/ctmsApi";
import { requestStepUpSignature } from "../../api/signatureVerification";
import { canManageDoa, canSignOffDoa } from "../../canvas/authority";
import {
  CTMS_DOA_EXPORT_PDF_SEMANTIC_ACTION,
  CTMS_DOA_SIGN_OFF_ACTION,
  CTMS_DOA_SIGN_OFF_SEMANTIC_ACTION,
  ctmsDoaExportPdfAction,
} from "../../utils/signatureBinding";
import {
  scopedWorkspaceSectionProps,
  useScopedWorkspaceSection,
} from "../../composables/useScopedWorkspaceSection";
import {
  DOA_TABLE_COLUMNS as doaColumns,
  downloadDoaPdfBlob,
  resolveDelegationStatus as delegationStatus,
  useLiveDelegationController,
} from "../../composables/atlas/useLiveDelegationController";
import {
  formatClinicalEnum,
  formatClinicalStatus,
} from "../../utils/clinicalLabels";
import { LazyClinicalSignatureModal as ClinicalSignatureModal } from "../../composables/atlas/lazyLoaders";
import CtmsSectionScopeBar from "./CtmsSectionScopeBar.vue";
import "./ctmsWorkspaceSection.css";
const props = defineProps(scopedWorkspaceSectionProps);

const {
  authStore,
  clinicalStore,
  toasts,
  assignedSites,
  siteInput,
  loading,
  loaded,
  saving,
  loadError,
  scopeGuidance,
  syncActiveScope,
  recordLoadFailure,
} = useScopedWorkspaceSection(props, {
  onSitePropChange: (val) => {
    if (val) void loadDoaLog();
  },
  fallbackErrorTitle: "Delegation log could not be loaded",
  fallbackErrorMessage: "Delegation log could not be loaded.",
});

const canManage = computed(() => canManageDoa(authStore));
const canSignOff = computed(() => canSignOffDoa(authStore));
const exporting = ref(false);
const showExportPrompt = ref(false);
const exportCredential = ref("");
const exportHandoff = useInlineFocusHandoff({
  openTarget: "#doa-export-credential",
  closeFallback: "#btn-export-doa-pdf",
  scrollIfOffscreen: true,
});
const doaLog = ref<DoaLog | null>(null);

const newStaffUserId = ref("");
const newTaskCode = ref("CRF_DATA_ENTRY");
const newStartDate = ref("");
const newReason = ref("");

const activeSignOffRecord = ref<DelegationRecord | null>(null);
const signOffReason = ref("");
const signOffCredential = ref("");
const signOffHandoff = useInlineFocusHandoff({
  openTarget: "#doa-signoff-reason",
  closeFallback: "#ctms-delegation-title",
  scrollIfOffscreen: true,
});

const activeRevokeRecord = ref<DelegationRecord | null>(null);
const revokeReason = ref("");
const revokeHandoff = useInlineFocusHandoff({
  openTarget: "#doa-revoke-reason",
  closeFallback: "#ctms-delegation-title",
  scrollIfOffscreen: true,
});
const liveDoa = useLiveDelegationController({
  studyKey: computed(() =>
    (props.studyCode || clinicalStore.activeStudyId || "").trim()
  ),
  siteInput,
  saving,
  onGrantReset: () => {
    newStaffUserId.value = "";
    newReason.value = "";
  },
  onRevokeReset: () => {
    activeRevokeRecord.value = null;
    revokeReason.value = "";
  },
  onReload: loadDoaLog,
});

async function loadDoaLog() {
  const site = siteInput.value.trim();
  if (!site) return;

  syncActiveScope(undefined, site);
  loading.value = true;
  loadError.value = "";
  scopeGuidance.value = "";

  try {
    if (liveDoa.isLiveAtlasDoaScope.value) {
      doaLog.value = {
        site_id: site,
        pi_name: resolveSignerUsername(),
        delegated_staff: await liveDoa.loadLiveDelegations(site),
        audit_history: [],
      };
      loaded.value = true;
      return;
    }
    doaLog.value = await ctmsApi.getSiteDoaLog(site);
    loaded.value = true;
  } catch (err) {
    doaLog.value = null;
    recordLoadFailure(
      err,
      props.studyCode || clinicalStore.activeStudyId || undefined,
      site
    );
  } finally {
    loading.value = false;
  }
}

async function submitDelegation() {
  const site = siteInput.value.trim();
  const staff = newStaffUserId.value.trim();
  const reason = newReason.value.trim();
  if (!site || !staff || !newStartDate.value || !reason || !canManage.value)
    return;
  if (liveDoa.isLiveAtlasDoaScope.value) {
    liveDoa.queueAction("grant", staff, newTaskCode.value, reason);
    return;
  }
  saving.value = true;
  try {
    await ctmsApi.delegateSiteTasks(
      {
        site_id: site,
        staff_user_id: staff,
        task_codes: [newTaskCode.value],
        start_date: newStartDate.value,
        reason_for_change: reason,
      },
      reason
    );
    newStaffUserId.value = "";
    newReason.value = "";
    toasts.push({
      tone: "success",
      title: "Task delegated",
      message: `Delegation created for ${staff} pending PI signature.`,
    });
    await loadDoaLog();
  } catch (err) {
    toasts.apiError("Delegation could not be created", err);
  } finally {
    saving.value = false;
  }
}

function resolveSignerUsername(): string {
  return (
    authStore.identity?.username ||
    authStore.user?.username ||
    authStore.userId ||
    "principal_investigator"
  );
}

function prepareSignOff(rec: DelegationRecord) {
  signOffHandoff.rememberTrigger(`[id="btn-doa-signoff-${rec.record_id}"]`);
  activeRevokeRecord.value = null;
  showExportPrompt.value = false;
  activeSignOffRecord.value = rec;
  signOffReason.value = "";
  signOffCredential.value = "";
  void signOffHandoff.handoff("#doa-signoff-reason", {
    scrollIfOffscreen: true,
  });
}

function cancelSignOff() {
  const recordId = activeSignOffRecord.value?.record_id;
  activeSignOffRecord.value = null;
  signOffReason.value = "";
  signOffCredential.value = "";
  void signOffHandoff.restoreTrigger([
    recordId ? `[id="btn-doa-signoff-${recordId}"]` : null,
    "#ctms-delegation-title",
  ]);
}

async function confirmSignOff() {
  const rec = activeSignOffRecord.value;
  const reason = signOffReason.value.trim();
  const credential = signOffCredential.value;
  signOffCredential.value = "";
  if (!rec || !reason || !credential || !canSignOff.value) return;

  saving.value = true;
  try {
    const verification = await requestStepUpSignature({
      username: resolveSignerUsername(),
      password: credential,
      totp: null,
      action: CTMS_DOA_SIGN_OFF_ACTION,
      semanticAction: CTMS_DOA_SIGN_OFF_SEMANTIC_ACTION,
    });
    await ctmsApi.signOffDelegation(
      {
        record_id: rec.record_id,
        reason_for_change: reason,
      },
      reason,
      verification.sig_token
    );
    activeSignOffRecord.value = null;
    signOffReason.value = "";
    toasts.push({
      tone: "success",
      title: "PI signature recorded",
      message: `Delegation active for ${rec.staff_user_id}.`,
    });
    await loadDoaLog();
    saving.value = false;
    void signOffHandoff.handoff([
      `[id="btn-doa-revoke-${rec.record_id}"]`,
      () =>
        document.querySelector<HTMLElement>(
          "#doa-staff-table tbody button:not([disabled]), #doa-staff-table .clinical-record-card button:not([disabled])"
        ),
      "#ctms-delegation-title",
    ]);
  } catch (err) {
    toasts.apiError("PI sign-off failed", err);
  } finally {
    saving.value = false;
  }
}

function prepareRevoke(rec: DelegationRecord) {
  revokeHandoff.rememberTrigger(`[id="btn-doa-revoke-${rec.record_id}"]`);
  activeSignOffRecord.value = null;
  activeRevokeRecord.value = rec;
  revokeReason.value = "";
  void revokeHandoff.handoff("#doa-revoke-reason", {
    scrollIfOffscreen: true,
  });
}

function cancelRevoke() {
  const recordId = activeRevokeRecord.value?.record_id;
  activeRevokeRecord.value = null;
  revokeReason.value = "";
  void revokeHandoff.restoreTrigger([
    recordId ? `[id="btn-doa-revoke-${recordId}"]` : null,
    "#ctms-delegation-title",
  ]);
}

async function confirmRevoke() {
  const rec = activeRevokeRecord.value;
  const reason = revokeReason.value.trim();
  if (!rec || !reason || !canManage.value) return;
  if (liveDoa.isLiveAtlasDoaScope.value) {
    liveDoa.queueAction(
      "revoke",
      rec.staff_user_id,
      rec.task_codes[0] || "CRF_DATA_ENTRY",
      reason
    );
    return;
  }
  saving.value = true;
  try {
    await ctmsApi.revokeSiteTasks(
      {
        record_id: rec.record_id,
        reason_for_change: reason,
      },
      reason
    );
    activeRevokeRecord.value = null;
    revokeReason.value = "";
    toasts.push({
      tone: "success",
      title: "Delegation revoked",
      message: `Delegation revoked for ${rec.staff_user_id}.`,
    });
    await loadDoaLog();
    saving.value = false;
    void revokeHandoff.handoff([
      () =>
        document.querySelector<HTMLElement>(
          "#doa-staff-table tbody button:not([disabled]), #doa-staff-table .clinical-record-card button:not([disabled])"
        ),
      "#ctms-delegation-title",
    ]);
  } catch (err) {
    toasts.apiError("Revocation failed", err);
  } finally {
    saving.value = false;
  }
}

function prepareExportPdf() {
  if (!siteInput.value.trim()) return;
  exportHandoff.rememberTrigger("#btn-export-doa-pdf");
  activeSignOffRecord.value = null;
  activeRevokeRecord.value = null;
  exportCredential.value = "";
  showExportPrompt.value = true;
  void exportHandoff.handoff("#doa-export-credential", {
    scrollIfOffscreen: true,
  });
}

function cancelExportPdf() {
  exportCredential.value = "";
  showExportPrompt.value = false;
  void exportHandoff.restoreTrigger([
    "#btn-export-doa-pdf",
    "#ctms-delegation-title",
  ]);
}

async function confirmExportPdf() {
  const site = siteInput.value.trim();
  const credential = exportCredential.value;
  exportCredential.value = "";
  if (!site || !credential) return;
  exporting.value = true;
  try {
    const verification = await requestStepUpSignature({
      username: resolveSignerUsername(),
      password: credential,
      totp: null,
      action: ctmsDoaExportPdfAction(site),
      semanticAction: CTMS_DOA_EXPORT_PDF_SEMANTIC_ACTION,
    });
    const blob = await ctmsApi.exportSiteDoaPdf(site, verification.sig_token);
    downloadDoaPdfBlob(site, blob);
    showExportPrompt.value = false;
    exporting.value = false;
    void exportHandoff.restoreTrigger([
      "#btn-export-doa-pdf",
      "#ctms-delegation-title",
    ]);
  } catch (err) {
    toasts.apiError("PDF export failed", err);
  } finally {
    exporting.value = false;
  }
}

onMounted(() => {
  if (siteInput.value.trim()) {
    void loadDoaLog();
  }
});
</script>

<style scoped src="./ctmsDelegationSection.css"></style>
