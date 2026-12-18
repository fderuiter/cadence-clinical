<template>
  <div
    id="study-canvas"
    class="canvas"
    :class="{ 'canvas-in-shell': inAppShell }"
    :style="{
      '--canvas-topbar-height': `${ly.effectiveTopbarHeight.value}px`,
    }"
  >
    <ClinicalAnchorLink
      v-if="!inAppShell"
      class="skip-link"
      href="#canvas-workspace"
      >Skip to workspace</ClinicalAnchorLink
    >

    <StudyCanvasTopbar ref="topbarComponentRef" :ctrl="ctrl" />

    <template v-if="studyCode">
      <div class="study-header">
        <h1 id="canvas-study-title" tabindex="-1">
          {{ studyCode }}
        </h1>
        <nav aria-label="Lifecycle">
          <ol class="lifecycle-rail">
            <li v-for="item in STAGES" :key="item.id">
              <router-link
                :id="`stage-${item.id}`"
                :to="l.scopedStudyLocation({ stage: item.id })"
                class="stage"
                :class="{ current: stage?.id === item.id }"
                :aria-current="stage?.id === item.id ? 'step' : undefined"
                >{{ item.label }}</router-link
              >
            </li>
          </ol>
        </nav>
      </div>

      <div
        class="panes"
        :class="{
          'panes--navigator-collapsed': navigatorCollapsed,
          'panes--inspector-collapsed': ctrl.inspectorCollapsed.value,
        }"
      >
        <nav
          id="canvas-navigator"
          class="navigator"
          :class="{ 'navigator--collapsed': navigatorCollapsed }"
          :data-collapsed="navigatorCollapsed ? 'true' : 'false'"
          aria-label="Sections"
        >
          <div class="navigator-rail">
            <button
              id="btn-toggle-navigator"
              type="button"
              class="navigator-toggle"
              :aria-expanded="!navigatorCollapsed"
              aria-controls="canvas-navigator-body"
              :aria-label="
                navigatorCollapsed ? 'Expand navigator' : 'Collapse navigator'
              "
              :title="
                navigatorCollapsed ? 'Expand navigator' : 'Collapse navigator'
              "
              @click="ly.toggleNavigator"
            >
              <span aria-hidden="true">{{
                navigatorCollapsed ? "▸" : "◂"
              }}</span>
            </button>
          </div>
          <div
            v-if="!navigatorCollapsed"
            id="canvas-navigator-body"
            class="navigator-body"
          >
            <router-link
              id="nav-study-home"
              :to="l.scopedStudyLocation()"
              class="nav-link"
              :class="{ current: !stage?.id }"
              :aria-current="!stage?.id ? 'page' : undefined"
            >
              Study home
            </router-link>
            <div
              v-for="group in s.navigatorStages.value"
              :key="group.id"
              class="nav-group"
            >
              <h2 class="nav-group-title">{{ group.label }}</h2>
              <ul v-if="group.sections.length">
                <li v-for="item in group.sections" :key="item.id">
                  <router-link
                    :id="`nav-${item.id}`"
                    :to="
                      l.scopedStudyLocation({
                        stage: group.id,
                        section: item.id,
                      })
                    "
                    class="nav-link"
                    :class="{ current: section?.id === item.id }"
                    :aria-current="section?.id === item.id ? 'page' : undefined"
                  >
                    {{ item.label }}
                  </router-link>
                </li>
              </ul>
              <p v-else class="nav-empty">
                No sections are available in this stage yet.
              </p>
            </div>
          </div>
        </nav>

        <StudyCanvasWorkspace ref="workspaceComponentRef" :ctrl="ctrl" />

        <CanvasInspector
          ref="inspectorRef"
          :study-code="studyCode"
          :participant="s.inspectedParticipant.value"
          :node-ref="s.inspectedNodeText.value"
          :missing="e.isSelectedParticipantMissing.value"
          :soa-context="e.soaInspectorContext.value"
          :protocol-version="e.inspectedVersion.value"
          :protocol-version-error="e.inspectedVersionError.value"
          :generic-node-ref="s.selectedGenericNodeRef.value"
          :generic-node="e.inspectedGenericNode.value"
          :generic-node-loading="e.inspectedGenericLoading.value"
          :record-location="ctrl.inspectorRecordLocation.value"
          :data-entry-location="ctrl.inspectorDataEntryLocation.value"
          :handoff-location="ctrl.inspectorHandoffLocation.value"
          :can-manage-participants="s.canChangeParticipants.value"
          :can-unblind-participants="s.canUnblindParticipants.value"
          :assist-prompt="s.askText.value"
          @update:collapsed="ctrl.inspectorCollapsed.value = $event"
          @retry-protocol-version="e.retryProtocolVersionLoad"
        />
      </div>
    </template>

    <StudyDirectoryPanel
      v-else
      v-model:typed-study="ctrl.typedStudy.value"
      :in-app-shell="inAppShell"
      :study-code="s.studyCode.value"
      :stage-id="s.stage.value?.id"
      :section-id="s.section.value?.id"
      :reload-tick="ctrl.directoryReloadTick.value"
      :study-location="l.studyLocation"
      @open-typed="n.openTypedStudy"
    />

    <CanvasPalette
      v-if="!inAppShell && ctrl.paletteOpen.value"
      :study-code="s.studyCode.value"
      :participants="ctrl.canvas.paletteParticipants"
      @close="ctrl.paletteOpen.value = false"
      @go="n.goToPaletteTarget"
    />

    <SignOutConfirmModal
      v-if="!inAppShell && w.isCanvasSignOutConfirmOpen.value"
      id="canvas-signout-confirm-modal"
      v-model="w.isCanvasSignOutConfirmOpen.value"
      @confirm="w.confirmCanvasSignOut"
      @cancel="w.cancelCanvasSignOut"
    />

    <Teleport v-if="ctrl.showPeekDrawer.value" to="body">
      <EntityPeekDrawerHost />
    </Teleport>
  </div>
