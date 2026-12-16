<template>
  <ParticipantsSection
    v-if="sectionId === 'participants'"
    :status="state.statusFilter.value"
    :site-id="state.siteFilter.value"
    :query="state.participantSearchFilter.value"
    :selected-id="selectedParticipantId"
    :can-manage-participants="state.canChangeParticipants.value"
    @select="navigation.selectParticipant"
    @filter="navigation.applyParticipantFilter"
  />

  <SitesSection
    v-else-if="sectionId === 'sites'"
    :key="`sites-${studyCode}`"
    :study-code="studyCode"
    :site-id="state.siteFilter.value"
    @open-participants="emit('open-site-participants', $event)"
    @open-activation="emit('open-site-activation', $event)"
  />

  <ProtocolVersionsSection
    v-else-if="sectionId === 'protocol-versions'"
    :key="studyCode"
    :study-code="studyCode"
    :selected-ref="
      state.selectedVersionText.value || state.versionScopeText.value
    "
    @select="navigation.selectVersion"
  />

  <ScheduleOfActivitiesSection
    v-else-if="sectionId === 'schedule-of-activities'"
    :key="`soa-${studyCode}`"
    :study-code="studyCode"
    :version-ref="state.versionScopeText.value"
    :selected-ref="state.inspectedNodeText.value"
    :selected-visit-id="effects.effectiveSoaVisitId.value"
    :selected-spec-id="effects.effectiveSoaSpecId.value"
    :participant-label="effects.soaParticipantLabel.value"
    :new-form-cell-location-for="
      effects.hasSoaParticipantScope.value
        ? effects.soaNewFormCellLocationFor
        : null
    "
    @select="navigation.selectSoa"
    @focus-cell="navigation.onSoaFocusCell"
    @context-change="navigation.onSoaContextChange"
  />

  <SiteActivationPanel
    v-else-if="sectionId === 'site-activation'"
    :key="studyCode"
    :study-code="studyCode"
    :site-id="state.siteFilter.value"
  />

  <CtmsGreenlightSection
    v-else-if="sectionId === 'startup-greenlight'"
    :key="`greenlight-${studyCode}`"
    :study-code="studyCode"
    :site-id="state.siteFilter.value"
  />

  <CtmsMilestonesSection
    v-else-if="sectionId === 'site-milestones'"
    :key="`milestones-${studyCode}`"
    :study-code="studyCode"
    :site-id="state.siteFilter.value"
  />

  <CtmsDelegationSection
    v-else-if="sectionId === 'delegation'"
    :key="`delegation-${studyCode}`"
    :study-code="studyCode"
    :site-id="state.siteFilter.value"
  />

  <CtmsMonitoringSection
    v-else-if="sectionId === 'monitoring-visits'"
    :key="`monitoring-${studyCode}`"
    :study-code="studyCode"
    :site-id="state.siteFilter.value"
  />

  <RtsmSupplySection
    v-else-if="sectionId === 'supply'"
    :key="`supply-${studyCode}`"
    :study-code="studyCode"
    :site-id="state.siteFilter.value"
  />

  <template v-else-if="sectionId === 'documents'">
    <DocumentManagerView
      v-if="state.canReadDocuments.value"
      :key="`docs-${studyCode}`"
      :study-id="studyCode"
      :site-id="state.siteFilter.value"
    />
    <p v-else id="etmf-read-role-guidance" class="stage-empty" role="status">
      {{ ETMF_READ_ROLE_REASON }}
    </p>
  </template>

  <StudyTrainingView
    v-else-if="sectionId === 'training'"
    :key="`training-${studyCode}`"
    :study-id="studyCode"
    :site-id="state.siteFilter.value"
  />

  <QueriesSection
    v-else-if="sectionId === 'queries'"
    :key="`queries-${studyCode}`"
    :study-code="studyCode"
    :can-manage="state.canManage.value"
    :can-answer="state.canAnswer.value"
    :status="state.queryStatusFilter.value"
    :owner="state.queryOwnerFilter.value"
    :origin="state.queryOriginFilter.value"
    :priority="state.queryPriorityFilter.value"
    :escalated="state.queryEscalatedFilter.value"
    :assignee="state.queryAssigneeFilter.value"
    :site="state.siteFilter.value"
    :participant="state.queryParticipantFilter.value"
    :changed="state.queryChangedFilter.value"
    @filter="navigation.applyStudyQueryFilter"
  />

  <LocksSection
    v-else-if="sectionId === 'locks'"
    :key="`locks-${studyCode}`"
    :study-code="studyCode"
  />

  <ValidationSection
    v-else-if="sectionId === 'validation'"
    :key="`validation-${studyCode}`"
    :study-code="studyCode"
    :can-manage-rules="state.canManageRules.value"
    :site="state.siteFilter.value || state.zoomSite.value"
    :participant="state.activeParticipantScopeParam.value"
    :node="state.activeInspectorParticipantNodeParam.value"
  />

  <ExportsSection
    v-else-if="sectionId === 'exports'"
    :key="`exports-${studyCode}`"
    :study-code="studyCode"
  />

  <section
    v-else-if="stage"
    id="stage-overview"
    class="stage-overview"
    aria-labelledby="stage-overview-title"
  >
    <h2 id="stage-overview-title" tabindex="-1">
      {{ stage.label }}
    </h2>
    <p class="stage-scope">{{ stage.scope }}.</p>
    <ul v-if="stage.sections.length" class="stage-sections">
      <li v-for="item in stage.sections" :key="item.id">
        <router-link
          :to="
            locations.scopedStudyLocation({ stage: stage.id, section: item.id })
          "
        >
          {{ item.label }}
        </router-link>
        <span class="stage-section-description"> {{ item.description }}.</span>
      </li>
    </ul>
    <p v-if="!stage.complete" id="stage-empty" class="stage-empty">
      {{
        stage.sections.length
          ? `The rest of ${stage.label} arrives as its services are built.`
          : `No part of ${stage.label} has a service yet.`
      }}
      <router-link to="/plans">
        Compare product families &amp; pre-release roadmap </router-link
      >.
    </p>
  </section>
