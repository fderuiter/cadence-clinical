<template>
  <component
    :is="inAppShell ? 'div' : 'header'"
    ref="topbarEl"
    class="topbar"
    :role="inAppShell ? 'region' : undefined"
    :aria-label="inAppShell ? 'Study context' : undefined"
  >
    <nav id="canvas-zoom-path" class="zoom-path" aria-label="Zoom path">
      <ol>
        <li>
          <router-link id="zoom-studies" :to="{ name: 'study' }">
            Studies
          </router-link>
        </li>
        <li v-if="studyCode">
          <router-link
            id="zoom-study"
            :to="l.studyLocation()"
            :aria-current="zoomCurrent === 'study' ? 'page' : undefined"
          >
            {{ studyCode }}
          </router-link>
        </li>
        <li v-if="zoomSite">
          <router-link
            id="zoom-site"
            :to="
              l.studyLocation({
                stage: 'conduct',
                section: 'participants',
                site: zoomSite,
              })
            "
            :aria-current="zoomCurrent === 'site' ? 'page' : undefined"
          >
            Site {{ zoomSite }}
          </router-link>
        </li>
        <li v-if="zoomParticipantCode">
          <span
            v-if="zoomCurrent === 'participant'"
            id="zoom-participant"
            aria-current="page"
            >{{ zoomParticipantCode }}</span
          >
          <router-link
            v-else
            id="zoom-participant"
            :to="l.zoomParticipantLocation.value"
          >
            {{ zoomParticipantCode }}
          </router-link>
        </li>
        <li v-if="hasOpenForm">
          <span
            v-if="zoomCurrent === 'form'"
            id="zoom-form"
            aria-current="page"
            >{{ zoomFormLabel }}</span
          >
          <router-link v-else id="zoom-form" :to="l.zoomFormLocation.value">
            {{ zoomFormLabel }}
          </router-link>
        </li>
        <li v-if="openObservationRef">
          <span id="zoom-observation" aria-current="page">{{
            zoomObservationLabel
          }}</span>
        </li>
      </ol>
    </nav>

    <button
      v-if="!inAppShell"
      id="btn-open-palette"
      type="button"
      class="palette-trigger"
      aria-keyshortcuts="Meta+K Control+K"
      @click="ctrl.setPaletteOpen(true)"
    >
      <span>Go to…</span>
      <kbd>⌘K</kbd>
    </button>

    <button
      id="btn-ai-assistance"
      type="button"
      class="ai-toggle"
      :aria-pressed="aiEnabled"
      aria-describedby="ai-assistance-note"
      @click="ctrl.setAiEnabled(!aiEnabled)"
    >
      AI assistance: {{ aiEnabled ? "on" : "off" }}
    </button>
    <span id="ai-assistance-note" class="sr-only">
      Shows or hides Assist and the palette's Ask entry. Proposals an agent
      already made still wait for a decision in Needs attention.
    </span>

    <div v-if="!inAppShell" class="user">
      <span id="canvas-user">{{
        ctrl.authStore.identity?.username || "Signed in"
      }}</span>
      <button
        id="btn-canvas-logout"
        type="button"
        class="btn btn-secondary"
        @click="ctrl.workspaces.requestCanvasSignOut"
      >
        Sign out
      </button>
    </div>
  </component>
</template>

<script setup lang="ts">
import { ref } from "vue";
import type { StudyCanvasController } from "../../composables/canvas/useStudyCanvasController";

const props = defineProps<{ ctrl: StudyCanvasController }>();
const { state: s, locations: l, inAppShell, aiEnabled } = props.ctrl;
const {
  studyCode,
  zoomSite,
  zoomCurrent,
  zoomParticipantCode,
  hasOpenForm,
  zoomFormLabel,
  openObservationRef,
  zoomObservationLabel,
} = s;

const topbarEl = ref<HTMLElement | null>(null);

defineExpose({ topbarEl });
</script>

<style scoped src="./studyCanvasTopbar.css"></style>
