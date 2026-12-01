<script setup lang="ts">
import { computed, useId } from "vue";
import { ClinicalSaveIndicator, ClinicalTextField } from "ui/clinical";

import { useVisitNotes } from "../composables/useVisitNotes";
import { notesLimit } from "../domain/visit-notes";

const fieldId = useId();
const { state, edit, save } = useVisitNotes();
const text = computed(() => {
  const current = state.value;
  if ("draft" in current) return current.draft.notes;
  if (current.status === "saved") return current.snapshot.values.notes;
  return "";
});
const canEdit = computed(() =>
  ["editing", "saved", "failed"].includes(state.value.status)
);
const canSave = computed(() => {
  const current = state.value;
  return (
    current.status === "failed" ||
    (current.status === "editing" && current.dirty)
  );
});
</script>

<template>
  <form @submit.prevent="save">
    <ClinicalTextField
      :id="fieldId"
      label="Visit notes"
      :model-value="text"
      :max-length="notesLimit"
      :error="state.status === 'editing' ? state.errors.notes : undefined"
      :disabled="!canEdit"
      multiline
      required
      @update:model-value="edit"
    />
    <button type="submit" :disabled="!canSave" class="btn btn-primary">
      Save visit notes
    </button>
    <ClinicalSaveIndicator :state="state" />
  </form>
</template>
