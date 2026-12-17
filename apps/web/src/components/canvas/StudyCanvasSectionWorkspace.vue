<template>
  <ParticipantsSection
    v-if="sectionId === 'participants'"
    :status="s.statusFilter.value"
    :site-id="siteFilter"
    :query="s.participantSearchFilter.value"
    :selected-id="selectedParticipantId"
    :can-manage-participants="s.canChangeParticipants.value"
    @select="n.selectParticipant"
    @filter="n.applyParticipantFilter"
  />

  <SitesSection
    v-else-if="sectionId === 'sites'"
    :key="`sites-${studyCode}`"
    :study-code="studyCode"
    :site-id="siteFilter"
    @open-participants="ctrl.openSiteSection('conduct', 'participants', $event)"
    @open-activation="ctrl.openSiteSection('start', 'site-activation', $event)"
  />

  <ProtocolVersionsSection
    v-else-if="sectionId === 'protocol-versions'"
    :key="studyCode"
    :study-code="studyCode"
    :selected-ref="s.selectedVersionText.value || s.versionScopeText.value"
    @select="n.selectVersion"
  />

  <ScheduleOfActivitiesSection
    v-else-if="sectionId === 'schedule-of-activities'"
    :key="`soa-${studyCode}`"
    :study-code="studyCode"
    :version-ref="s.versionScopeText.value"
    :selected-ref="s.inspectedNodeText.value"
    :selected-visit-id="e.effectiveSoaVisitId.value"
    :selected-spec-id="e.effectiveSoaSpecId.value"
    :participant-label="e.soaParticipantLabel.value"
    :new-form-cell-location-for="
      e.hasSoaParticipantScope.value ? e.soaNewFormCellLocationFor : null
    "
    @select="n.selectSoa"
    @focus-cell="n.onSoaFocusCell"
    @context-change="n.onSoaContextChange"
  />

  <component
    :is="siteSection"
    v-else-if="siteSection"
    :key="`${sectionId}-${studyCode}`"
    :study-code="studyCode"
    :site-id="siteFilter"
  />

  <template v-else-if="sectionId === 'documents'">
    <DocumentManagerView
      v-if="s.canReadDocuments.value"
      :key="`docs-${studyCode}`"
      :study-id="studyCode"
      :site-id="siteFilter"
    />
    <p v-else id="etmf-read-role-guidance" class="stage-empty" role="status">
      {{ ETMF_READ_ROLE_REASON }}
    </p>
  </template>

  <StudyTrainingView
    v-else-if="sectionId === 'training'"
    :key="`training-${studyCode}`"
    :study-id="studyCode"
    :site-id="siteFilter"
  />

  <QueriesSection
    v-else-if="sectionId === 'queries'"
    :key="`queries-${studyCode}`"
    :study-code="studyCode"
    :can-manage="s.canManage.value"
    :can-answer="s.canAnswer.value"
    :status="s.queryStatusFilter.value"
    :owner="s.queryOwnerFilter.value"
    :origin="s.queryOriginFilter.value"
    :priority="s.queryPriorityFilter.value"
    :escalated="s.queryEscalatedFilter.value"
    :assignee="s.queryAssigneeFilter.value"
    :site="siteFilter"
    :participant="s.queryParticipantFilter.value"
    :changed="s.queryChangedFilter.value"
    @filter="n.applyStudyQueryFilter"
  />

  <ValidationSection
    v-else-if="sectionId === 'validation'"
    :key="`validation-${studyCode}`"
    :study-code="studyCode"
    :can-manage-rules="s.canManageRules.value"
    :site="siteFilter || s.zoomSite.value"
    :participant="s.activeParticipantScopeParam.value"
    :node="s.activeInspectorParticipantNodeParam.value"
  />

  <component
    :is="studySection"
    v-else-if="studySection"
    :key="`${sectionId}-${studyCode}`"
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
          :to="l.scopedStudyLocation({ stage: stage.id, section: item.id })"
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
import type { StudyCanvasController } from "../../composables/canvas/useStudyCanvasController";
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

const props = defineProps<{ ctrl: StudyCanvasController }>();
const { state: s, locations: l, navigation: n, effects: e } = props.ctrl;

const { siteFilter, studyCode, stage } = s;
const sectionId = computed(() => s.section.value?.id);

const SITE_SECTIONS: Record<string, unknown> = {
  "site-activation": SiteActivationPanel,
  "startup-greenlight": CtmsGreenlightSection,
  "site-milestones": CtmsMilestonesSection,
  delegation: CtmsDelegationSection,
  "monitoring-visits": CtmsMonitoringSection,
  supply: RtsmSupplySection,
};
const STUDY_SECTIONS: Record<string, unknown> = {
  locks: LocksSection,
  exports: ExportsSection,
};
const siteSection = computed(() =>
  sectionId.value ? (SITE_SECTIONS[sectionId.value] ?? null) : null
);
const studySection = computed(() =>
  sectionId.value ? (STUDY_SECTIONS[sectionId.value] ?? null) : null
);

const selectedParticipantId = computed(() => {
  if (s.selectedParticipant.value?.id) return s.selectedParticipant.value.id;
  if (s.recordParticipant.value?.id) return s.recordParticipant.value.id;
  if (s.selectedNode.value?.kind === "participant")
    return s.selectedNode.value.id;
  if (s.recordRef.value?.kind === "participant") return s.recordRef.value.id;
  return "";
});
</script>

<style scoped src="./studyCanvasWorkspace.css"></style>
