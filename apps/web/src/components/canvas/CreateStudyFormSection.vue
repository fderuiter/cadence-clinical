<template>
  <section
    id="create-study-section"
    class="directory-section"
    aria-labelledby="create-study-heading"
  >
    <h2 id="create-study-heading">Create a new study</h2>
    <p class="open-study-note">
      Register a study with its unique code, title, clinical phase, sponsor, and
      signed reason for change.
    </p>

    <div
      v-if="directory.creatingStudy.value"
      id="create-study-progress"
      class="inline-banner inline-banner-progress"
      role="status"
    >
      {{
        directory.creatingStudyStep.value === "import"
          ? "Importing protocol draft and validating forms and items…"
          : "Registering study in your tenant…"
      }}
    </div>

    <div
      v-if="directory.createStudySuccess.value"
      id="create-study-success"
      class="inline-banner inline-banner-success"
      role="status"
      tabindex="-1"
    >
      <span>{{ directory.createStudySuccess.value }}</span>
      <button
        v-if="directory.lastCreatedStudyCode.value"
        id="btn-open-created-study"
        type="button"
        class="btn btn-secondary"
        @click="directory.openStudyDesign(directory.lastCreatedStudyCode.value)"
      >
        Open {{ directory.lastCreatedStudyCode.value }}
      </button>
    </div>

    <div
      v-if="directory.createStudyError.value"
      id="create-study-error"
      class="inline-banner inline-banner-error"
      role="alert"
    >
      {{ directory.createStudyError.value }}
    </div>

    <form
      id="create-study-form"
      class="create-study-form"
      @submit.prevent="directory.submitCreateStudy()"
    >
      <div class="create-study-grid">
        <div class="create-field">
          <label for="create-study-code">Study code</label>
          <input
            id="create-study-code"
            :value="directory.newStudyCode.value"
            type="text"
            autocomplete="off"
            maxlength="64"
            placeholder="e.g. CADENCE-101"
            :disabled="directory.creatingStudy.value"
            @input="onTextFieldInput('newStudyCode', $event)"
          />
        </div>

        <div class="create-field">
          <label for="create-study-phase">Clinical phase</label>
          <select
            id="create-study-phase"
            :value="directory.newStudyPhase.value"
            :disabled="directory.creatingStudy.value"
            @change="onTextFieldInput('newStudyPhase', $event)"
          >
            <option value="Phase 1">Phase 1</option>
            <option value="Phase 1/2">Phase 1/2</option>
            <option value="Phase 2">Phase 2</option>
            <option value="Phase 2/3">Phase 2/3</option>
            <option value="Phase 3">Phase 3</option>
            <option value="Phase 4">Phase 4</option>
            <option value="Observational">Observational</option>
          </select>
        </div>

        <div class="create-field create-field-wide">
          <label for="create-study-title">Study title</label>
          <input
            id="create-study-title"
            :value="directory.newStudyTitle.value"
            type="text"
            autocomplete="off"
            maxlength="500"
            placeholder="e.g. Multicenter Cardiovascular Outcomes Study"
            :disabled="directory.creatingStudy.value"
            @input="onTextFieldInput('newStudyTitle', $event)"
          />
        </div>

        <div class="create-field create-field-wide">
          <label for="create-study-sponsor">Sponsor</label>
          <select
            id="create-study-sponsor"
            :value="directory.selectedSponsorChoice.value"
            :disabled="directory.creatingStudy.value"
            @change="onTextFieldInput('selectedSponsorChoice', $event)"
          >
            <option
              v-for="org in directory.sponsorOrganizations.value"
              :key="org.ref"
              :value="org.ref"
            >
              {{ org.name }} ({{ org.code }})
            </option>
            <option value="__new__">Register new sponsor organization…</option>
          </select>
        </div>

        <template v-if="directory.selectedSponsorChoice.value === '__new__'">
          <div class="create-field">
            <label for="create-study-sponsor-name">New sponsor name</label>
            <input
              id="create-study-sponsor-name"
              :value="directory.newSponsorName.value"
              type="text"
              autocomplete="off"
              maxlength="200"
              placeholder="e.g. Cadence Pharma"
              :disabled="directory.creatingStudy.value"
              @input="onTextFieldInput('newSponsorName', $event)"
            />
          </div>
          <div class="create-field">
            <label for="create-study-sponsor-code">
              Sponsor code (optional)
            </label>
            <input
              id="create-study-sponsor-code"
              :value="directory.newSponsorCode.value"
              type="text"
              autocomplete="off"
              maxlength="64"
              placeholder="e.g. CADENCE-PHARMA"
              :disabled="directory.creatingStudy.value"
              @input="onTextFieldInput('newSponsorCode', $event)"
            />
          </div>
        </template>

        <div class="create-field create-field-wide">
          <label for="create-study-file">
            Initial protocol draft file (optional — ODM v1.3.2 XML or USDM v4
            JSON, up to 10 MB)
          </label>
          <input
            id="create-study-file"
            :ref="bindFileInput"
            type="file"
            accept=".xml,.json,application/xml,text/xml,application/json"
            class="sr-only"
            :disabled="directory.creatingStudy.value"
            @change="directory.onCreateStudyFileSelected"
          />
          <div class="create-file-row">
            <button
              id="create-study-choose-file"
              type="button"
              class="btn btn-secondary"
              :disabled="directory.creatingStudy.value"
              @click="directory.openCreateStudyFilePicker()"
            >
              Choose ODM XML or USDM JSON file
            </button>
            <button
              v-if="directory.newStudyImportFile.value"
              id="create-study-clear-file"
              type="button"
              class="btn btn-secondary"
              :disabled="directory.creatingStudy.value"
              @click="directory.onClearCreateStudyFileClick()"
            >
              Remove file
            </button>
            <span
              v-if="directory.newStudyImportFile.value"
              id="create-study-selected-file"
              class="create-file-note"
            >
              {{ directory.newStudyImportFile.value.name }}
            </span>
          </div>
        </div>

        <div
          v-if="directory.defaultStarterSite.value"
          class="create-field create-field-wide create-checkbox-field"
        >
          <input
            id="create-study-link-sandbox-site"
            :checked="directory.linkSandboxSiteOnCreate.value"
            type="checkbox"
            :disabled="directory.creatingStudy.value"
            @change="onSandboxSiteToggle"
          />
          <label for="create-study-link-sandbox-site">
            Link default workspace site
            <strong>{{ directory.defaultStarterSite.value.code }}</strong> ({{
              directory.defaultStarterSite.value.name
            }}, {{ directory.defaultStarterSite.value.country }}) to this study
          </label>
        </div>

        <div class="create-field create-field-wide">
          <label for="create-study-reason">Reason for change (required)</label>
          <input
            id="create-study-reason"
            :value="directory.newStudyReason.value"
            type="text"
            autocomplete="off"
            maxlength="500"
            placeholder="e.g. Register new clinical study protocol workspace"
            :disabled="directory.creatingStudy.value"
            @input="onTextFieldInput('newStudyReason', $event)"
          />
        </div>
      </div>

      <button
        id="btn-create-study"
        type="submit"
        class="btn btn-primary"
        :disabled="!directory.canCreateStudy.value"
      >
        {{ directory.createStudyButtonLabel.value }}
      </button>
    </form>
  </section>
</template>

<script setup lang="ts">
import type { ComponentPublicInstance } from "vue";
import type { useStudyDirectory } from "../../composables/canvas/useStudyDirectory";

type CreateStudyTextField = Parameters<
  ReturnType<typeof useStudyDirectory>["setCreateStudyTextField"]
>[0];

const props = defineProps<{
  directory: ReturnType<typeof useStudyDirectory>;
}>();

function onTextFieldInput(field: CreateStudyTextField, event: Event) {
  const target = event.target as HTMLInputElement | HTMLSelectElement | null;
  if (target) props.directory.setCreateStudyTextField(field, target.value);
}

function onSandboxSiteToggle(event: Event) {
  const target = event.target as HTMLInputElement | null;
  if (target) props.directory.setLinkSandboxSiteOnCreate(target.checked);
}

function bindFileInput(el: Element | ComponentPublicInstance | null) {
  props.directory.setCreateStudyFileInput(
    el instanceof HTMLInputElement ? el : null
  );
}
</script>

<style scoped src="./studyDirectoryPanel.css"></style>
