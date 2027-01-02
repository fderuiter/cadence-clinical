<template>
  <div id="section-observation" class="dashboard-section active">
    <component
      :is="routerLinkTag"
      v-if="hasRouter && effectiveReturnTo"
      id="observation-back"
      class="back"
      :to="effectiveReturnTo"
    >
      {{ effectiveReturnLabel }}
    </component>

    <div class="card">
      <template v-if="!props.embedded">
        <h1 id="observation-view-title" tabindex="-1">Observation</h1>
        <h2 class="sr-only">Observation details</h2>
      </template>
      <h2 v-else id="observation-view-title" tabindex="-1">Observation</h2>

      <p v-if="loading && !observation" role="status">Loading observation…</p>
      <div v-else-if="loadError" class="observation-error" role="alert">
        <p class="observation-error-summary">
          The observation could not be loaded.
        </p>
        <SupportDetails :detail="loadError" />
      </div>

      <template v-if="observation">
        <ObservationSummaryList
          :concept="observation.concept"
          :normalized-concept-ref="normalizedConceptRef"
          :is-group="Boolean(observation.is_group)"
          :formatted-value="formatObservationValue(observation.value)"
          :is-tabular-observation="isTabularObservation"
          :parent-group-ref="observation.parent_group_ref"
          :encounter="observation.encounter"
          :version="observation.version"
          :observed-at="observation.observed_at"
          :observed-time-zone="observationObservedTimeZone"
          :observed-offset-minutes="observationObservedOffsetMinutes"
          :latest-revision-recorded-at="latestRevision?.recorded_at"
          :latest-revision-time-zone="latestRevisionTimeZone"
          :latest-revision-offset-minutes="latestRevisionOffsetMinutes"
          :sdv-summary-badge="sdvSummaryBadge"
          :locks="observationLocks"
          :can-correct="canCorrect"
        />

        <ObservationVerificationControls
          :observation-ref="cleanObservationRef"
          :enrollment-ref="observation.enrollment_ref"
          :current-revision-number="currentRevisionNumber"
          :has-recorded-value="hasRecordedValue"
          :sdv-required="sdvRequired"
          :medical-review-required="medicalReviewRequired"
          :active-verification="activeVerification"
          :active-review="activeReview"
          :superseded-review="supersededReview"
          :has-open-query="hasOpenQuery"
          :assertions-locked="assertionsLocked"
          :can-verify="canVerify"
          :can-review="canReview"
          @changed="load"
        />

        <nav
          v-if="hasRouter && (owningFormLocation || studyQueriesLocation)"
          class="observation-context-links"
          data-testid="observation-context-links"
          aria-label="Related clinical workspaces"
        >
          <component
            :is="routerLinkTag"
            v-if="owningFormLocation"
            id="observation-open-form"
            class="observation-context-link"
            :to="owningFormLocation"
          >
            Open form{{ effectiveItemId ? ` (${effectiveItemId})` : "" }}
          </component>
          <component
            :is="routerLinkTag"
            v-if="studyQueriesLocation"
            id="observation-open-queries"
            class="observation-context-link"
            :to="studyQueriesLocation"
          >
            Open study queries
          </component>
        </nav>

        <ScopeLockControls
          :study-ref="observationStudyRef"
          :scope-ref="cleanObservationRef"
          scope-label="observation"
          :direct-locks="directObservationLocks"
          :covering-locks="ancestorObservationLocks"
          id-prefix="observation-lock"
          @changed="load"
        />

        <div
          v-if="activeVerification && !locked && canCorrect"
          id="observation-sdv-edit-warning"
          data-testid="observation-sdv-edit-warning"
          class="observation-sdv-warning tabular-nums"
          role="status"
        >
          This value is source data verified (revision
          {{ currentRevisionNumber }}). Saving a correction drops SDV
          verification to Needs re-verification and alerts the CRA.
        </div>

        <ObservationCorrectionForm
          v-if="!locked && canCorrect && !observation.is_group"
          :codelist-options="observation.expected_codelist_options"
          :new-value="newValue"
          :missing-reason="missingReason"
          :missing-detail="missingDetail"
          :saving="saving"
          :can-save="canSave"
          :parse-error="parseError"
          :correction-described-by="correctionDescribedBy"
          :is-tabular-observation="isTabularObservation"
          :unit="unit"
          @update:new-value="newValue = $event"
          @update:missing-reason="setMissingReason"
          @update:missing-detail="setMissingDetail"
          @submit="askReason"
        />

        <div
          v-if="outcome"
          data-testid="observation-outcome"
          :class="[
            'observation-outcome',
            'tabular-nums',
            `observation-outcome--${outcome.kind}`,
          ]"
          :role="outcome.kind === 'saved' ? 'status' : 'alert'"
        >
          <template v-if="outcome.kind === 'saved'">
            Correction saved. The value is now
            {{ formatObservationValue(outcome.state.value) }} at version
            {{ outcome.state.version }}, with your reason in the audit trail.
          </template>
          <template v-else>
            {{ outcome.message }}
          </template>
        </div>

        <ObservationQueriesAndAssertions
          :open-query-threads="openQueryThreads"
          :observation-assertions="observationAssertions"
          :current-revision-number="currentRevisionNumber"
          :has-router="hasRouter"
          :router-link-tag="routerLinkTag"
          :owning-form-location="owningFormLocation"
          :study-queries-location="studyQueriesLocation"
        />

        <ObservationGroupHierarchySection
          v-if="observation.is_group"
          :members="groupMembers"
          :loading="groupMembersLoading"
          :error="groupMembersError"
        />

        <ObservationRevisionAnchorBar
          :current-revision-number="currentRevisionNumber"
          :available-revisions="availableAnchorRevisions"
          :selected-revision="selectedAnchorRevision"
          :active-as-of-revision="activeAsOfRevision"
          :loading="historyLoading"
          :error="historyError"
          @select="selectAnchorRevision"
          @reset="resetAnchorRevision"
        />
        <ClinicalDataTable
          plain
          hide-header
          density="compact"
          :interactive-rows="false"
          :page-size="Math.max(displayedRevisions.length, 25)"
          title="Observation revisions"
          aria-label="Observation revisions"
          wrapper-class="observation-table-scroll"
          wrapper-test-id="observation-revisions-scroll"
          table-class="observation-revisions"
          table-test-id="observation-revisions"
          :columns="revisionColumns"
          :data="displayedRevisions"
          row-key="number"
        >
          <template #cell-value="{ row: revision }">
            <span class="tabular-nums">{{
              formatObservationValue(revision.value)
            }}</span>
          </template>
          <template #cell-recorded_at="{ row: revision }">
            <ClinicalTimestamp
              :value="revision.recorded_at"
              :time-zone="revision.recorded_at_time_zone"
              :source-offset-minutes="revision.recorded_at_offset_minutes"
            />
          </template>
          <template #cell-recorded_until="{ row: revision }">
            <ClinicalTimestamp
              v-if="revision.recorded_until"
              :value="revision.recorded_until"
            />
            <template v-else>Current</template>
          </template>
        </ClinicalDataTable>

        <h3>Audit trail</h3>
        <ClinicalDataTable
          plain
          hide-header
          density="compact"
          :interactive-rows="false"
          :page-size="Math.max(observationAudit.length, 25)"
          title="Observation audit trail"
          aria-label="Observation audit trail"
          wrapper-class="observation-table-scroll"
          wrapper-test-id="observation-audit-scroll"
          table-class="observation-audit"
          table-test-id="observation-audit"
          :columns="auditColumns"
          :data="observationAudit"
          row-key="sequence"
        >
          <template #cell-recorded_at="{ row: entry }">
            <ClinicalTimestamp :value="entry.recorded_at" />
          </template>
          <template #cell-action="{ row: entry }">
            {{ entry.action }} {{ entry.subject }}
          </template>
          <template #cell-version="{ row: entry }">
            {{ entry.version ?? "" }}
          </template>
        </ClinicalDataTable>
      </template>
    </div>

    <ReasonForChangeModal
      :show="reasonOpen"
      id-prefix="observation-"
      title="Reason for correction"
      :description="reasonModalDescription"
      confirm-text="Save correction"
      @confirm="onReason"
      @cancel="reasonOpen = false"
    />
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, onUnmounted, watch } from "vue";
import { ClinicalDataTable } from "ui/components";
import { ClinicalTimestamp } from "ui/clinical";
import type { RouteLocationRaw } from "vue-router";
import ScopeLockControls from "../components/canvas/ScopeLockControls.vue";
import SupportDetails from "../components/canvas/SupportDetails.vue";
import ObservationCorrectionForm from "../components/observation/ObservationCorrectionForm.vue";
import ObservationGroupHierarchySection from "../components/observation/ObservationGroupHierarchySection.vue";
import ObservationQueriesAndAssertions from "../components/observation/ObservationQueriesAndAssertions.vue";
import ObservationRevisionAnchorBar from "../components/observation/ObservationRevisionAnchorBar.vue";
import ObservationSummaryList from "../components/observation/ObservationSummaryList.vue";
import ObservationVerificationControls from "../components/observation/ObservationVerificationControls.vue";
import ReasonForChangeModal from "../components/ReasonForChangeModal.vue";
import { useObservationCorrection } from "../composables/useObservationCorrection";
import { useObservationHierarchy } from "../composables/useObservationHierarchy";
import { useObservationScopeNavigation } from "../composables/useObservationScopeNavigation";
import {
  OBSERVATION_AUDIT_COLUMNS as auditColumns,
  OBSERVATION_REVISION_COLUMNS as revisionColumns,
  useObservationTemporal,
} from "../composables/useObservationTemporal";
import { useObservationViewModel } from "../composables/useObservationViewModel";
import type { KernelObservation } from "../api/kernelApi";
import { formatObservationValue } from "../api/observationValue";
import {
  canCorrectObservations,
  canReviewSource,
  canVerifySource,
} from "../canvas/authority";
import { useAuthStore } from "../stores/auth";

