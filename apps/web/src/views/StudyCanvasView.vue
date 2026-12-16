<template>
  <div
    id="study-canvas"
    class="canvas"
    :class="{ 'canvas-in-shell': inAppShell }"
    :style="{
      '--canvas-topbar-height': `${layout.effectiveTopbarHeight.value}px`,
    }"
  >
    <ClinicalAnchorLink
      v-if="!inAppShell"
      class="skip-link"
      href="#canvas-workspace"
      >Skip to workspace</ClinicalAnchorLink
    >

    <StudyCanvasTopbar
      ref="topbarComponentRef"
      :in-app-shell="inAppShell"
      :study-code="state.studyCode.value"
      :zoom-current="state.zoomCurrent.value"
      :zoom-site="state.zoomSite.value"
      :zoom-participant-code="state.zoomParticipantCode.value"
      :zoom-participant-location="locations.zoomParticipantLocation.value"
      :has-open-form="state.hasOpenForm.value"
      :zoom-form-label="state.zoomFormLabel.value"
      :zoom-form-location="locations.zoomFormLocation.value"
      :open-observation-ref="state.openObservationRef.value"
      :zoom-observation-label="state.zoomObservationLabel.value"
      :ai-enabled="aiEnabled"
      :username="authStore.identity?.username || ''"
      :study-location="locations.studyLocation"
      @open-palette="paletteOpen = true"
      @toggle-ai="setAiEnabled(!aiEnabled)"
      @sign-out="workspaces.requestCanvasSignOut"
    />

    <template v-if="state.studyCode.value">
      <div class="study-header">
        <h1 id="canvas-study-title" tabindex="-1">
          {{ state.studyCode.value }}
        </h1>
        <nav aria-label="Lifecycle">
          <ol class="lifecycle-rail">
            <li v-for="item in STAGES" :key="item.id">
              <router-link
                :id="`stage-${item.id}`"
                :to="locations.scopedStudyLocation({ stage: item.id })"
                class="stage"
                :class="{ current: state.stage.value?.id === item.id }"
                :aria-current="
                  state.stage.value?.id === item.id ? 'step' : undefined
                "
                >{{ item.label }}</router-link
              >
            </li>
          </ol>
        </nav>
      </div>

      <div
        class="panes"
        :class="{
          'panes--navigator-collapsed': layout.navigatorCollapsed.value,
          'panes--inspector-collapsed': inspectorCollapsed,
        }"
      >
        <StudyCanvasNavigator
          :collapsed="layout.navigatorCollapsed.value"
          :stage-id="state.stage.value?.id"
          :section-id="state.section.value?.id"
          :stages="state.navigatorStages.value"
          :scoped-study-location="locations.scopedStudyLocation"
          @toggle="layout.toggleNavigator"
        />

        <StudyCanvasWorkspace
          ref="workspaceComponentRef"
          :in-app-shell="inAppShell"
          :reviewer="authStore.userId ?? ''"
          :can-manage-sites="authStore.canManageWorkspaceSites"
          :has-study-sites-service="directory.hasStudySitesService.value"
          :record-loading="canvas.record.loading"
          :is-resolving-conduct-subject="isResolvingConductSubject"
          :loaded-form="loadedForm"
          :state="state"
          :locations="locations"
          :navigation="navigation"
          :effects="effects"
          @observation-dirty="observationWorkspaceDirty = $event"
          @observation-loaded="workspaces.onObservationLoaded"
          @form-dirty="formWorkspaceDirty = $event"
          @form-loaded="workspaces.onFormLoaded"
          @form-closed="workspaces.onFormClosed"
          @retry-record="canvas.loadRecord($event)"
          @open-site-participants="
            openSiteSection('conduct', 'participants', $event)
          "
          @open-site-activation="
            openSiteSection('start', 'site-activation', $event)
          "
        />

        <CanvasInspector
          ref="inspectorRef"
          :study-code="state.studyCode.value"
          :participant="state.inspectedParticipant.value"
          :node-ref="state.inspectedNodeText.value"
          :missing="effects.isSelectedParticipantMissing.value"
          :soa-context="effects.soaInspectorContext.value"
          :protocol-version="effects.inspectedVersion.value"
          :protocol-version-error="effects.inspectedVersionError.value"
          :generic-node-ref="state.selectedGenericNodeRef.value"
          :generic-node="effects.inspectedGenericNode.value"
          :generic-node-loading="effects.inspectedGenericLoading.value"
          :record-location="inspectorRecordLocation"
          :data-entry-location="inspectorDataEntryLocation"
          :handoff-location="inspectorHandoffLocation"
          :can-manage-participants="state.canChangeParticipants.value"
          :can-unblind-participants="state.canUnblindParticipants.value"
          :assist-prompt="state.askText.value"
          @update:collapsed="inspectorCollapsed = $event"
          @retry-protocol-version="effects.retryProtocolVersionLoad"
        />
      </div>
    </template>

    <StudyDirectoryPanel
      v-else
      v-model:typed-study="typedStudy"
      :in-app-shell="inAppShell"
      :directory="directory"
      @open-typed="navigation.openTypedStudy"
    />

    <CanvasPalette
      v-if="!inAppShell && paletteOpen"
      :study-code="state.studyCode.value"
      :participants="canvas.paletteParticipants"
      @close="paletteOpen = false"
      @go="navigation.goToPaletteTarget"
    />

    <SignOutConfirmModal
      v-if="!inAppShell && workspaces.isCanvasSignOutConfirmOpen.value"
      id="canvas-signout-confirm-modal"
      v-model="workspaces.isCanvasSignOutConfirmOpen.value"
      @confirm="workspaces.confirmCanvasSignOut"
      @cancel="workspaces.cancelCanvasSignOut"
    />

    <Teleport v-if="showPeekDrawer" to="body">
      <EntityPeekDrawerHost />
    </Teleport>
  </div>
