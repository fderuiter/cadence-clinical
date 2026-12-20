<template>
  <ClinicalDrawer
    :is-open="isOpen"
    :teleport="false"
    title="File Essential Document"
    subtitle="Persist a regulated essential document artifact directly in Cadence Atlas."
    @close="emit('close')"
  >
    <form
      id="atlas-file-document-form"
      class="atlas-drawer-form"
      @submit.prevent="submit"
    >
      <ClinicalInput
        id="atlas-doc-zone-code"
        v-model="draftZoneCode"
        label="TMF artifact code"
        placeholder="05.02.02"
        density="compact"
        :show-query-flag="false"
        required
      />
      <ClinicalInput
        id="atlas-doc-title"
        v-model="draftTitle"
        label="Document title"
        placeholder="FDA Form 1572"
        density="compact"
        :show-query-flag="false"
        required
      />
      <ClinicalInput
        id="atlas-doc-filename"
        v-model="draftFileName"
        label="File name"
        placeholder="fda_1572_signed.pdf"
        density="compact"
        :show-query-flag="false"
        required
      />
      <ClinicalInput
        id="atlas-doc-reason"
        v-model="draftReason"
        label="Reason for filing (21 CFR Part 11)"
        placeholder="Initial site activation filing"
        density="compact"
        :show-query-flag="false"
        required
      />
      <p v-if="errorMessage" class="atlas-error-note" role="alert">
        {{ errorMessage }}
      </p>
      <div class="atlas-drawer-actions">
        <button
          id="btn-submit-atlas-file-doc"
          type="submit"
          class="btn atlas-primary-btn"
          :disabled="pending || !draftTitle.trim() || !draftReason.trim()"
        >
          {{ pending ? "Filing..." : "File document" }}
        </button>
        <button
          type="button"
          class="btn btn-secondary"
          :disabled="pending"
          @click="emit('close')"
        >
          Cancel
        </button>
      </div>
    </form>
  </ClinicalDrawer>
</template>

<script setup lang="ts">
import { ref } from "vue";
import { ClinicalDrawer, ClinicalInput } from "ui/components";

defineProps<{
  isOpen: boolean;
  pending: boolean;
  errorMessage: string;
}>();

const emit = defineEmits<{
  close: [];
  submit: [
    payload: {
      tmfZoneCode: string;
      title: string;
      fileName: string;
      reasonForChange: string;
    },
  ];
}>();

const draftZoneCode = ref("05.02.02");
const draftTitle = ref("");
const draftFileName = ref("artifact.pdf");
const draftReason = ref("");

function submit() {
  emit("submit", {
    tmfZoneCode: draftZoneCode.value.trim(),
    title: draftTitle.value.trim(),
    fileName: draftFileName.value.trim(),
    reasonForChange: draftReason.value.trim(),
  });
}
</script>
