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
            :to="studyLocation()"
            :aria-current="zoomCurrent === 'study' ? 'page' : undefined"
          >
            {{ studyCode }}
          </router-link>
        </li>
        <li v-if="zoomSite">
          <router-link
            id="zoom-site"
            :to="
              studyLocation({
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
            :to="zoomParticipantLocation"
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
          <router-link v-else id="zoom-form" :to="zoomFormLocation">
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
      @click="emit('open-palette')"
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
      @click="emit('toggle-ai')"
    >
      AI assistance: {{ aiEnabled ? "on" : "off" }}
    </button>
    <span id="ai-assistance-note" class="sr-only">
      Shows or hides Assist and the palette's Ask entry. Proposals an agent
      already made still wait for a decision in Needs attention.
    </span>

    <div v-if="!inAppShell" class="user">
      <span id="canvas-user">{{ username || "Signed in" }}</span>
      <button
        id="btn-canvas-logout"
        type="button"
        class="btn btn-secondary"
        @click="emit('sign-out')"
      >
        Sign out
      </button>
    </div>
  </component>
</template>

<script setup lang="ts">
import { ref } from "vue";
import type { RouteLocationRaw } from "vue-router";
import type { StudyQuery } from "../../composables/canvas/canvasQueryTypes";

defineProps<{
  inAppShell: boolean;
  studyCode: string;
  zoomCurrent: string;
  zoomSite: string;
  zoomParticipantCode: string;
  zoomParticipantLocation: RouteLocationRaw;
  hasOpenForm: boolean;
  zoomFormLabel: string;
  zoomFormLocation: RouteLocationRaw;
  openObservationRef: string;
  zoomObservationLabel: string;
  aiEnabled: boolean;
  username: string;
  studyLocation: (query?: StudyQuery, code?: string) => RouteLocationRaw;
}>();

const emit = defineEmits<{
  "open-palette": [];
  "toggle-ai": [];
  "sign-out": [];
}>();

const topbarEl = ref<HTMLElement | null>(null);

defineExpose({ topbarEl });
</script>

<style scoped src="./studyCanvasTopbar.css"></style>
