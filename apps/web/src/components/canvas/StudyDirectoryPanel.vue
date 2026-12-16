<template>
  <component
    :is="inAppShell ? 'div' : 'main'"
    id="canvas-workspace"
    class="open-study"
    :role="inAppShell ? 'region' : undefined"
    :aria-label="inAppShell ? 'Open a study' : undefined"
    tabindex="-1"
  >
    <h1 id="canvas-study-title" tabindex="-1">Open a study</h1>
    <form
      id="open-study-form"
      class="open-study-form"
      @submit.prevent="emit('open-typed')"
    >
      <label for="open-study-code">Study code</label>
      <input
        id="open-study-code"
        v-model="typedStudyModel"
        type="text"
        autocomplete="off"
        maxlength="255"
        placeholder="e.g. CADENCE-101"
      />
      <button
        id="btn-open-study"
        type="submit"
        class="btn btn-primary"
        :disabled="!typedStudyModel.trim()"
      >
        Open
      </button>
    </form>
    <p v-if="!directory.hasStudyDirectoryService.value" class="open-study-note">
      Enter a study code such as CADENCE-101 to open its workspace.
    </p>

    <section
      v-if="directory.hasStudyDirectoryService.value"
      id="visible-studies-section"
      class="directory-section"
      aria-labelledby="visible-studies-heading"
    >
      <div class="directory-header">
        <h2 id="visible-studies-heading">Visible studies in your tenant</h2>
        <span
          id="visible-studies-status"
          class="directory-status"
          role="status"
        >
          {{ directory.studyDirectoryStatus.value }}
        </span>
      </div>

      <div
        v-if="directory.studyDirectoryError.value"
        id="visible-studies-error"
        class="inline-banner inline-banner-error"
        role="alert"
      >
        {{ directory.studyDirectoryError.value }}
      </div>

      <ul
        v-if="directory.visibleStudies.value.length > 0"
        id="visible-studies-list"
        class="visible-studies-list"
      >
        <li
          v-for="item in directory.visibleStudies.value"
          :id="`study-item-${item.code}`"
          :key="item.ref"
          class="study-directory-card"
        >
          <div class="study-card-main">
            <div class="study-card-top">
              <strong class="study-card-code">{{ item.code }}</strong>
              <span class="study-phase-badge">{{ item.phase }}</span>
            </div>
            <div class="study-card-title">
              {{ item.title }}
            </div>
            <div class="study-card-sponsor">
              Sponsor: {{ item.sponsor_name }} ({{ item.sponsor_code }}) ·
              {{
                item.site_count === 1
                  ? "1 linked site"
                  : `${item.site_count ?? 0} linked sites`
              }}
            </div>
          </div>
          <div class="study-card-actions">
            <button
              :id="`btn-open-study-${item.code}`"
              type="button"
              class="btn btn-primary"
              @click="directory.openStudyByCode(item.code)"
            >
              Open {{ item.code }}
            </button>
            <button
              :id="`btn-design-study-${item.code}`"
              type="button"
              class="btn btn-secondary"
              @click="directory.openStudyDesign(item.code)"
            >
              Protocol drafts
            </button>
          </div>
        </li>
      </ul>
    </section>

    <CreateStudyFormSection
      v-if="directory.hasCreateStudyService.value"
      :directory="directory"
    />
  </component>
</template>

<script setup lang="ts">
import { computed, watch } from "vue";
import { useRoute, useRouter, type LocationQueryRaw } from "vue-router";
import type { StudyQuery } from "../../composables/canvas/canvasQueryTypes";
import { useStudyDirectory } from "../../composables/canvas/useStudyDirectory";
import { useAuthStore } from "../../stores/auth";
import CreateStudyFormSection from "./CreateStudyFormSection.vue";

const props = defineProps<{
  inAppShell: boolean;
  studyCode: string;
  stageId: string | undefined;
  sectionId: string | undefined;
  reloadTick: number;
  studyLocation: (
    query?: StudyQuery,
    code?: string
  ) => { name: string; params: { studyCode: string }; query: LocationQueryRaw };
}>();

const typedStudyModel = defineModel<string>("typedStudy", { required: true });

const emit = defineEmits<{
  "open-typed": [];
}>();

const directory = useStudyDirectory({
  route: useRoute(),
  router: useRouter(),
  authStore: useAuthStore(),
  studyCode: computed(() => props.studyCode),
  stageId: computed(() => props.stageId),
  sectionId: computed(() => props.sectionId),
  studyLocation: props.studyLocation,
});

watch(
  () => props.reloadTick,
  () => {
    void directory.loadStudyDirectory();
  },
  { immediate: true }
);
</script>

<style scoped src="./studyDirectoryPanel.css"></style>