</template>

<script setup lang="ts">
import { computed, inject, ref } from "vue";
import { ClinicalAnchorLink } from "ui/components";
import { STAGES } from "../canvas/lifecycle";
import CanvasInspector from "../components/canvas/CanvasInspector.vue";
import {
  CanvasPalette,
  EntityPeekDrawerHost,
  SignOutConfirmModal,
  StudyDirectoryPanel,
} from "../components/canvas/canvasLazyOverlays";
import StudyCanvasTopbar from "../components/canvas/StudyCanvasTopbar.vue";
import StudyCanvasWorkspace from "../components/canvas/StudyCanvasWorkspace.vue";
import { useStudyCanvasController } from "../composables/canvas/useStudyCanvasController";

const inAppShell = inject<boolean>("inAppShell", false);
const inspectorRef = ref<InstanceType<typeof CanvasInspector> | null>(null);
const topbarComponentRef = ref<InstanceType<typeof StudyCanvasTopbar> | null>(
  null
);
const workspaceComponentRef = ref<InstanceType<
  typeof StudyCanvasWorkspace
> | null>(null);

const ctrl = useStudyCanvasController({
  inAppShell,
  inspectorRef,
  topbarElRef: computed(() => topbarComponentRef.value?.topbarEl ?? null),
  observationViewRef: computed(
    () => workspaceComponentRef.value?.observationViewRef ?? null
  ),
});
const {
  state: s,
  locations: l,
  layout: ly,
  effects: e,
  navigation: n,
  workspaces: w,
} = ctrl;
const { studyCode, stage, section } = s;
const { navigatorCollapsed } = ly;

defineExpose({
  formWorkspaceDirty: ctrl.formWorkspaceDirty,
  observationWorkspaceDirty: ctrl.observationWorkspaceDirty,
});
</script>

<style scoped src="./studyCanvasView.css"></style>
<style scoped src="../components/canvas/studyCanvasNavigator.css"></style>