const props = defineProps<{
  observationRef: string;
  studyCode?: string | null;
  studyRef?: string | null;
  embedded?: boolean;
  returnTo?: RouteLocationRaw | null;
  returnLabel?: string;
}>();

const emit = defineEmits<{
  (e: "loaded", observation: KernelObservation): void;
  (e: "dirty-change", dirty: boolean): void;
}>();

const authStore = useAuthStore();
const canCorrect = computed(() => canCorrectObservations(authStore));
const canVerify = computed(() => canVerifySource(authStore));
const canReview = computed(() => canReviewSource(authStore));

const {
  observation,
  loading,
  saving,
  loadError,
  outcome,
  locked,
  load,
  correct,
} = useObservationCorrection(() => props.observationRef);

const {
  activeReview,
  activeVerification,
  ancestorObservationLocks,
  assertionsLocked,
  canSave,
  cleanObservationRef,
  correctionDescribedBy,
  currentRevisionNumber,
  directObservationLocks,
  discardCorrection,
  hasOpenQuery,
  hasRecordedValue,
  isDirty,
  isTabularObservation,
  medicalReviewRequired,
  missingDetail,
  missingReason,
  newValue,
  normalizedConceptRef,
  observationAssertions,
  observationAudit,
  observationLocks,
  observationRevisions,
  openQueryThreads,
  parseError,
  parsed,
  reasonModalDescription,
  reasonOpen,
  sdvRequired,
  sdvSummaryBadge,
  setMissingDetail,
  setMissingReason,
  supersededReview,
  unit,
} = useObservationViewModel({
  observation,
  locked,
  canCorrect,
  observationRef: () => props.observationRef,
  embedded: () => props.embedded,
  onDirtyChange: (dirty) => emit("dirty-change", dirty),
});

