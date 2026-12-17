<template>
  <component
    :is="ctrl.inAppShell ? 'div' : 'main'"
    id="canvas-workspace"
    class="workspace"
    :role="ctrl.inAppShell ? 'region' : undefined"
    tabindex="-1"
    :aria-label="s.workspaceLabel.value"
  >
    <ProposalReview
      v-if="s.proposalRef.value"
      :key="s.proposalRef.value"
      :study-code="studyCode"
      :proposal-ref="s.proposalRef.value"
      :reviewer="a.userId ?? ''"
    />

    <ObservationView
      v-else-if="s.openObservationRef.value"
      ref="observationViewRef"
      :key="s.openObservationRef.value"
      embedded
      :study-code="studyCode"
      :observation-ref="s.openObservationRef.value"
      :return-to="l.observationReturnLocation.value"
      :return-label="l.observationReturnLabel.value"
      @dirty-change="ctrl.setObservationWorkspaceDirty($event)"
      @loaded="w.onObservationLoaded"
    />

    <template v-else-if="hasOpenForm">
      <p
        v-if="
          isNewForm &&
          recordRef &&
          !recordParticipant &&
          isRecordParticipantLoading
        "
        id="record-loading"
        class="stage-empty"
        role="status"
        tabindex="-1"
      >
        Loading participant…
      </p>
      <p
        v-else-if="isNewForm && recordRef && !recordParticipant"
        id="record-not-loaded"
        class="stage-empty"
        tabindex="-1"
      >
        This participant isn't among those loaded for {{ studyCode }}.
        <router-link :to="participantsListLocation">
          Find it in Participants </router-link
        >.
      </p>
      <CanvasFormWorkspace
        v-else
        :study-code="studyCode"
        :participant="activeFormParticipant"
        :enrollment-id="s.activeEnrollmentId.value"
        :record-loading="c.record.loading"
        :form-id="openFormId"
        :collection-spec-id="s.initialSpecId.value || null"
        :planned-activity-id="s.initialVisitId.value || null"
        :form-label="loadedFormLabel"
        :can-manage-queries="canManage"
        :can-answer-queries="s.canAnswer.value"
        :can-verify-source="s.canVerify.value"
        :can-review-source="s.canReview.value"
        :highlight-item-id="s.highlightItemQuery.value || null"
        :back-location="l.formBackLocation.value"
        :back-label="l.formBackLabel.value"
        :handoff-location="formHandoffLocation"
        :form-location="l.formLocationById"
        :new-form-cell-location="formNewCellLocation"
        :observation-location="l.observationLocationFromForm"
        @dirty-change="ctrl.setFormWorkspaceDirty($event)"
        @form-loaded="w.onFormLoaded"
        @closed="w.onFormClosed"
      />
    </template>

    <template v-else-if="isParticipantRecordOpen">
      <ParticipantRecord
        v-if="recordParticipant"
        :participant="recordParticipant"
        :can-manage="canManage"
        :form-location="l.formLocationById"
        :new-form-location="l.newFormLocationFor(recordParticipant)"
        :new-form-cell-location="recordNewCellLocation"
        :handoff-location="recordHandoffLocation"
        :observation-location="l.observationLocationFromRecord"
        @retry="c.loadRecord(recordParticipant)"
      />
      <p
        v-else-if="isRecordParticipantLoading"
        id="record-loading"
        class="stage-empty"
        role="status"
        tabindex="-1"
      >
        Loading participant…
      </p>
      <p v-else id="record-not-loaded" class="stage-empty" tabindex="-1">
        This participant isn't among those loaded for {{ studyCode }}.
        <router-link :to="participantsListLocation">
          Find it in Participants </router-link
        >.
      </p>
    </template>

    <template v-else-if="ctrl.isResolvingConductSubject.value">
      <p id="record-loading" class="stage-empty" role="status" tabindex="-1">
        Loading participant…
      </p>
    </template>

    <template v-else-if="!s.stage.value">
      <StudyPulse @drill="n.drillToParticipants" />
      <StudySitesPanel
        v-if="ctrl.hasStudySitesService.value"
        :key="`home-sites-${studyCode}`"
        :study-code="studyCode"
        :can-manage-sites="a.canManageWorkspaceSites"
        :manage-sites-location="
          l.scopedStudyLocation({
            stage: 'conduct',
            section: 'sites',
          })
        "
        :active-site="s.siteFilter.value || s.zoomSite.value"
        :active-participant="s.activeParticipantScopeParam.value"
        :active-node="s.activeInspectorParticipantNodeParam.value"
        compact
        @open-participants="n.openParticipantsForSite"
      />
      <NeedsAttention :key="`attention-${studyCode}`" :study-code="studyCode" />
      <WorkQueuesPanel
        :key="`work-queues-${studyCode}`"
        :study-code="studyCode"
      />
      <StudyActivity :key="studyCode" :study-code="studyCode" />
    </template>

    <StudyCanvasSectionWorkspace v-else :ctrl="ctrl" />
  </component>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import { formatFormLabel } from "../../composables/canvas/canvasQueryTypes";
import type { StudyCanvasController } from "../../composables/canvas/useStudyCanvasController";
import { isDemoBuild } from "../../utils/demoMode";
import NeedsAttention from "../ai/NeedsAttention.vue";
import {
  CanvasFormWorkspace,
  ObservationView,
  ParticipantRecord,
  ProposalReview,
} from "./canvasLazyOverlays";
import StudyActivity from "./StudyActivity.vue";
import StudyCanvasSectionWorkspace from "./StudyCanvasSectionWorkspace.vue";
import StudyPulse from "./StudyPulse.vue";
import StudySitesPanel from "./StudySitesPanel.vue";
import WorkQueuesPanel from "./WorkQueuesPanel.vue";

const props = defineProps<{ ctrl: StudyCanvasController }>();
const {
  state: s,
  locations: l,
  navigation: n,
  workspaces: w,
  authStore: a,
  canvas: c,
} = props.ctrl;

const {
  studyCode,
  hasOpenForm,
  isNewForm,
  recordRef,
  recordParticipant,
  isRecordParticipantLoading,
  activeFormParticipant,
  openFormId,
  canManage,
  isParticipantRecordOpen,
} = s;
const observationViewRef = ref<{ discardCorrection?: () => void } | null>(null);

const participantsListLocation = computed(() =>
  l.scopedStudyLocation({ stage: "conduct", section: "participants" })
);

const loadedFormLabel = computed(() =>
  props.ctrl.loadedForm.value &&
  props.ctrl.loadedForm.value.form_id === s.openFormId.value
    ? formatFormLabel(props.ctrl.loadedForm.value)
    : undefined
);

const formHandoffLocation = computed(() =>
  isDemoBuild() && s.activeFormParticipant.value
    ? l.ecrfHandoffLocationFor(s.activeFormParticipant.value)
    : null
);

const formNewCellLocation = computed(() => {
  const participant = s.activeFormParticipant.value;
  if (!participant) return undefined;
  return (specId: string, visitId?: string | null) =>
    l.newFormCellLocationFor(participant, specId, visitId);
});

const recordNewCellLocation = (specId: string, visitId?: string | null) =>
  l.newFormCellLocationFor(s.recordParticipant.value!, specId, visitId);

const recordHandoffLocation = computed(() =>
  isDemoBuild() && s.recordParticipant.value
    ? l.ecrfHandoffLocationFor(s.recordParticipant.value)
    : null
);

defineExpose({ observationViewRef });
</script>

<style scoped src="./studyCanvasWorkspace.css"></style>
