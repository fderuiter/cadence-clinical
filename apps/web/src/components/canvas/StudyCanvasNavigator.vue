<template>
  <nav
    id="canvas-navigator"
    class="navigator"
    :class="{ 'navigator--collapsed': collapsed }"
    :data-collapsed="collapsed ? 'true' : 'false'"
    aria-label="Sections"
  >
    <div class="navigator-rail">
      <button
        id="btn-toggle-navigator"
        type="button"
        class="navigator-toggle"
        :aria-expanded="!collapsed"
        aria-controls="canvas-navigator-body"
        :aria-label="collapsed ? 'Expand navigator' : 'Collapse navigator'"
        :title="collapsed ? 'Expand navigator' : 'Collapse navigator'"
        @click="emit('toggle')"
      >
        <span aria-hidden="true">{{ collapsed ? "▸" : "◂" }}</span>
      </button>
    </div>
    <div v-if="!collapsed" id="canvas-navigator-body" class="navigator-body">
      <router-link
        id="nav-study-home"
        :to="scopedStudyLocation()"
        class="nav-link"
        :class="{ current: !stageId }"
        :aria-current="!stageId ? 'page' : undefined"
      >
        Study home
      </router-link>
      <div v-for="group in stages" :key="group.id" class="nav-group">
        <h2 class="nav-group-title">
          {{ group.label }}
        </h2>
        <ul v-if="group.sections.length">
          <li v-for="item in group.sections" :key="item.id">
            <router-link
              :id="`nav-${item.id}`"
              :to="scopedStudyLocation({ stage: group.id, section: item.id })"
              class="nav-link"
              :class="{ current: sectionId === item.id }"
              :aria-current="sectionId === item.id ? 'page' : undefined"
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
</template>

<script setup lang="ts">
import type { RouteLocationRaw } from "vue-router";
import type { STAGES } from "../../canvas/lifecycle";
import type { StudyQuery } from "../../composables/canvas/canvasQueryTypes";

type LifecycleStage = (typeof STAGES)[number];

defineProps<{
  collapsed: boolean;
  stageId?: string;
  sectionId?: string;
  stages: readonly LifecycleStage[];
  scopedStudyLocation: (query?: StudyQuery, code?: string) => RouteLocationRaw;
}>();

const emit = defineEmits<{
  toggle: [];
}>();
</script>

<style scoped src="./studyCanvasNavigator.css"></style>