const {
  observationObservedTimeZone,
  observationObservedOffsetMinutes,
  latestRevision,
  latestRevisionTimeZone,
  latestRevisionOffsetMinutes,
} = useObservationTemporal(observation, observationRevisions);

const {
  routerLinkTag,
  hasRouter,
  effectiveReturnTo,
  effectiveReturnLabel,
  observationStudyRef,
  effectiveItemId,
  owningFormLocation,
  studyQueriesLocation,
} = useObservationScopeNavigation({
  props,
  observation,
  isDirty,
  onLoaded: (obs) => emit("loaded", obs),
});

const {
  selectedAnchorRevision,
  availableAnchorRevisions,
  activeAsOfRevision,
  displayedRevisions,
  historyLoading,
  historyError,
  selectAnchorRevision,
  resetAnchorRevision,
  groupMembers,
  groupMembersLoading,
  groupMembersError,
} = useObservationHierarchy({
  observation,
  observationRevisions,
  cleanObservationRef,
});

defineExpose({ dirty: isDirty, discardCorrection });

function askReason() {
  if (canSave.value && !saving.value) reasonOpen.value = true;
}

async function onReason(reason: string) {
  reasonOpen.value = false;
  if (parsed.value?.ok !== true) return;
  await correct(parsed.value.value, reason);
  if (outcome.value?.kind === "saved") discardCorrection();
}

function handleDemoReset() {
  discardCorrection();
  outcome.value = null;
  void load();
}

onMounted(() => {
  if (typeof window !== "undefined") {
    window.addEventListener("cadence:demo-reset", handleDemoReset);
  }
  void load();
});

onUnmounted(() => {
  if (typeof window !== "undefined") {
    window.removeEventListener("cadence:demo-reset", handleDemoReset);
  }
});

watch(
  () => props.observationRef,
  () => {
    discardCorrection();
    resetAnchorRevision();
    void load();
  }
);
</script>

<style scoped src="../components/observation/observationView.css"></style>
<style scoped>
[data-testid="observation-concept"],
[data-testid="observation-value"],
.observation-timestamp,
#observation-new-value {
  font-family: var(--semantic-font-mono);
}

[data-testid="observation-value"],
#observation-new-value {
  font-variant-numeric: tabular-nums;
}
</style>