</template>

<script setup lang="ts">
import { computed, inject, ref } from "vue";
import { ClinicalAnchorLink } from "ui";
import { STAGES } from "../canvas/lifecycle";
import CanvasInspector from "../components/canvas/CanvasInspector.vue";
import {
  CanvasPalette,
  EntityPeekDrawerHost,
  SignOutConfirmModal,
} from "../components/canvas/canvasLazyOverlays";
import StudyCanvasNavigator from "../components/canvas/StudyCanvasNavigator.vue";
import StudyCanvasTopbar from "../components/canvas/StudyCanvasTopbar.vue";
import StudyCanvasWorkspace from "../components/canvas/StudyCanvasWorkspace.vue";
import StudyDirectoryPanel from "../components/canvas/StudyDirectoryPanel.vue";
import { useStudyCanvasController } from "../composables/canvas/useStudyCanvasController";

const inAppShell = inject<boolean>("inAppShell", false);
const inspectorRef = ref<InstanceType<typeof CanvasInspector> | null>(null);
const topbarComponentRef = ref<InstanceType<typeof StudyCanvasTopbar> | null>(
  null
);
const workspaceComponentRef = ref<InstanceType<
  typeof StudyCanvasWorkspace
> | null>(null);

const {
  authStore,
  canvas,
  aiEnabled,
  setAiEnabled,
  paletteOpen,
  typedStudy,
  inspectorCollapsed,
  loadedForm,
  formWorkspaceDirty,
  observationWorkspaceDirty,
  isResolvingConductSubject,
  state,
  locations,
  layout,
  directory,
  workspaces,
  effects,
  navigation,
  openSiteSection,
  inspectorRecordLocation,
  inspectorDataEntryLocation,
  inspectorHandoffLocation,
  showPeekDrawer,
} = useStudyCanvasController({
  inAppShell,
  inspectorRef,
  topbarElRef: computed(() => topbarComponentRef.value?.topbarEl ?? null),
  observationViewRef: computed(
    () => workspaceComponentRef.value?.observationViewRef ?? null
  ),
});
</script>

<style scoped src="./studyCanvasView.css"></style>
