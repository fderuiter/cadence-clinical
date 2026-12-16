<template>
  <component
    :is="inAppShell ? 'div' : 'main'"
    id="canvas-workspace"
    class="workspace"
    :role="inAppShell ? 'region' : undefined"
    tabindex="-1"
    :aria-label="state.workspaceLabel.value"
  >
    <ProposalReview
      v-if="state.proposalRef.value"
      :key="state.proposalRef.value"
      :study-code="studyCode"
      :proposal-ref="state.proposalRef.value"
      :reviewer="reviewer"
    />

    <ObservationView
      v-else-if="state.openObservationRef.value"
      ref="observationViewRef"
      :key="state.openObservationRef.value"
      embedded
      :study-code="studyCode"
      :observation-ref="state.openObservationRef.value"
      :return-to="locations.observationReturnLocation.value"
      :return-label="locations.observationReturnLabel.value"
      @dirty-change="emit('observation-dirty', $event)"
      @loaded="emit('observation-loaded', $event)"
    />

    <template v-else-if="state.hasOpenForm.value">
      <p
        v-if="
          state.isNewForm.value &&
          state.recordRef.value &&
          !state.recordParticipant.value &&
          state.isRecordParticipantLoading.value
        "
        id="record-loading"
        class="stage-empty"
        role="status"
        tabindex="-1"
      >
        Loading participant…
      </p>
      <p
        v-else-if="
          state.isNewForm.value &&
          state.recordRef.value &&
          !state.recordParticipant.value
        "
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
        :participant="state.activeFormParticipant.value"
        :enrollment-id="state.activeEnrollmentId.value"
        :record-loading="recordLoading"
        :form-id="state.openFormId.value"
        :collection-spec-id="state.initialSpecId.value || null"
        :planned-activity-id="state.initialVisitId.value || null"
        :form-label="loadedFormLabel"
        :can-manage-queries="state.canManage.value"
        :can-answer-queries="state.canAnswer.value"
        :can-verify-source="state.canVerify.value"
        :can-review-source="state.canReview.value"
        :highlight-item-id="state.highlightItemQuery.value || null"
        :back-location="locations.formBackLocation.value"
        :back-label="locations.formBackLabel.value"
        :handoff-location="formHandoffLocation"
        :form-location="locations.formLocationById"
        :new-form-cell-location="formNewCellLocation"
        :observation-location="locations.observationLocationFromForm"
        @dirty-change="emit('form-dirty', $event)"
        @form-loaded="emit('form-loaded', $event)"
        @closed="emit('form-closed')"
      />
    </template>

    <template v-else-if="state.isParticipantRecordOpen.value">
      <ParticipantRecord
        v-if="state.recordParticipant.value"
        :participant="state.recordParticipant.value"
        :can-manage="state.canManage.value"
        :form-location="locations.formLocationById"
        :new-form-location="
          locations.newFormLocationFor(state.recordParticipant.value)
        "
        :new-form-cell-location="recordNewCellLocation"
        :handoff-location="recordHandoffLocation"
        :observation-location="locations.observationLocationFromRecord"
        @retry="emit('retry-record', state.recordParticipant.value)"
      />
      <p
        v-else-if="state.isRecordParticipantLoading.value"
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

    <template v-else-if="isResolvingConductSubject">
      <p id="record-loading" class="stage-empty" role="status" tabindex="-1">
        Loading participant…
      </p>
    </template>

    <template v-else-if="!state.stage.value">
      <StudyPulse @drill="navigation.drillToParticipants" />
      <StudySitesPanel
        v-if="hasStudySitesService"
        :key="`home-sites-${studyCode}`"
        :study-code="studyCode"
        :can-manage-sites="canManageSites"
        :manage-sites-location="
          locations.scopedStudyLocation({ stage: 'conduct', section: 'sites' })
        "
        :active-site="state.siteFilter.value || state.zoomSite.value"
        :active-participant="state.activeParticipantScopeParam.value"
        :active-node="state.activeInspectorParticipantNodeParam.value"
        compact
        @open-participants="navigation.openParticipantsForSite"
      />
      <NeedsAttention :key="`attention-${studyCode}`" :study-code="studyCode" />
      <WorkQueuesPanel
        :key="`work-queues-${studyCode}`"
        :study-code="studyCode"
      />
      <StudyActivity :key="studyCode" :study-code="studyCode" />
    </template>

    <StudyCanvasSectionWorkspace
      v-else
      :state="state"
      :locations="locations"
      :navigation="navigation"
      :effects="effects"
      @open-site-participants="emit('open-site-participants', $event)"
      @open-site-activation="emit('open-site-activation', $event)"
    />
  </component>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import {
  formatFormLabel,
  type EcrfForm,
  type KernelObservation,
  type SubjectSummary,
} from "../../composables/canvas/canvasQueryTypes";
import type {
  CanvasLocationBuilders,
  useCanvasNavigation,
} from "../../composables/canvas/useCanvasNavigation";
import type { CanvasRouteState } from "../../composables/canvas/useCanvasRouteState";
import type { useCanvasStudyEffects } from "../../composables/canvas/useCanvasStudyEffects";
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

const props = defineProps<{
  inAppShell: boolean;
  reviewer: string;
  canManageSites: boolean;
  hasStudySitesService: boolean;
  recordLoading: boolean;
  isResolvingConductSubject: boolean;
  loadedForm: EcrfForm | null;
  state: CanvasRouteState;
  locations: CanvasLocationBuilders;
  navigation: ReturnType<typeof useCanvasNavigation>;
  effects: ReturnType<typeof useCanvasStudyEffects>;
}>();

const emit = defineEmits<{
  "observation-dirty": [dirty: boolean];
  "observation-loaded": [obs: KernelObservation];
  "form-dirty": [dirty: boolean];
  "form-loaded": [form: EcrfForm];
  "form-closed": [];
  "retry-record": [participant: SubjectSummary];
  "open-site-participants": [code: string];
  "open-site-activation": [code: string];
}>();

const observationViewRef = ref<{ discardCorrection?: () => void } | null>(null);
const studyCode = computed(() => props.state.studyCode.value);

const participantsListLocation = computed(() =>
  props.locations.scopedStudyLocation({
    stage: "conduct",
    section: "participants",
  })
);

const loadedFormLabel = computed(() =>
  props.loadedForm && props.loadedForm.form_id === props.state.openFormId.value
    ? formatFormLabel(props.loadedForm)
    : undefined
);

const formHandoffLocation = computed(() =>
  isDemoBuild() && props.state.activeFormParticipant.value
    ? props.locations.ecrfHandoffLocationFor(
        props.state.activeFormParticipant.value
      )
    : null
);

const formNewCellLocation = computed(() => {
  const participant = props.state.activeFormParticipant.value;
  if (!participant) return undefined;
  return (specId: string, visitId?: string | null) =>
    props.locations.newFormCellLocationFor(participant, specId, visitId);
});

const recordNewCellLocation = (specId: string, visitId?: string | null) =>
  props.locations.newFormCellLocationFor(
    props.state.recordParticipant.value!,
    specId,
    visitId
  );

const recordHandoffLocation = computed(() =>
  isDemoBuild() && props.state.recordParticipant.value
    ? props.locations.ecrfHandoffLocationFor(
        props.state.recordParticipant.value
      )
    : null
);

defineExpose({ observationViewRef });
</script>

<style scoped src="./studyCanvasWorkspace.css"></style>