</template>

<script setup lang="ts">
import { computed } from "vue";
import { ETMF_READ_ROLE_REASON } from "../../canvas/authority";
import type {
  CanvasLocationBuilders,
  useCanvasNavigation,
} from "../../composables/canvas/useCanvasNavigation";
import type { CanvasRouteState } from "../../composables/canvas/useCanvasRouteState";
import type { useCanvasStudyEffects } from "../../composables/canvas/useCanvasStudyEffects";
import {
  CtmsDelegationSection,
  CtmsGreenlightSection,
  CtmsMilestonesSection,
  CtmsMonitoringSection,
  DocumentManagerView,
  ExportsSection,
  LocksSection,
  ParticipantsSection,
  ProtocolVersionsSection,
  QueriesSection,
  RtsmSupplySection,
  ScheduleOfActivitiesSection,
  SiteActivationPanel,
  SitesSection,
  StudyTrainingView,
  ValidationSection,
} from "./canvasLazyOverlays";

const props = defineProps<{
  state: CanvasRouteState;
  locations: CanvasLocationBuilders;
  navigation: ReturnType<typeof useCanvasNavigation>;
  effects: ReturnType<typeof useCanvasStudyEffects>;
}>();

const emit = defineEmits<{
  "open-site-participants": [code: string];
  "open-site-activation": [code: string];
}>();

const studyCode = computed(() => props.state.studyCode.value);
const stage = computed(() => props.state.stage.value);
const sectionId = computed(() => props.state.section.value?.id);

const selectedParticipantId = computed(() => {
  const { selectedParticipant, recordParticipant, selectedNode, recordRef } =
    props.state;
  if (selectedParticipant.value?.id) return selectedParticipant.value.id;
  if (recordParticipant.value?.id) return recordParticipant.value.id;
  if (selectedNode.value?.kind === "participant") return selectedNode.value.id;
  if (recordRef.value?.kind === "participant") return recordRef.value.id;
  return "";
});
</script>

<style scoped src="./studyCanvasWorkspace.css"></style>
